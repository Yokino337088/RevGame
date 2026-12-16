"""把已经渲染的游戏证据原样保存到当前项目的临时 Wiki 工作区。"""

from pathlib import Path
from io import BytesIO
import hashlib
import json
import struct
import subprocess
import sys
import tempfile

from revautomation.client import RevError
from revautomation.media import capture_source, png_bytes
from .reporting import check_output_path
from .schema import object_schema


def specs():
    """发现两种证据动作。采一张 PNG 与读取实采序列编码分别有各自的输入。"""
    return [
        dict(id="wiki.screenshot", target="cli", readOnly=False, confirm=False,
             description="从已绑定 Play 抓一张 1920×1080 原始 PNG，写入项目 .codex/work",
             inputSchema=object_schema({
                 "out": {"type":"string"},
                 "afterFrames": {"type":"integer", "minimum":0, "maximum":300}
             }, ["out"])),
        dict(id="wiki.gif", target="cli", readOnly=False, confirm=False,
             description="按实际游戏帧时间编码并验证 1920×1080 Wiki GIF",
             inputSchema=object_schema({
                 "frames": {"type":"string"}, "timeline": {"type":"string"}, "out": {"type":"string"}
             }, ["frames", "timeline", "out"])),
    ]


def work_path(hub, name):
    """解析目标并检查项目临时证据边界，避开旧 results、跨项目路径和目录联接。"""
    if not hub.editor:
        raise RevError("Wiki 证据先绑定项目工作区")
    workspace = hub.workspace.resolve()
    requested_root = workspace / ".codex/work"
    root = requested_root.resolve()
    path = check_output_path(workspace / name)
    if root != requested_root or not path.is_relative_to(root) or path == root:
        raise RevError("Wiki 证据须在绑定项目的 .codex/work 下")
    return path


def screenshot(hub, args, cancel, catalog):
    """复用真实 runtime.screenshot 并原样落盘。画布不符时回报实际值。"""
    path = work_path(hub, args["out"])
    if path.suffix.lower() != ".png" or path.exists():
        raise RevError("out 须为尚不存在的 .png 文件")
    if not any(item["target"] == "game" for item in catalog["actions"]):
        catalog = hub.discover(cancel)
    if not any(item["target"] == "game" and item["id"] == "runtime.screenshot" for item in catalog["actions"]):
        raise RevError("当前 Play 未注册 runtime.screenshot")
    reply = hub.game_call("runtime.screenshot", {"afterFrames": args.get("afterFrames", 0)}, cancel=cancel)
    if not reply.get("success"):
        return reply
    frame = reply["data"]
    raw = png_bytes(capture_source(frame))
    if len(raw) < 33 or raw[12:16] != b"IHDR" or raw[-8:-4] != b"IEND":
        raise RevError("运行时截图不是完整 PNG")
    width, height = struct.unpack_from(">II", raw, 16)
    if (width, height) != (1920, 1080):
        raise RevError(f"当前是 {width}×{height}。先退出 Play 并用 editor.wiki-view 准备 1920×1080 后重采。")
    # GPU 的内部 alpha 在 Game View 显示时没有背景可叠。保留 RGB 像素，去掉网页会再混合的 alpha。
    png_color_type = raw[25]
    if png_color_type == 6:
        try:
            from PIL import Image
        except ImportError as error:
            raise RevError("保存 Wiki 画面需要 Pillow 保留读取的 RGB 像素") from error
        with Image.open(BytesIO(raw)) as image:
            buffer = BytesIO()
            image.convert("RGB").save(buffer, format="PNG", icc_profile=image.info.get("icc_profile"))
            raw = buffer.getvalue()
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".wiki-png-", dir=path.parent) as folder:
        pending = Path(folder) / "frame.png"
        pending.write_bytes(raw)
        path.hardlink_to(pending)
    return dict(success=True, data=dict(path=str(path), width=width, height=height,
        bytes=len(raw), frame=frame.get("frame"), sha256=hashlib.sha256(raw).hexdigest()), message="原始游戏 PNG 已保存")


def encode_gif(hub, args):
    """调用与 Wiki Skill 一起分发的验收工具。源目录、时间表和成品均来自本项目。"""
    frames = work_path(hub, args["frames"])
    timeline = work_path(hub, args["timeline"])
    output = work_path(hub, args["out"])
    if not frames.is_dir() or not timeline.is_file():
        raise RevError("请提供本轮真实 PNG 目录及时间戳文件")
    relative = Path("revolution-wiki/scripts/wiki_gif.py")
    home = Path(__file__).resolve()
    options = (home.parents[3] / "skills" / relative, home.parents[2] / "Skills" / relative,
               hub.workspace / ".codex/skills" / relative)
    encoder = next((path for path in options if path.is_file()), None)
    if encoder is None:
        raise RevError("当前插件未安装 Wiki GIF 质量工具")
    process = subprocess.run([sys.executable, "-X", "utf8", "-B", str(encoder), "--frames", str(frames),
        "--timeline", str(timeline), "--out", str(output), "--size", "1920x1080"],
        capture_output=True, text=True, encoding="utf-8", timeout=hub.timeout)
    if process.returncode:
        raise RevError(process.stderr.strip()[-1000:] or "GIF 编码器失败")
    return dict(success=True, data=json.loads(process.stdout), message="原始时间轴和解码画质验收通过")
