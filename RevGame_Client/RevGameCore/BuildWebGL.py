"""使用项目 Unity 自带的 Emscripten 构建 wasm32 决斗库并运行原生回归。"""

import argparse
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory


def build(editor: Path, output: Path) -> None:
    """先验证同一静态库能在 Node 运行，再原子替换 Unity 使用的归档。"""
    # 从此脚本的位置找到原生源码，命令可从任意目录启动。
    core = Path(__file__).resolve().parent
    # 工具版本跟随目标 Unity 安装，确保归档能被同一版 WebGL Player 链接。
    toolchain = editor.resolve().parent / "Data/PlaybackEngines/WebGLSupport/BuildTools/Emscripten"
    # 选用 Unity 自带的 Python 解释器来启动 Emscripten 脚本。
    python = toolchain / "python/python.exe"
    # Emscripten 子目录提供 C++ 编译与静态归档入口。
    emscripten = toolchain / "emscripten"
    # Unity 配套的 Node 用于执行构建出的 wasm32 测试。
    node = toolchain / "node/node.exe"
    # 由这份配置记录工具链内部依赖的位置。
    config = toolchain / ".emscripten"
    # 在产生任何输出前一次检查所有需要的文件。
    for tool in (python, emscripten / "em++.py", emscripten / "emar.py", node, config):
        # 即使只缺一项工具也不能完成整套编译和验证。
        if not tool.is_file():
            # 报错中保留缺失文件的具体路径，方便定位安装组件。
            raise FileNotFoundError(f"Unity WebGL 工具链缺少 {tool}")

    # 子进程继承 Unity 配套工具配置。中文路径下用 UTF-8 读取 LLVM 输出。
    environment = {**os.environ, "EM_CONFIG": str(config), "PYTHONUTF8": "1"}
    # 先解析最终输出的绝对路径，后续暂存和发布都以此为准。
    output = output.resolve()
    # 创建可能缺失的归档父目录，可以重入已经存在的目录。
    output.parent.mkdir(parents=True, exist_ok=True)
    # 把编译和测试的中间产物放在临时目录，结束或失败时一起清理。
    with TemporaryDirectory(prefix="revgame-core-webgl-") as work:
        # 将临时目录转成 Path，便于安全拼接各个产物名。
        folder = Path(work)
        # 先在构建目录生成候选归档，暂时不覆盖 Unity 当前使用的文件。
        archive = folder / "libRevGameCore.a"
        # 所有生产翻译单元与测试共用相同的 C++17、优化和头文件设置。
        compiler = [str(python), str(emscripten / "em++.py"), "-std=c++17", "-O2", "-I", str(core / "Include")]
        # 记录每个已编译对象的路径，随后交给归档器。
        objects = []
        # Source 目录只包含生产翻译单元。测试单独链接归档，覆盖同一批 C ABI 符号。
        for source in sorted((core / "Source").glob("*.cpp")):
            # 每个源文件单独对应一个对象文件。
            obj = folder / (source.stem + ".o")
            # 只编译该源文件；碰到错误立即停止，防止发布不完整归档。
            subprocess.run([*compiler, "-c", str(source), "-o", str(obj)], check=True, env=environment)
            # 编译成功才把这个对象加到要归档的列表。
            objects.append(str(obj))
        # 使用 Unity 配套归档工具把所有生产对象打入同一静态库。
        subprocess.run([str(python), str(emscripten / "emar.py"), "rcs", str(archive), *objects],
                       check=True, env=environment)
        # 测试的 JS 入口也写在临时构建目录。
        probe = folder / "RevGameCoreChecks.js"
        # 将真实 C ABI 测试源码链接到刚生成的候选归档。
        subprocess.run([*compiler, str(core / "Tests/PipeChecks.cpp"), str(archive),
                        # 把运行目标限制为 Node，并将 wasm 内容嵌到单个 JS 文件。
                        "-s", "ENVIRONMENT=node", "-s", "SINGLE_FILE=1", "-o", str(probe)],
                       check=True, env=environment)
        # 先执行回归入口；进程异常退出即停止，目标原有归档不会被替换。
        subprocess.run([str(node), str(probe)], check=True, env=environment)

        # 检查通过后在目标文件系统原子发布，Unity 不会读到半个 .a。
        # 暂存建在最终输出同一文件系统，保证后续 replace 不跨盘。
        with TemporaryDirectory(prefix=".revgame-core-stage-", dir=output.parent) as staging:
            # 使用与候选归档相同的文件名构造这个暂存路径。
            ready = Path(staging) / archive.name
            # 将已通过回归的归档完整复制到目标盘暂存目录。
            ready.write_bytes(archive.read_bytes())
            # 暂存复制完成后原子替换目标文件，返回时 Unity 可见的是完整归档。
            ready.replace(output)
    # 只在链接、测试和发布都成功之后报告最终输出路径。
    print(f"WebGL 决斗归档已构建并通过测试：{output}")


def main() -> None:
    """接收显式 Unity.exe 和归档路径。构建失败时保留原有归档。"""
    # 命令帮助文字沿用模块开头的用途说明。
    parser = argparse.ArgumentParser(description=__doc__)
    # 要求指定实际的 Unity.exe，据此寻找同版本的 WebGL 支持。
    parser.add_argument("--unity", type=Path, required=True, help="目标 Unity Editor 的 Unity.exe")
    # 归档输出必须由调用方明确指定。
    parser.add_argument("--output", type=Path, required=True, help="生成的 libRevGameCore.a 路径")
    # 校验命令行中这两个必需参数是否给齐。
    arguments = parser.parse_args()
    # 解析成功才将路径交给实际构建流程。
    build(arguments.unity, arguments.output)


# 作为脚本执行才构建；作为模块导入时只定义入口。
if __name__ == "__main__":
    # 从命令行参数开启一次构建。
    main()
