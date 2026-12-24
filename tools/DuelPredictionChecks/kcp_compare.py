"""CI 回环 UDP 代理，配置和计时均限本次独立临时目录。"""
import asyncio as aio
import json
import os
from pathlib import Path
import random
import sys
import struct
import xml.etree.ElementTree as ET

# 往返毫秒、单向抖动幅度、时间格丢弃概率。
PROFILES = dict(steady300=(300, 0, 0), clean=(0, 0, 0), near=(50, 5, 0), medium=(150, 20, 1), far=(250, 40, 2),
                high=(350, 80, 3), extreme=(500, 100, 5), asym=(400, 20, 0), single=(300, 40, 5),
                burst=(150, 5, 0), spike=(150, 5, 0), outage=(150, 5, 0), limited=(150, 5, 0),
                disk=(50, 5, 0), fallback=(150, 5, 0), reorder=(250, 100, 0),
                upstream=(300, 10, 0), downstream=(300, 10, 0), ackloss=(300, 10, 0),
                burst3=(300, 10, 0), burst10=(300, 10, 0), blackout=(300, 10, 0))
HOST = "127.0.0.1"


class Route(aio.DatagramProtocol):
    """每席一对双向套接字，握手阶段直通，进入决斗后才计量。"""

    def __init__(self, stats, index, direction):
        # 同一测试内两席共享带宽和故障起点。
        self.stats, self.index, self.direction = stats, index, direction
        self.target = None
        self.burst = 0
        # 每条会话的每个方向单独按 KCP 片段序号统计重复发送。
        self.seen = set()

    def connection_made(self, transport):
        # 持有到测试退出，转发只用对侧套接字。
        self.socket = transport

    def datagram_received(self, data, addr):
        # 为服务器回包记录实际的客户端端口。
        if self.direction == 0:
            self.target = addr
        loop = aio.get_running_loop()
        now = loop.time()
        stats = self.stats
        marker = stats["marker"]
        if stats["start"] is None and marker.exists():
            stats["seats"] = list(map(int, marker.read_text().split(",")))
            stats["start"] = now
        if self.index % 4 not in stats["seats"] or not marker.exists():
            self.other.socket.sendto(data, self.other.target)
            return
        elapsed = int((now - stats["start"]) * 1000)
        seat = stats["seats"].index(self.index % 4)
        profile = stats["profile"]
        rtt, jitter, loss = PROFILES[profile]
        if not seat and profile in ("asym", "single", "burst", "spike", "outage"):
            rtt, jitter, loss = 50, 5, 0
        # 每十毫秒同席同方向使用相同故障，两个版本的包数差异不会平移后面的时间表。
        rng = random.Random(20261224 + stats["seed"] * 1000000 + 4 * (elapsed // 10) + 2 * seat + self.direction)
        discard = rng.randrange(100) < loss
        delay = max(0, rtt / 2 + rng.randint(-jitter, jitter)) / 1000
        if seat and profile == "outage" and 1000 <= elapsed < 4000:
            discard = True
        if seat and profile == "spike" and elapsed % 2000 < 350:
            delay += .15
        if seat and profile == "burst" and elapsed >= 1500 and self.burst < 5:
            self.burst += 1
            discard = True
        stats["bytes"] += len(data)
        # 读取自身测试链路上的 KCP 公开头，不记录玩家载荷和凭据。
        commands = []
        if data[0] == 6:
            offset = 5
            while offset + 24 <= len(data):
                _, cmd, _, _, _, sn, _, length = struct.unpack_from("<IBBHIIII", data, offset)
                commands.append(cmd)
                if cmd == 81:
                    if sn in self.seen:
                        stats["retransmits"] += 1
                        if self.direction == 0 and (self.index >= 4) == stats["secondary"]:
                            stats["measuredResends"] += 1
                    self.seen.add(sn)
                offset += 24 + length
        if seat and profile == "fallback" and self.index >= 4 and 1000 <= elapsed < 3500:
            discard = True
        if seat and profile == "blackout" and 1000 <= elapsed < 2000:
            discard = True
        if profile == "ackloss" and commands and all(cmd == 82 for cmd in commands) and rng.randrange(100) < 20:
            discard = True
        if seat and elapsed >= 1500:
            if profile in ("upstream", "downstream") and self.direction == int(profile == "downstream") and self.burst == 0:
                discard = True
                self.burst += 1
            if profile in ("burst3", "burst10") and self.burst < int(profile[5:]):
                discard = True
                self.burst += 1
        if discard:
            stats["dropped"] += 1
            return
        if profile == "limited":
            finish = stats["finish"]
            finish[self.direction] = max(now, finish[self.direction]) + len(data) / 16000
            delay += finish[self.direction] - now
        loop.call_later(delay, self.other.socket.sendto, data, self.other.target)


async def run(folder, mode, profile):
    """两个版本独立运行，使用同一个探针和相同原生库。"""
    server, probe = folder / mode, folder / "probe"
    marker = probe / "active"
    marker.unlink(missing_ok=True)
    cfg = ET.parse(server / "Fantasy.config")
    ET.register_namespace("", "http://fantasy.net/config")
    scenes = cfg.find(".//{*}scenes")
    for item in list(scenes):
        if item.get("sceneTypeString") != "Gate":
            scenes.remove(item)
    gate = scenes[0]
    port = int(gate.get("outerPort"))
    gate.attrib.update(networkProtocol="", outerPort="0", innerPort="21102")
    cfg.write(probe / "Fantasy.config", encoding="utf-8", xml_declaration=True)
    env = dict(os.environ, REVGAME_PUBLIC_HOST=HOST, REVGO_TEST_PROFILE=profile)
    trace, output = folder / (mode + ".log"), folder / (mode + ".client")
    stats = dict(marker=marker, seats=[], start=None, bytes=0, dropped=0, finish=[0, 0], profile=profile)
    trial = mode in ("primary", "dual", "udp")
    stats.update(seed=int(os.environ.get("REVGO_SEED", 0)), retransmits=0,
                 secondary=mode == "dual", measuredResends=0)
    client, routes = None, []
    with trace.open("wb") as log, output.open("wb") as out:
        service = await aio.create_subprocess_exec("dotnet", "Main.dll", "--m", "Release", "--pid", "1",
                                                   cwd=server, stdout=log, stderr=log, env=env)
        try:
            for _ in range(300):
                if "Startup Complete SceneCount:5" in trace.read_text(errors="replace"):
                    break
                if service.returncode is not None:
                    raise RuntimeError("服务启动失败")
                await aio.sleep(.1)
            else:
                raise TimeoutError("等待五个场景启动超时")
            loop = aio.get_running_loop()
            for index in range(8 if trial else 4):
                front, back = (Route(stats, index, d) for d in range(2))
                front.other, back.other = back, front
                routes.extend([front, back])
                await loop.create_datagram_endpoint(lambda: front, local_addr=(HOST, 22001 + index))
                await loop.create_datagram_endpoint(lambda: back, remote_addr=(HOST, port))
            env.update(REVGO_LOAD_ENDPOINT=HOST + ":22001", REVGO_LOAD_PLAYERS="4", REVGO_LOAD_BUCKETS="1",
                       REVGO_LOAD_TURNS="30", REVGO_LOAD_DUEL_ROOMS="1", REVGO_BENCH=mode)
            client = await aio.create_subprocess_exec("dotnet", "GoRelayProbe.dll", "--m", "Develop",
                                                      cwd=probe, stdout=out, stderr=out, env=env)
            if await aio.wait_for(client.wait(), 150 if trial else 75) or not stats["bytes"]:
                raise RuntimeError("探针失败或无代理流量")
            lines = output.read_text(errors="replace").splitlines()
            if trial:
                result = json.loads(next(x.split("TRIAL_PASS ", 1)[1] for x in lines if "TRIAL_PASS " in x))
                result.update(profile=profile, bytes=stats["bytes"], dropped=stats["dropped"],
                              retransmits=stats["retransmits"])
                # 官方实现的 Transmissions 记录超时重传。代理按原发送端重复序号估计其余快速重传。
                result["fastEstimate"] = max(0, stats["measuredResends"] - result["timeouts"])
                events = {"C1_RX": [[], []], "C1_SEAL": [[], []]}
                for row in trace.read_text(errors="replace").splitlines():
                    for event, groups in events.items():
                        if row.startswith(event + " "):
                            _, side, seq, stamp = row.split()
                            groups[int(side) - 1].append((int(seq), int(stamp)))
                # 同机单调时钟以序号关联；累计上界越过某序号也代表携带了该按钮。
                result.update(up=[], seal=[], delivery=[])
                for side, pair in enumerate(result.pop("stamps")):
                    for seq, (sent, ack) in enumerate(zip(pair["sent"], pair["ack"]), 1):
                        rx, sealed = (next(t for n, t in events[key][side] if n >= seq)
                                      for key in ("C1_RX", "C1_SEAL"))
                        if not sent <= rx <= sealed <= ack:
                            raise RuntimeError("操作时间线次序错误")
                        for key, ticks in (("up", rx - sent), ("seal", sealed - rx), ("delivery", ack - sealed)):
                            result[key].append(round(ticks * 1000 / result["frequency"], 3))
                return result
            result = json.loads(next(x.split("LINK_PASS ", 1)[1] for x in lines if "LINK_PASS " in x))
            result.update(profile=profile, bytes=stats["bytes"], dropped=stats["dropped"])
            # 单调时间由实际处理 RPC 的服务器记录。缺样本必须失败，避免把网络往返标成处理时间。
            timings = sorted(int(row.split("LINK_SERVER_US ")[-1]) for row in trace.read_text(errors="replace").splitlines()
                             if "LINK_SERVER_US " in row)
            if len(timings) != result["requests"]:
                raise RuntimeError(f"服务器与客户端计数不符 {len(timings)} / {result['requests']}")
            result["serverP95"] = timings[(len(timings) * 95 + 99) // 100 - 1] / 1000
            print("KCP_RESULT", json.dumps(result), flush=True)
            return result
        except Exception:
            print(output.read_text(errors="replace")[-2400:], trace.read_text(errors="replace")[-1200:])
            raise
        finally:
            for proc in (client, service):
                if proc and proc.returncode is None:
                    proc.kill()
                    await proc.wait()
            for route in routes:
                if hasattr(route, "socket"):
                    route.socket.close()
            marker.unlink(missing_ok=True)


if __name__ == "__main__":
    # 分开事件循环清理未交付的延迟数据报，避免污染下一个版本。
    root, name = Path(sys.argv[1]).resolve(), sys.argv[2]
    results = [aio.run(run(root, mode, name)) for mode in ("before", "after")]
    Path(name + ".json").write_text(json.dumps(results, indent=2))
