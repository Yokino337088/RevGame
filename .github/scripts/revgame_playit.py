"""为手动联机测试验证固定 Playit 入口并管理两个进程的生命周期。"""

import ipaddress
import os
import re
import threading
import secrets
import signal
import socket
import subprocess
import time

# 固定官方镜像摘要，避免每次启动自动切换 Agent 版本。
IMAGE = "ghcr.io/playit-cloud/playit-agent@sha256:aa410c5bc0df8228d32c41adcd20572e9702ba08fcabf55b40aeafac5c1d0958"
CONTAINER = "revgame-playit"
GATE_PORT = 20000


def read_endpoint():
    """只接受首次设定的公网 IPv4 和端口，配置异常时拒绝开放服务。"""
    address, _, port = os.environ["PLAYIT_ENDPOINT"].strip().partition(":")
    try:
        host = ipaddress.IPv4Address(address)
        if host.is_global and not host.is_multicast and 1 <= int(port) <= 65535:
            return str(host), int(port)
    except ValueError:
        pass
    raise SystemExit("请在仓库 Variables 设置 PLAYIT_ENDPOINT，格式为公网IPv4:外部端口")


def check_agent():
    """Agent 退出时立即结束测试，避免继续显示失效的地址。"""
    state = subprocess.check_output(
        ["docker", "inspect", "-f", "{{.State.Running}}", CONTAINER], text=True
    )
    if state.strip() != "true":
        raise SystemExit("Playit Agent 已退出，请检查专用 Agent 密钥和隧道配置。")


def verify_route(endpoint):
    """在 Gate 启动前借用本地端口，验证固定公网入口双向传输原始 UDP 数据。"""
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as gate, socket.socket(
        socket.AF_INET, socket.SOCK_DGRAM
    ) as player:
        gate.bind(("127.0.0.1", GATE_PORT))
        gate.settimeout(1)
        player.settimeout(1)
        player.connect(endpoint)
        # 仅响应本次随机挑战，避免向其他访问者提供回显服务。
        challenge = secrets.token_bytes(32)
        response = secrets.token_bytes(32)
        deadline = time.monotonic() + 90
        while time.monotonic() < deadline:
            check_agent()
            try:
                player.send(challenge)
                packet, peer = gate.recvfrom(256)
                if packet == challenge:
                    gate.sendto(response, peer)
                    if player.recv(256) == response:
                        return
            except (TimeoutError, ConnectionRefusedError):
                pass
            time.sleep(1)
    raise SystemExit("固定入口双向 UDP 验证超时。请核对分配地址、Agent、UDP 映射和 Proxy Protocol。")


def relay_console(stream, ready):
    """持续排空标准输出与错误，识别就绪标记，并隔离玩家文本与 Actions 控制指令。"""
    scenes = listening = False
    for line in stream:
        scenes |= "Startup Complete SceneCount:5" in line
        # 新版公网分流器持有原 UDP 端口，关闭实时链时仍兼容直连模式。
        listening |= (f"Outer KCPServer Listen 0.0.0.0:{GATE_PORT}" in line or
                      f"UDP mux Listen 0.0.0.0:{GATE_PORT} KCP loopback" in line)
        # 昵称等不可信文本不能触发工作流命令；屏蔽恢复凭据和常见密钥字段。
        text = re.sub(r"(?i)[0-9a-f]{64,}", "[已遮盖]", line.rstrip())
        text = re.sub(r"(?i)(token|secret_key|password|authorization)\s*[:=].*", r"\1=[已遮盖]", text)
        print("[服务端] " + text.replace("##[", "# #[").replace("::", ": :"), flush=True)
        if scenes and listening and not ready.is_set():
            ready.set()


def wait_for_gate(server, ready):
    """等待读日志线程确认五个场景及 Gate 端口，退出时及时报告错误。"""
    for _ in range(60):
        if server.poll() is not None:
            raise SystemExit(f"服务端启动时退出，退出码 {server.returncode}")
        if ready.wait(1):
            return
    raise SystemExit("Fantasy 五个场景或 KCP 监听未在 60 秒内就绪。")


def serve(endpoint, minutes):
    """实时打印地址并监控服务端，限时结束或取消时先停止游戏进程。"""
    ready = threading.Event()
    with subprocess.Popen(
        ["./Main", "--m", "Release", "--pid", "1"],
        cwd=".linux-server",
        env={**os.environ, "REVGAME_PUBLIC_HOST": endpoint[0]},
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        encoding="utf-8",
        errors="replace",
    ) as server:
        reader = threading.Thread(target=relay_console, args=(server.stdout, ready), daemon=True)
        reader.start()
        try:
            wait_for_gate(server, ready)
            check_agent()
            address = f"{endpoint[0]}:{endpoint[1]}"
            print(f"::notice::玩家连接地址 {address}，本轮测试 {minutes} 分钟")
            with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as summary:
                summary.write(f"### 本次测试入口 `{address}`\n\n仅在开服步骤运行期间可连接。\n")
            deadline = time.monotonic() + minutes * 60
            while (remaining := deadline - time.monotonic()) > 0:
                check_agent()
                print(f"玩家连接地址 {address}，剩余约 {int(remaining)} 秒")
                try:
                    code = server.wait(timeout=min(60, remaining))
                except subprocess.TimeoutExpired:
                    continue
                raise SystemExit(f"服务端提前退出，退出码 {code}")
        finally:
            if server.poll() is None:
                server.terminate()
                try:
                    server.wait(timeout=4)
                except subprocess.TimeoutExpired:
                    server.kill()
                    server.wait()
            # 尾部断线和异常信息写完后再关闭管道。
            reader.join(timeout=2)


def cancel(signum, frame):
    """将 Runner 的取消信号转成正常的清理路径。"""
    raise SystemExit(128 + signum)


def main():
    """只向 Docker 传入 Agent 密钥，游戏进程和缓存都不接触该密钥。"""
    # 首次绑定时 Playit 要求 Agent 先上线，创建隧道后才能取得固定地址。
    endpoint = read_endpoint() if os.environ.get("PLAYIT_ENDPOINT", "").strip() else None
    minutes = int(os.environ["TEST_MINUTES"])
    # 手动菜单之外的调用也必须遵守两小时上限。
    if not 1 <= minutes <= 120:
        raise SystemExit("测试时长必须在 1 到 120 分钟之间。")
    key = os.environ.pop("SECRET_KEY", "")
    if not key:
        raise SystemExit("请在仓库 Secrets 设置 PLAYIT_SECRET_KEY。")
    signal.signal(signal.SIGTERM, cancel)
    signal.signal(signal.SIGINT, cancel)
    try:
        subprocess.run(
            ["docker", "run", "-d", "--name", CONTAINER, "--network", "host",
             "-e", "SECRET_KEY", IMAGE],
            env={**os.environ, "SECRET_KEY": key},
            check=True,
        )
        if endpoint is None:
            # 仓库变量在排队时确定，本次只保留绑定窗口，下次运行才开放游戏服务。
            print("::notice::首次绑定模式，容器已启动。请在 Playit 确认上线并创建 UDP 隧道，"
                  "保存 PLAYIT_ENDPOINT 后取消本次运行并重新开服。最多等待 10 分钟。")
            for _ in range(60):
                check_agent()
                time.sleep(10)
            return
        verify_route(endpoint)
        serve(endpoint, minutes)
    finally:
        subprocess.run(["docker", "rm", "-f", CONTAINER], check=False)


if __name__ == "__main__":
    main()
