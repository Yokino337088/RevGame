"""对已截取的原始 PNG 做像素验收，Editor、Player 与离线工具共用。"""
from math import sqrt

from .errors import RevCancelled
from .media import capture_source, encode_capture, encode_rgb_png, fit_rows, read_png


def specs():
    """注册 MCP 可用的本地分析动作，输入可以引用已领取的一整帧。"""
    image = dict(type="object", properties={"path": {"type": "string"}, "base64": {"type": "string"}},
                 additionalProperties=True)
    rect = dict(type="array", items={"type": "integer"}, minItems=4, maxItems=4,
                description="PNG 左上原点的 [x, y, width, height]")
    actions = (
        ("frame.inspect", "统计 PNG 区域的平均色、暗部、高光和疑似错误品红", {"image": image}, ["image"]),
        ("frame.compare", "对两帧同分辨率 PNG 做像素差、ROI 与抓帧条件对照",
         {"reference": image, "candidate": image, "threshold": dict(type="integer", minimum=0, maximum=255),
          "heatmap": dict(type="boolean")}, ["reference", "candidate"]),
    )
    return [dict(id=action, description=description, target="cli", readOnly=True,
                 inputSchema=dict(type="object", properties={**properties, "rect": rect},
                                  required=required, additionalProperties=False))
            for action, description, properties, required in actions]


def _load(image, rect):
    """裁决 ROI 边界，保持原图像素坐标，防止误把两处不同画面当成对应区域。"""
    width, height, rows = read_png(capture_source(image))
    if rect is None:
        rect = [0, 0, width, height]
    if not isinstance(rect, (list, tuple)) or len(rect) != 4 or any(type(value) is not int for value in rect):
        raise ValueError("rect 需要四个整数 [x, y, width, height]")
    x, y, w, h = rect
    if min(x, y) < 0 or min(w, h) < 1 or x + w > width or y + h > height:
        raise ValueError("rect 超出 PNG 像素范围")
    return width, height, rows, rect


def _check_cancel(cancel):
    if cancel is not None and cancel.is_set():
        raise RevCancelled("已取消帧分析")


class _Bounds:
    """以原图像素维护一个最小外接矩形。"""
    def __init__(self, width, height):
        self.left, self.top, self.right, self.bottom = width, height, -1, -1

    def add(self, x, y):
        self.left, self.top = min(self.left, x), min(self.top, y)
        self.right, self.bottom = max(self.right, x), max(self.bottom, y)

    def rect(self):
        if self.right < 0:
            return None
        return [self.left, self.top, self.right + 1 - self.left, self.bottom + 1 - self.top]


def inspect(image, rect=None, cancel=None):
    """统计截图 RGB 编码值，RGBA 的 alpha 通道不参与计算。"""
    width, height, rows, rect = _load(image, rect)
    x, y, w, h = rect
    pixels = w * h
    red = green = blue = dark = bright = magenta = 0
    bounds = _Bounds(width, height)
    for j in range(y, y + h):
        _check_cancel(cancel)
        row = rows[j]
        for i in range(x, x + w):
            p = i * 3
            r, g, b = row[p], row[p + 1], row[p + 2]
            red, green, blue = red + r, green + g, blue + b
            dark += r <= 12 and g <= 12 and b <= 12
            bright += r >= 245 and g >= 245 and b >= 245
            if r >= 224 and b >= 224 and g <= 40 and abs(r - b) <= 24:
                magenta += 1
                bounds.add(i, j)
    return dict(width=width, height=height, rect=rect, pixels=pixels,
                meanRgb=[round(value / pixels, 5) for value in (red, green, blue)],
                darkPixels=dark, highlightPixels=bright,
                magentaPixels=magenta, magentaRatio=round(magenta / pixels, 8), magentaBounds=bounds.rect())


def _equivalent(left, right):
    if isinstance(left, list) and isinstance(right, list):
        return len(left) == len(right) and all(_equivalent(a, b) for a, b in zip(left, right))
    if type(left) in (int, float) and type(right) in (int, float):
        return abs(left - right) <= 0.0001
    return left == right


def _alignment(reference, candidate):
    """列出可对照的条件与差异。不同工程的对象 ID 和场景路径无需相同。"""
    checked, mismatches = [], []
    pairs = [("", reference, candidate, ("captureKind",))]
    contexts = reference.get("context"), candidate.get("context")
    if all(isinstance(context, dict) for context in contexts):
        pairs.append(("context.", *contexts, ("graphicsApi", "colorSpace", "renderPipeline",
                                              "pipelineAsset", "quality")))
    cameras = reference.get("cameras"), candidate.get("cameras")
    if all(isinstance(value, list) for value in cameras):
        checked.append("cameraCount")
        if len(cameras[0]) != len(cameras[1]):
            mismatches.append("cameraCount")
        for index, (a, b) in enumerate(zip(*cameras)):
            if isinstance(a, dict) and isinstance(b, dict):
                pairs.append((f"cameras[{index}].", a, b, ("position", "rotation", "pixelRect", "projectionMatrix",
                                                          "fov", "orthographic", "cullingMask", "targetDisplay",
                                                          "allowHdr", "allowMsaa")))
    for prefix, a, b, keys in pairs:
        for key in keys:
            if key in a and key in b:
                path = prefix + key
                checked.append(path)
                if not _equivalent(a[key], b[key]):
                    mismatches.append(path)
    return dict(checked=checked, mismatches=mismatches)


def compare(reference, candidate, rect=None, threshold=0, heatmap=False, cancel=None):
    """返回 RGB 绝对差、均方根与变化像素。用红橙强度标出严格超过阈值的像素。"""
    if type(threshold) is not int or not 0 <= threshold <= 255:
        raise ValueError("threshold 必须为 0 到 255 之间的整数")
    _check_cancel(cancel)
    width, height, before, rect = _load(reference, rect)
    other_width, other_height, after, _ = _load(candidate, None)
    if (width, height) != (other_width, other_height):
        raise ValueError(f"两帧分辨率不同，分别为 {width}×{height} 与 {other_width}×{other_height}")
    x, y, w, h = rect
    pixels = w * h
    abs_sum = square_sum = max_error = changed = 0
    bounds = _Bounds(width, height)
    diff_rows = [] if heatmap else None
    for j in range(y, y + h):
        _check_cancel(cancel)
        left, right = before[j], after[j]
        diff = bytearray(w * 3) if heatmap else None
        for i in range(x, x + w):
            p = i * 3
            dr, dg, db = abs(left[p] - right[p]), abs(left[p + 1] - right[p + 1]), abs(left[p + 2] - right[p + 2])
            abs_sum += dr + dg + db
            square_sum += dr * dr + dg * dg + db * db
            peak = max(dr, dg, db)
            if peak > max_error:
                max_error = peak
            if peak > threshold:
                changed += 1
                bounds.add(i, j)
                if diff is not None:
                    strength = min(peak * 4, 255)
                    q = (i - x) * 3
                    diff[q], diff[q + 1] = strength, strength // 4
        if diff_rows is not None:
            diff_rows.append(bytes(diff))
    result = dict(width=width, height=height, rect=rect, threshold=threshold,
                  metrics=dict(mae=round(abs_sum / (3 * pixels), 6),
                               rmse=round(sqrt(square_sum / (3 * pixels)), 6),
                               maxChannelError=max_error, changedPixels=changed,
                               changedRatio=round(changed / pixels, 8), changedBounds=bounds.rect()),
                  alignment=_alignment(reference, candidate))
    if diff_rows is not None:
        # 预览最长边限制为 640。像素指标始终取原始 ROI。
        dw, dh, rows = fit_rows(w, h, diff_rows, 640, 640)
        image = dict(width=dw, height=dh)
        encode_capture(image, encode_rgb_png(dw, dh, rows))
        result["heatmap"] = image
    return result


def execute(action, arguments, cancel=None):
    """供两种工具入口调用同一套分析。"""
    if action == "frame.inspect":
        data = inspect(cancel=cancel, **arguments)
    elif action == "frame.compare":
        data = compare(cancel=cancel, **arguments)
    else:
        raise ValueError(f"帧分析动作未知：{action}")
    return dict(success=True, action=action, data=data)
