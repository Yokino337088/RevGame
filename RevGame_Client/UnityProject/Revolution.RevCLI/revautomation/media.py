"""证据媒体：把截图帧合成 GIF，并生成带图片/动图的 HTML 报告。

为什么自己写 GIF 编码（不用 Pillow）：
    这个包承诺"Python 3.10+ 标准库即可运行"，测试机上不一定装了 Pillow。
    GIF89a 只要求：全局调色板 + LZW + 图形控制块，实现量可控（约 150 行），
    换来的是"任何机器都能出动图"，不用为一张动图改环境。

颜色处理：
    统一量化到 3-3-2（R/G/B 各取高位，共 256 色）。游戏截图有渐变，
    会出现轻微色带，但换来做动图的零依赖与稳定体积，是划算的。
"""
import base64
import http.client
import re
import struct
import zlib
from pathlib import Path
from .errors import RevError
from .storage import check_revmcp_output_path

# 单帧的限制与 Unity 截图动作一致，客户端拒绝超限或不完整的响应。
MAX_PNG_BYTES = 8 * 1024 * 1024
MAX_PNG_PIXELS = 4096 * 4096
_MAX_PNG_FILE_BYTES = MAX_PNG_PIXELS * 4 + 1024 * 1024
_PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


def encode_capture(image, raw):
    """读取完成的临时 PNG 后补齐内联图像。调用方负责回收原临时文件。"""
    if len(raw) > MAX_PNG_BYTES or not raw.startswith(_PNG_SIGNATURE) or len(raw) < 32 or raw[-8:-4] != b"IEND":
        raise ValueError("没有收到完整的 PNG 或画面超过 8 MiB")
    image.update(mimeType="image/png", bytes=len(raw), base64=base64.b64encode(raw).decode("ascii"))


def consume_runtime_capture(response, request):
    """在 ACK 之前消费 Player 的一次性截图，保留旧版缺少 captureId 的兼容响应。"""
    image = response.get("data")
    if not response.get("success") or not isinstance(image, dict) or "captureId" not in image:
        return
    capture = image.pop("captureId")
    image.pop("path", None)
    try:
        if not isinstance(capture, str) or not re.fullmatch(r"[0-9a-f]{32}", capture):
            raise ValueError("运行时截图身份无效")
        encode_capture(image, request("GET", "/captures/" + capture, png=True))
    except (OSError, RevError, ValueError, http.client.HTTPException) as error:
        response.update(success=False, error="CaptureReadFailed", message=str(error))


def capture_source(image):
    """为显式 GIF/报告导出提供已经领取的 PNG，兼容旧桥的文件路径。"""
    if image.get("base64"):
        encoded = image["base64"]
        if not isinstance(encoded, str) or len(encoded) > ((MAX_PNG_BYTES + 2) // 3) * 4:
            raise ValueError("截图大小超出限制")
        return base64.b64decode(encoded, validate=True)
    if isinstance(image.get("path"), str) and image["path"]:
        return Path(image["path"])
    raise ValueError("响应中没有可用的截图")


# ---------------------------------------------------------------- PNG 解码

def _paeth(a, b, c):
    p = a + b - c
    pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
    if pa <= pb and pa <= pc:
        return a
    return b if pb <= pc else c


def read_png(source):
    """读 8 位、非隔行的 PNG（Unity 的 EncodeToPNG 输出正是这种）。

    返回 (width, height, rows)；rows 是每行 bytes，RGB 三通道。
    遇到不支持的类型直接抛错——宁可明确失败，也不要产出一张糊图。
    """
    raw = png_bytes(source, _MAX_PNG_FILE_BYTES)
    pos = len(_PNG_SIGNATURE)
    header = None
    idat = bytearray()
    ended = False
    while pos + 12 <= len(raw):
        length, kind = struct.unpack_from(">I4s", raw, pos)
        end = pos + 12 + length
        if end > len(raw):
            raise ValueError("PNG 数据块不完整")
        data = raw[pos + 8:end - 4]
        checksum = struct.unpack_from(">I", raw, end - 4)[0]
        if zlib.crc32(data, zlib.crc32(kind)) != checksum:
            raise ValueError("PNG 数据块校验失败")
        if header is None:
            if kind != b"IHDR" or length != 13:
                raise ValueError("PNG 缺少有效的文件头")
            header = struct.unpack(">IIBBBBB", data)
        elif kind == b"IDAT":
            idat += data
        elif kind == b"IEND":
            ended = length == 0 and end == len(raw)
            break
        pos = end
    if not ended or not idat:
        raise ValueError("PNG 缺少完整的像素数据")

    width, height, bit_depth, color_type, compression, filtering, interlace = header
    if not 1 <= max(width, height) <= 8192 or min(width, height) < 1 or width * height > MAX_PNG_PIXELS:
        raise ValueError("PNG 画面尺寸超出限制")
    if bit_depth != 8 or interlace or compression or filtering or color_type not in (2, 6):
        raise ValueError("只支持 8 位非隔行 RGB/RGBA PNG")

    channels = 3 if color_type == 2 else 4
    stride = width * channels
    expected_size = (stride + 1) * height
    inflater = zlib.decompressobj()
    try:
        pixels = inflater.decompress(idat, expected_size + 1)
    except zlib.error as error:
        raise ValueError("PNG 像素压缩流无效") from error
    if len(pixels) != expected_size or not inflater.eof or inflater.unused_data:
        raise ValueError("PNG 像素数据长度与文件头不符")
    rows = []
    prev = bytearray(stride)
    idx = 0
    for _ in range(height):
        ftype = pixels[idx]
        idx += 1
        if ftype > 4:
            raise ValueError("PNG 行过滤器无效")
        line = bytearray(pixels[idx:idx + stride])
        idx += stride
        if ftype == 1:
            for i in range(channels, stride):
                line[i] = (line[i] + line[i - channels]) & 0xFF
        elif ftype == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 0xFF
        elif ftype == 3:
            for i in range(stride):
                left = line[i - channels] if i >= channels else 0
                line[i] = (line[i] + ((left + prev[i]) >> 1)) & 0xFF
        elif ftype == 4:
            for i in range(stride):
                left = line[i - channels] if i >= channels else 0
                up_left = prev[i - channels] if i >= channels else 0
                line[i] = (line[i] + _paeth(left, prev[i], up_left)) & 0xFF
        if channels == 3:
            rows.append(bytes(line))
        else:  # RGBA：丢掉 alpha，重建 RGB 行（截图不需要透明通道）
            rgb = bytearray(width * 3)
            for channel in range(3):
                rgb[channel::3] = line[channel::4]
            rows.append(bytes(rgb))
        prev = line
    return width, height, rows


def fit_rows(width, height, rows, max_width, max_height=0):
    """用最近邻缩放预览，保留原图宽高比，避免扩大输入。"""
    scale = max(1, width / max_width if max_width > 0 else 1,
                height / max_height if max_height > 0 else 1)
    if scale == 1:
        return width, height, rows
    new_w = max(1, int(round(width / scale)))
    new_h = max(1, int(round(height / scale)))
    out = []
    for y in range(new_h):
        src = rows[min(height - 1, int(y * scale))]
        line = bytearray(new_w * 3)
        for x in range(new_w):
            sx = min(width - 1, int(x * scale)) * 3
            line[x * 3:x * 3 + 3] = src[sx:sx + 3]
        out.append(bytes(line))
    return new_w, new_h, out


def encode_rgb_png(width, height, rows):
    """把 RGB 行无损编码成 PNG。帧差图与截图预览共用此编码器。"""
    filtered = bytearray()
    for row in rows:
        filtered += b"\x00" + row
    data = bytearray(_PNG_SIGNATURE)
    for kind, content in ((b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)),
                          (b"IDAT", zlib.compress(filtered)), (b"IEND", b"")):
        data += struct.pack(">I", len(content)) + kind + content + struct.pack(">I", zlib.crc32(kind + content))
    return bytes(data)


def write_png_preview(source, target, max_width=1280):
    """把已领取的 PNG 缩放，写到显式证据路径。"""
    target = check_revmcp_output_path(target)
    width, height, rows = fit_rows(*read_png(source), max_width)
    target.write_bytes(encode_rgb_png(width, height, rows))


def png_bytes(source, max_bytes=MAX_PNG_BYTES):
    """读取前约束体积。Unity 传输与离线原图可使用不同的上限。"""
    if isinstance(source, bytes):
        raw = source
    else:
        with Path(source).open("rb") as stream:
            raw = stream.read(max_bytes + 1)
    if len(raw) > max_bytes or not raw.startswith(_PNG_SIGNATURE):
        raise ValueError("无法读取 PNG 画面或文件超过大小上限")
    return raw


def quantize_rows(width, height, rows):
    """3-3-2 量化，返回索引行；调色板由 _palette() 固定给出。"""
    out = []
    for row in rows:
        line = bytearray(width)
        for x in range(width):
            r, g, b = row[x * 3], row[x * 3 + 1], row[x * 3 + 2]
            line[x] = (r & 0xE0) | ((g & 0xE0) >> 3) | (b >> 6)
        out.append(bytes(line))
    return out


def _palette():
    table = bytearray()
    for i in range(256):
        r = ((i >> 5) & 0x07) * 255 // 7
        g = ((i >> 2) & 0x07) * 255 // 7
        b = (i & 0x03) * 255 // 3
        table += bytes((r, g, b))
    return bytes(table)


# ---------------------------------------------------------------- GIF 编码

def _lzw(indices, min_code_size=8):
    """GIF 变长 LZW。返回去掉子块封装的数据流。"""
    clear = 1 << min_code_size
    eoi = clear + 1
    code_size = min_code_size + 1
    next_code = eoi + 1
    table = {bytes((i,)): i for i in range(clear)}
    out = bytearray()
    bitbuf = 0
    bitcnt = 0

    def emit(code):
        nonlocal bitbuf, bitcnt
        bitbuf |= code << bitcnt
        bitcnt += code_size
        while bitcnt >= 8:
            out.append(bitbuf & 0xFF)
            bitbuf >>= 8
            bitcnt -= 8

    emit(clear)
    prefix = b""
    for byte in indices:
        cur = prefix + bytes((byte,))
        if cur in table:
            prefix = cur
            continue
        emit(table[prefix])
        table[cur] = next_code
        next_code += 1
        if next_code > (1 << code_size) and code_size < 12:
            code_size += 1
        if next_code >= 4096:
            emit(clear)
            table = {bytes((i,)): i for i in range(clear)}
            next_code = eoi + 1
            code_size = min_code_size + 1
        prefix = bytes((byte,))
    if prefix:
        emit(table[prefix])
    emit(eoi)
    if bitcnt:
        out.append(bitbuf & 0xFF)
    return bytes(out)


def _blocks(data):
    """把数据切成 <=255 的子块。"""
    out = bytearray()
    for i in range(0, len(data), 255):
        chunk = data[i:i + 255]
        out.append(len(chunk))
        out += chunk
    out.append(0)
    return bytes(out)


def write_gif(frame_sources, gif_path, delay_ms=120, max_width=640, loop=0):
    """把若干 PNG 合成为动图，返回写出信息（帧数、尺寸、字节数）。

    delay_ms 是每帧停留毫秒；GIF 用 1/100 秒为单位，所以按 10ms 取整，最小 20ms。
    """
    target = check_revmcp_output_path(gif_path)
    delay_cs = max(2, int(round(delay_ms / 10.0)))
    parts = [b"GIF89a"]
    width = height = None
    body = bytearray()

    count = 0
    for source in frame_sources:
        count += 1
        w, h, rows = read_png(source)
        w, h, rows = fit_rows(w, h, rows, max_width)
        if width is None:
            width, height = w, h
            parts.append(struct.pack("<HHBBB", w, h, 0xF7, 0, 0))
            parts.append(_palette())
            if loop >= 0:
                parts.append(b"\x21\xFF\x0BNETSCAPE2.0\x03\x01" + struct.pack("<H", loop) + b"\x00")
        elif (w, h) != (width, height):
            w, h, rows = fit_rows(w, h, rows, width)
            if (w, h) != (width, height):
                raise ValueError("所有帧尺寸必须一致：期望 %dx%d，实际 %dx%d" % (width, height, w, h))

        indices = b"".join(quantize_rows(w, h, rows))
        body += b"\x21\xF9\x04" + bytes((0x04,)) + struct.pack("<H", delay_cs) + b"\x00\x00"
        body += b"\x2C" + struct.pack("<HHHH", 0, 0, w, h) + b"\x00"
        body += bytes((8,)) + _blocks(_lzw(indices))
    if count == 0:
        raise ValueError("至少需要一帧才能生成 GIF")
    parts.append(bytes(body))
    parts.append(b"\x3B")

    data = b"".join(parts)
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(data)
    return dict(path=str(target), frames=count, width=width, height=height,
                bytes=len(data), delayMs=delay_cs * 10)


def collect_media(directory, limit=None):
    """收集目录下可直接嵌入报告的图片与动图（按文件名排序，保证报告顺序稳定）。"""
    directory = Path(directory)
    images, animations = [], []
    for path in sorted(directory.glob("*")):
        suffix = path.suffix.lower()
        if suffix in (".png", ".jpg", ".jpeg"):
            images.append(path)
        elif suffix == ".gif":
            animations.append(path)
    if limit:
        images = images[:limit]
        animations = animations[:limit]
    return images, animations
