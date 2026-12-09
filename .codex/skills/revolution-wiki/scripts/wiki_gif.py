"""将原始游戏 PNG 编成共同调色板的 Wiki GIF，并回读成品验收。只处理本地文件。"""

import argparse
import json
import math
from pathlib import Path
import re
import statistics
import sys
import tempfile

from PIL import Image, ImageChops, ImageStat


def frame_paths(folder):
    """按文件末尾数字排序并检查帧是否连续，定位漏采或序号重复。"""
    numbered = []
    for path in folder.glob("*.png"):
        match = re.search(r"(\d+)$", path.stem)
        if match:
            numbered.append((int(match[1]), path))
    numbered.sort(key=lambda item: item[0])
    if not numbered or [number for number, _ in numbered] != list(range(numbered[0][0], numbered[0][0] + len(numbered))):
        raise ValueError("目录需要一组编号连续且唯一的游戏 PNG，例如 frame_000.png。")
    return [path for _, path in numbered]


def frame_timing(count, timeline, fps):
    """读取真实采集时间，核对连贯性后用累计时间对齐 GIF 的 10 ms 单位。"""
    if timeline:
        data = json.loads(timeline.read_text(encoding="utf-8-sig"))
        stamps = data["timestampsMs"]
        if len(stamps) != count or not all(type(value) in (int, float) and math.isfinite(value) for value in stamps):
            raise ValueError("timestampsMs 必须与 PNG 数量一一对应，数值为采集时的毫秒。")
        frames = data.get("sourceFrames")
        if frames is not None and (
            len(frames) != count or any(type(i) is not int for i in frames)
            or any(a >= b for a, b in zip(frames, frames[1:]))
        ):
            raise ValueError("sourceFrames 必须是逐张严格递增的实际游戏帧号。")
        stamps = [stamp - stamps[0] for stamp in stamps]
    else:
        if not math.isfinite(fps) or not 24 <= fps <= 50:
            raise ValueError("固定采样频率支持 24 至 50 FPS，须有确证的源采样频率。")
        stamps = [index * 1000 / fps for index in range(count)]

    gaps = [b - a for a, b in zip(stamps, stamps[1:])]
    if min(gaps) < 19.5 or max(gaps) > 75:
        raise ValueError(f"实际帧间隔需约 20–75 ms，本次 {min(gaps):.1f}–{max(gaps):.1f} ms，请复测源抓帧。")
    average_fps = 1000 * (count - 1) / stamps[-1]
    if average_fps < 23.95:
        raise ValueError(f"原始采样仅 {average_fps:.2f} FPS，请按至少 24 FPS 重新抓取。")

    # 先量化时间点再相减，避免逐帧取整造成累计漂移。最后一帧沿用本段实际中位停留。
    ticks = [round(stamp / 10) for stamp in stamps + [stamps[-1] + statistics.median(gaps)]]
    return {
        "durations": [(b - a) * 10 for a, b in zip(ticks, ticks[1:])],
        "sourceFps": round(average_fps, 2),
        "maxSourceGapMs": round(max(gaps), 1),
        "sourceSpanMs": round(stamps[-1], 1),
        "timing": "capture-timestamps" if timeline else "measured-fixed-rate",
    }


def open_frame(path):
    """读取实际显示的 RGB 编码，避免透明合成或色彩配置被悄悄改写。"""
    with Image.open(path) as frame:
        if frame.format != "PNG" or getattr(frame, "n_frames", 1) != 1 or frame.mode not in {"RGB", "RGBA"}:
            raise ValueError(f"{path.name} 需要静态 RGB 或不透明 RGBA 游戏 PNG。")
        if frame.info.get("icc_profile") or frame.info.get("transparency") is not None:
            raise ValueError(f"{path.name} 需要已确认是显示用 sRGB 的原始截图，保留色彩配置另行核对。")
        if frame.mode == "RGBA" and frame.getextrema()[3] != (255, 255):
            raise ValueError(f"{path.name} 含可见透明度，请在游戏画面完整合成后重新采集。")
        return frame.convert("RGB")


def shared_palette(paths):
    """用各段原图的代表像素训练一份调色板。采样尺寸只用于选色，成品保留原画布。"""
    sample_count = min(24, len(paths))
    samples = Image.new("RGB", (192, 108 * sample_count))
    for index in range(sample_count):
        path_index = index * (len(paths) - 1) // (sample_count - 1)
        with open_frame(paths[path_index]) as frame:
            samples.paste(frame.resize((192, 108), Image.Resampling.NEAREST), (0, 108 * index))
    return samples.quantize(colors=256, method=Image.Quantize.MEDIANCUT)


def compare_rendered(paths, candidate, timing, size):
    """解码实际输出，对齐每张源帧的播放窗口并核对亮度、色差和新增死白。"""
    maximum_rgb = maximum_luma = maximum_white = 0.0
    source_time = 0
    offsets = timing["durations"]
    add_white = [255 if value >= 250 else 0 for value in range(256)]
    original_not_white = [255 if value <= 239 else 0 for value in range(256)]
    with Image.open(candidate) as rendered:
        decoded_frames = rendered.n_frames
        if rendered.size != size or decoded_frames < min(48, len(paths)):
            raise ValueError(f"成品须保留原尺寸和足够的真实变化帧，实际 {rendered.size}、{decoded_frames} 帧。")
        decoded_index = 0
        end = rendered.info.get("duration", 0)
        rgb = rendered.convert("RGB")
        for path, duration in zip(paths, offsets):
            # Pillow 会合并完全相同的相邻画面。核对每个源帧所属窗口，合并后的时长也必须对齐。
            if source_time == end:
                decoded_index += 1
                rendered.seek(decoded_index)
                end += rendered.info.get("duration", 0)
                rgb = rendered.convert("RGB")
            if source_time + duration > end:
                raise ValueError("解码后的 GIF 帧时序与源帧时间轴不一致。")
            with open_frame(path) as source:
                diff = ImageStat.Stat(ImageChops.difference(source, rgb)).mean
                maximum_rgb = max(maximum_rgb, sum(diff) / 3)
                reference_luma = source.convert("L")
                rendered_luma = rgb.convert("L")
                shift = ImageStat.Stat(rendered_luma).mean[0] - ImageStat.Stat(reference_luma).mean[0]
                maximum_luma = max(maximum_luma, abs(shift))
                clipped = ImageChops.darker(reference_luma.point(original_not_white), rendered_luma.point(add_white)).histogram()[255]
                maximum_white = max(maximum_white, clipped * 100.0 / (size[0] * size[1]))
            source_time += duration
        if source_time != end or decoded_index + 1 != decoded_frames:
            raise ValueError("解码后的总时长或末帧与源时间轴不一致。")
    if maximum_rgb > 6 or maximum_luma > 1.5 or maximum_white > 0.1:
        raise ValueError(f"画质复核失败，RGB 平均绝对误差 {maximum_rgb:.2f}，平均亮度偏移 {maximum_luma:.2f}，新增近白 {maximum_white:.3f}%。")
    return {
        "encodedFrames": decoded_frames, "playbackMs": source_time,
        "maxFrameRgbMae": round(maximum_rgb, 3), "maxFrameLumaShift": round(maximum_luma, 3),
        "maxNewWhitePercent": round(maximum_white, 4),
    }


def encode(args):
    """验证输入，候选成品通过回读后才原子创建目标文件。"""
    if args.out.suffix.lower() != ".gif" or args.out.exists():
        raise ValueError("输出须为尚不存在的 .gif 文件。")
    paths = frame_paths(args.frames)
    if len(paths) < 48:
        raise ValueError(f"至少需要 48 张实采游戏帧，本次仅 {len(paths)} 张。")
    timing = frame_timing(len(paths), args.timeline, args.fps)
    durations = timing.pop("durations")
    palette = shared_palette(paths)
    frames = []
    size = None
    for path in paths:
        with open_frame(path) as frame:
            if size is None:
                size = frame.size
                if args.size and f"{size[0]}x{size[1]}" != args.size:
                    raise ValueError(f"需要 {args.size} 原始画布，本次为 {size[0]}x{size[1]}。")
                if size[0] < 1280:
                    raise ValueError(f"需要至少 1280 像素的原始画面宽度，本次 {size[0]}，请在游戏中重采。")
            if frame.size != size:
                raise ValueError(f"这段帧序列的游戏画布发生变化，{path.name} 为 {frame.size}，起始为 {size}。")
            # 颜色索引保持逐像素确定，静止背景不会随每帧重新选色或误差扩散而闪。
            frames.append(frame.quantize(palette=palette, dither=Image.Dither.NONE))
    args.out.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".wiki-gif-", dir=args.out.parent) as temporary:
        candidate = Path(temporary) / "candidate.gif"
        frames[0].save(candidate, save_all=True, append_images=frames[1:], duration=durations, loop=0, optimize=False, disposal=1)
        byte_count = candidate.stat().st_size
        if byte_count > args.max_mib * 1024 * 1024:
            raise ValueError("成品超出本次文件预算。请选择更短的有效场景片段并保持原画质重采。")
        result = compare_rendered(paths, candidate, {"durations": durations}, size)
        # 同目录硬链接只会创建新路径，抢先出现的文件不会被覆盖。
        args.out.hardlink_to(candidate)
    return dict(result, **timing, path=str(args.out), sourceFrames=len(paths), width=size[0], height=size[1], bytes=byte_count)


def main():
    """接受已完成的捕获序列，失败返回非零及具体质量问题。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--frames", required=True, type=Path, help="只含本次原始游戏 PNG 的目录")
    parser.add_argument("--out", required=True, type=Path, help="新 GIF 路径")
    cadence = parser.add_mutually_exclusive_group(required=True)
    cadence.add_argument("--timeline", type=Path, help="含 timestampsMs 与可选 sourceFrames 的实际采集 JSON")
    cadence.add_argument("--fps", type=float, help="已核实的固定原始采样频率")
    parser.add_argument("--size", help="要求的原始画布，如 1920x1080")
    parser.add_argument("--max-mib", type=int, default=32, choices=range(1, 97), metavar="1..96", help="本次成品预算，MiB")
    try:
        result = encode(parser.parse_args())
    except (EOFError, KeyError, OSError, TypeError, ValueError) as error:
        print(f"Wiki GIF: {error}", file=sys.stderr)
        return 1
    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
