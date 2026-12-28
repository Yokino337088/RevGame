"""构建 RevPatch 补丁、生成 Player 基线、签署双端清单与本机预览目录。

GitHub 在没有签名密钥的步骤编译。发布步骤只读同一提交的产物，原生玩家包只带
入口及摘要。小游戏改规则时，客户端能跳过内置方法，变动宿主时则必须安装新版。
"""

import argparse
import base64
from dataclasses import dataclass
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
from urllib.parse import urlsplit

import release
import resource_groups as groups
import resource_catalog as v2


# 只有这个独立目录里的受限方法体可单独更新，RPC、宿主、场景和外部插件均属于基包。
PROJECT = "RevGame_Client/UnityProject/RevGame.Unity"
RULES = PROJECT + "/Assets/GameScripts/Core/Patches"
BRIDGE = PROJECT + "/Assets/GameScripts/Core/GameRulesPatch.g.cs"
COMPILER = "tools/Revolution.PatchCompiler"
# 审核目录中的每一项都属于基础包契约，变更必须重新出包。
ALLOWLIST = "tools/RevPolicy/revpatch_allowlist.json"
# 生成物只存在于独立的云端构建检出。固定 GUID 令不同包型可复用 Unity 导入缓存。
BASE = "Assets/Resources/RevPatchBase.json"
BASE_META = (b"fileFormatVersion: 2\nguid: d43538814bf146deb84aeaee0095f146\nTextScriptImporter:\n"
             b"  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n")
# 仅在 Player 构建检出里额外注册原生模板，远端只发 .rvp，绝不发布可执行程序集或源码。
AOT = "Assets/GameScripts/Core/GameRulesAot.g.cs"
AOT_META = (b"fileFormatVersion: 2\nguid: 722d4211873b4dd59c6aca643b7ca729\nMonoImporter:\n"
            b"  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n"
            b"  icon: {instanceID: 0}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n")
RECEIPT = ".revpatch-install.json"
# 限制与 RevPatch 客户端一致，尤其要在签发下载地址前对每项和总字节数分别设限。
DIGEST = re.compile(r"[0-9a-f]{64}")
METHOD_ID = re.compile(r"[A-Za-z][A-Za-z0-9_.-]{0,95}")
TYPE = r"(?:int|float|bool)"
SIGNATURE = re.compile(rf"{TYPE}\((?:{TYPE}(?:,{TYPE}){{0,7}})?\)")
CHANNELS = ("preview", "release")
MAX_ENVELOPE = 2 * 1024 * 1024


def sha(data):
    """所有内容地址都取原始字节的 SHA-256 小写十六进制值。"""
    return hashlib.sha256(data).hexdigest()


def git(*args):
    """从同一个 Git 检出读取完整树对象；不使用可能只有部分文件的稀疏工作目录。"""
    return subprocess.check_output(["git", "-C", str(release.REPO), *args], stdin=subprocess.DEVNULL)


def source_id():
    """返回生成本次代码与资源清单的精确源码提交。"""
    head = git("rev-parse", "HEAD").decode("ascii").strip()
    if not re.fullmatch(r"[0-9a-f]{40}", head):
        raise ValueError("发布目录需要可追溯的 Git SHA-1 提交号")
    return head


def commit_generation():
    """基础包不需访问远端，至少拒绝比这次安装来源还早的发布。"""
    return int(git("show", "-s", "--format=%ct", "HEAD")) * 1000


def modulus(lan=False):
    """只读取客户端应信任的公钥，签名私钥由受信任环境在最后一步单独提供。"""
    name = "patch_lan_public_key.txt" if lan else "patch_public_key.txt"
    value = (release.REPO / "tools/UnityCI" / name).read_text(encoding="ascii").strip()
    data = base64.b64decode(value, validate=True)
    if len(data) not in (256, 384, 512) or data[0] < 128:
        raise ValueError(f"{name} 的 RSA 公钥长度不受支持")
    if value == groups.public_key() or (lan and value == modulus()):
        raise ValueError("正式代码、资源与局域网预览必须各用独立的签名密钥")
    return value


def host_id(platform, compiler_host, contract):
    """由宿主源码、程序集、插件、安装设置和签名接口共同封闭可执行范围。

    原生入口也会调用未标记方法。若直接把整个规则目录忽略，那么把普通代码偷偷放进
    同一文件或改变签名就可能误用旧宿主。因此只剔除编译器已分析的 .cs 方法体，结构
    仍由 compiler_host 和 contract 保护。资源依赖关系另由资源清单的 compatibility 保护。
    """
    if platform not in groups.TARGETS:
        raise ValueError("RevPatch 仅签发 PC 和 Android 目录")
    policy = json.loads((release.REPO / ALLOWLIST).read_text(encoding="utf-8-sig"))
    # 对 V2 另建客户端代际。验证真实目录常量后，仅将三份受控生成数据移出宿主指纹。
    # 资源映射的 .meta 随其受控原件，RevSoundPath、方法桥、普通脚本及导入配置仍影响宿主。
    v2.path_constants(release.PROJECT / "Assets")
    digest = hashlib.sha256(groups.encode([2, platform, compiler_host, contract, modulus(), groups.public_key(),
                                           policy, v2.compatibility(platform, groups.ROOTS)]))
    paths = (PROJECT + "/Assets", PROJECT + "/Packages", PROJECT + "/ProjectSettings",
             PROJECT + "/csc.rsp", "tools/UnityCI/RevGameGameCiRelease.cs", ALLOWLIST)
    # 用 Git 对象和排序，消除 Windows 检出换行、大小写比较及 sparse checkout 的差异。
    for record in git("ls-tree", "-r", "-z", "HEAD", "--", *paths).split(b"\0"):
        if not record:
            continue
        path = record.split(b"\t", 1)[1].decode("utf-8")
        if path.startswith(RULES + "/") and path.lower().endswith(".cs"):
            continue
        asset = path.removeprefix(PROJECT + "/Assets/")
        original = asset.removesuffix(".meta")
        if original in v2.RESOURCE_DATA:
            continue
        # 目录自身的 GameRes.meta 和所有平台 .manifest/.meta 同属资源。绝不按后缀全局豁免 .meta。
        native = original.lower().endswith((".cs", ".asmdef", ".asmref", ".rsp", ".dll", ".winmd",
                                             ".so", ".aar", ".jar", ".java", ".kt", ".cpp", ".h", ".a"))
        if not native and original.partition("/")[0] in ("GameRes", "GameShader", "StreamingAssets", "WebGLTemplates", "Screenshots"):
            continue
        if asset.startswith("Plugins/RevGameCore/WebGL/"):
            continue
        if platform == "Android" and asset.startswith("Plugins/RevGameCore/x86_64/"):
            continue
        if platform == "PC" and asset.startswith("Plugins/Android/"):
            continue
        if path.endswith((".md", ".md.meta")):
            continue
        digest.update(b"\0" + record)
    return digest.hexdigest()


def file_bytes(folder, name):
    """只接受输出根下的普通文件，防止把外部内容混入签名包。"""
    path = folder / name
    if not path.is_file() or release.is_link(path) or path.resolve().parent != folder.resolve():
        raise ValueError(f"RevPatch 产物路径无效 {name}")
    return path.read_bytes()


@dataclass(frozen=True)
class Build:
    """一份已通过字节核对的规则编译结果，给两端的发布和原始安装包共用。"""

    # 所有构建结果都应追溯到 HEAD，未提交的本机预览规则另看 code_version。
    source: str
    # 剔除可替换方法体后剩下的结构，由编译器的语义分析生成。
    compiler_host: str
    # 有序方法名和签名摘要，用来拒绝旧桥无法调用的补丁。
    contract: str
    # 完整逻辑版本，和客户端约定按方法 ID 序拼接摘要和单 LF。
    code_version: str
    # 全部可更新方法，包括当前可直接执行基包原生版本的方法。
    files: list
    # 按摘要去重的补丁内容，签名与写入 Git 使用同一份已验字节。
    objects: dict
    # 基础包编译才有内容，普通逻辑发布和局域网预览不需要生成 AOT 源码。
    aot: bytes

    def manifest(self, platform, channel, generation, version, resources, root, notes):
        """构造联合清单。资源是已经签名的原始信封，客户端先验外层再验内层。"""
        if not DIGEST.fullmatch(version) or len(notes.encode("utf-16-le")) > 2 * 4096:
            raise ValueError("资源身份或更新说明长度无效")
        return dict(schema=1, platform=platform, channel=channel, generation=generation,
                    source=self.source, host=host_id(platform, self.compiler_host, self.contract),
                    contract=self.contract, codeVersion=self.code_version, resourceVersion=version,
                    resources=resources, root=root, notes=notes, files=self.files)


def read_build(folder):
    """签名和出包前都从磁盘重校验，限制目录、方法、大小及桥接源码。"""
    receipt = json.loads(file_bytes(folder, "source.json"))
    aot = b""
    if "aotSha256" in receipt:
        aot = file_bytes(folder, "aot.cs")
        if not aot or sha(aot) != receipt.pop("aotSha256"):
            raise ValueError("生成的 AOT 规则与编译回执不一致")
    if receipt != {"source": source_id()}:
        raise ValueError("RevPatch 产物与当前检出的源码不一致")
    # C# 桥必须已入库。CI 只在临时目录重建并比对，不偷偷更改将要打进 Player 的代码。
    generated = file_bytes(folder, "bridge.cs").decode("utf-8-sig").replace("\r\n", "\n")
    if generated != (release.REPO / BRIDGE).read_text(encoding="utf-8-sig"):
        raise ValueError(f"补丁入口或签名已变化，需重新生成 {BRIDGE} 并构建新版客户端")
    index = json.loads(file_bytes(folder, "index.json"))
    if aot:
        header = aot.decode("utf-8-sig").splitlines()
        if (len(header) < 3 or header[0] != "// <auto-generated/>"
                or not header[1].startswith("// RevPatch AOT v1") or index["contract"] not in header[1]):
            raise ValueError("AOT 模板的版本或方法契约与实际调用桥不一致")
    files = index["files"]
    if (index["schema"] != 1 or not DIGEST.fullmatch(index["host"]) or not isinstance(files, list)
            or not 1 <= len(files) <= 512):
        raise ValueError("RevPatch 编译器版本、宿主摘要或方法数量无效")
    previous = ""
    total = 0
    objects = {}
    contract = hashlib.sha256()
    code = hashlib.sha256()
    for entry in files:
        name, signature, size, digest = (entry[k] for k in ("id", "signature", "size", "sha256"))
        if (set(entry) != {"id", "signature", "size", "sha256"} or not METHOD_ID.fullmatch(name)
                or not SIGNATURE.fullmatch(signature) or previous >= name or not DIGEST.fullmatch(digest)
                or type(size) is not int or not 1 <= size <= 128 * 1024):
            raise ValueError("RevPatch 方法顺序、签名、大小或摘要无效")
        previous = name
        total += size
        if total > 8 * 1024 * 1024:
            raise ValueError("RevPatch 总体积超过 8 MiB")
        data = file_bytes(folder, digest + ".rvp")
        if len(data) != size or sha(data) != digest:
            raise ValueError(f"{name} 的补丁内容与编译清单不符")
        objects[digest] = data
        contract.update(f"{name}\n{signature}\n".encode("ascii"))
        code.update((digest + "\n").encode("ascii"))
    if index["contract"] != contract.hexdigest():
        raise ValueError("RevPatch 声明的方法签名与契约摘要不一致")
    # 每次读回编译产物都重比对双向全集，不能只校验“收到的方法都允许”而遗漏已删除的规则。
    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "RevPolicy"))
    try:
        import revpatch_guard
    finally:
        sys.path.pop(0)
    approved = revpatch_guard.rules((release.REPO / ALLOWLIST).read_bytes())
    if {item["id"]: item["signature"] for item in files} != approved:
        raise ValueError("REV250 RevPatch 真实方法目录与低频白名单不一致，拒绝签发和出包")
    return Build(source_id(), index["host"], index["contract"], code.hexdigest(), files, objects, aot)


def compile_rules(output, player=False):
    """只调用本次提交内的离线编译器，密钥不可进入 .NET 子进程。"""
    if os.environ.get("REVGAME_PATCH_SIGNATURE_KEY") or os.environ.get("REVGAME_ASSET_SIGNATURE_KEY"):
        raise ValueError("请把补丁编译和签名拆到不同的步骤")
    output = output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    head = source_id()
    # 预览、代码发布、原生出包走同一次静态调用检查。受限编译器的独立教学演示不走项目签发。
    subprocess.run([sys.executable, "-B", str(release.REPO / "tools/RevPolicy/check.py"), "--revpatch-only"],
                   cwd=release.REPO, stdin=subprocess.DEVNULL, check=True)
    # 工作目录指向 global.json，避免 Runner 上的 .NET 10 改变 SDK Roslyn 版本。
    arguments = ["dotnet", "run", "-c", "Release", "--", "build", "--source", str(release.REPO / RULES),
                 "--out", str(output), "--bridge", str(output / "bridge.cs")]
    if player:
        arguments.extend(("--aot", str(output / "aot.cs")))
    subprocess.run(arguments, cwd=release.REPO / COMPILER, stdin=subprocess.DEVNULL, check=True)
    receipt = {"source": head}
    if player:
        receipt["aotSha256"] = sha(file_bytes(output, "aot.cs"))
    (output / "source.json").write_bytes(groups.encode(receipt))
    build = read_build(output)
    print(f"RevPatch 编译通过 {len(build.files)} 个方法，{sum(map(len, build.objects.values()))} 字节，"
          f"逻辑版本 {build.code_version}")
    return build


def stage_player(folder, stash, platform, lite, preview):
    """只向 Player 临时检出注入可信基线，避免完整包为了构建或离线启动访问远端。"""
    build = read_build(folder)
    if not build.aot:
        raise ValueError("原生出包需要先运行 revpatch.py build --player 生成 AOT 规则")
    base = release.PROJECT / BASE
    aot = release.PROJECT / AOT
    receipt = stash / RECEIPT
    assets = release.PROJECT / "Assets"
    files = (base, base.with_suffix(".json.meta"), aot, aot.with_suffix(".cs.meta"))
    if (release.is_link(assets) or any(not path.parent.is_dir() or path.parent.resolve() != path.parent
                                      or path.exists() or path.is_symlink() for path in (*files, receipt))):
        raise ValueError("RevPatch 内置基线路径被占用或异常，不覆盖现有文件")
    selected = assets / "StreamingAssets" / platform
    if lite:
        # 这里位于 Lite 剥离之后、离线压缩之前，复用刚刚校验并写入的固定资源目录。
        delivery = json.loads((selected / "BuildManifest.json").read_text(encoding="utf-8-sig"))["delivery"]
        # Lite 剥离的只是物理 AB。首包仍要能对照所有 Core 和可选包的依赖与摘要。
        plan = {key: delivery[key] for key in ("schema", "platform", "compatibility", "map", "files")}
        signed = {key: value for key, value in delivery.items() if key not in ("modulus", "latest")}
        if (plan["platform"] != platform or delivery != groups.builtin(plan, signed)
                or not signed["root"] or signed["generation"] <= 0):
            raise ValueError("Lite 资源和 RevPatch 必须携带同一份 V2 全目录")
    else:
        delivery = groups.builtin(groups.catalog(selected))
    baseline = build.manifest(platform, "", commit_generation(), delivery["version"], "", "", "")
    raw = groups.encode(dict(modulus=modulus(), lanModulus=modulus(True) if preview else "",
                             baseline=baseline, delivery=delivery))
    if len(raw) > MAX_ENVELOPE:
        raise ValueError("RevPatch 内置清单过大")
    token = dict(sha256=sha(raw), aotSha256=sha(build.aot), source=build.source,
                 host=baseline["host"], contract=build.contract,
                 platform=platform, channel="preview" if preview else "release", resourceSchema=2,
                 codeVersion=build.code_version, resourceVersion=baseline["resourceVersion"])
    # 先留清理凭证。哪怕文件生成过程中断，也只会清理此次作业创建的文件。
    with receipt.open("xb") as stream:
        stream.write(groups.encode(token))
    for path, data in zip(files, (raw, BASE_META, build.aot, AOT_META), strict=True):
        with path.open("xb") as stream:
            stream.write(data)
    print(f"RevPatch {platform} 基线 {build.source}，宿主 {baseline['host']}，逻辑 {build.code_version}")
    return token


def verify_player(stash, expected):
    """Unity 构建后再次检查注入内容，拒绝其它步骤静默替换公钥、基线版本或 AOT 代码。"""
    base = release.PROJECT / BASE
    aot = release.PROJECT / AOT
    if (json.loads((stash / RECEIPT).read_bytes()) != expected or expected["source"] != source_id()
            or sha(file_bytes(base.parent, base.name)) != expected["sha256"]
            or file_bytes(base.parent, base.name + ".meta") != BASE_META
            or sha(file_bytes(aot.parent, aot.name)) != expected["aotSha256"]
            or file_bytes(aot.parent, aot.name + ".meta") != AOT_META):
        raise ValueError("Player 构建期间内置的 RevPatch 公钥、基线或 AOT 代码已改变")
    # 核对 Android 离线转换后真正交付的 BuildManifest，不能误把压缩后哈希塞进原始下载目录。
    metadata = json.loads(base.read_bytes())
    manifest = release.PROJECT / "Assets/StreamingAssets" / expected["platform"] / "BuildManifest.json"
    if not 0 < manifest.stat().st_size <= v2.MAX_SIGNED or expected["resourceSchema"] != 2:
        raise ValueError("V2 Player 目录过大或元数据协议错误")
    shipped = json.loads(manifest.read_bytes())
    if ("delivery" in shipped and shipped["delivery"] != metadata["delivery"]) or (
            "delivery" not in shipped and metadata["delivery"]["root"]):
        raise ValueError("V2 交付与安装包基线不一致")


def restore_player(stash):
    """清理本次检出的注入文件，不触碰已存在的资源与未授权文件。"""
    receipt = stash / RECEIPT
    if not receipt.exists():
        return
    if release.is_link(receipt):
        raise ValueError("RevPatch 临时凭证异常")
    token = json.loads(receipt.read_bytes())
    base = release.PROJECT / BASE
    aot = release.PROJECT / AOT
    retained = []
    for path, expected in ((aot, token["aotSha256"]), (aot.with_suffix(".cs.meta"), sha(AOT_META)),
                           (base, token["sha256"]), (base.with_suffix(".json.meta"), sha(BASE_META))):
        if path.exists() or path.is_symlink():
            if (path.parent.resolve() != path.parent or not path.is_file() or release.is_link(path)
                    or sha(file_bytes(path.parent, path.name)) != expected):
                retained.append(path.name)
                continue
            path.unlink()
    if retained:
        raise ValueError("拒绝删除已非本轮生成的文件 " + "、".join(retained))
    receipt.unlink()


def signed_index(manifest, key, lan=False):
    """复用既有签名格式，私钥分开使用，按客户端实际读取的输入长度收口。"""
    data = groups.sign(manifest, key, modulus(lan))
    if len(data) > MAX_ENVELOPE:
        raise ValueError("RevPatch 联合清单超过客户端 2 MiB 上限")
    return data


def published_generation(document, platform, channel):
    """发布时只采信本渠道已签批次，避免错误的历史索引抬高所有渠道的版本号。"""
    from cryptography.hazmat.primitives import hashes
    from cryptography.hazmat.primitives.asymmetric import padding, rsa
    raw = base64.b64decode(document["payload"], validate=True)
    signature = base64.b64decode(document["signature"], validate=True)
    key = rsa.RSAPublicNumbers(65537, int.from_bytes(base64.b64decode(modulus()), "big")).public_key()
    key.verify(signature, raw, padding.PKCS1v15(), hashes.SHA256())
    old = json.loads(raw)
    if (old["platform"] != platform or old["channel"] != channel or type(old["generation"]) is not int
            or not 0 < old["generation"] < 2 ** 63 - 1):
        raise ValueError("上次联合发布的平台、渠道或批次异常，请检查 game-assets")
    return old["generation"]


def preview_origin(origin):
    """仅允许带端口的 IPv4 局域网或回环地址，拒绝凭据、路径、查询及重定向来源。"""
    parsed = urlsplit(origin)
    address = ipaddress.IPv4Address(parsed.hostname)
    # 系统 Uri 会抹掉默认 80 端口，导致客户端拒绝非规范写法，故预览服务使用其它端口。
    if (not parsed.port or parsed.port == 80 or parsed.scheme != "http" or origin != f"http://{address}:{parsed.port}"
            or not any(address in ipaddress.IPv4Network(block)
                       for block in ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8"))):
        raise ValueError("预览地址应为 http://局域网IPv4:端口")
    return origin


def publish_file(root, relative, data):
    """将预览文件先写临时同级路径，校验后替换，避免手机读到半份发布。"""
    destination = root / relative
    if not destination.resolve().is_relative_to(root) or destination.is_symlink():
        raise ValueError("预览文件指向共享范围外")
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=destination.parent, delete=False) as stream:
        temp = Path(stream.name)
        try:
            stream.write(data)
            stream.flush()
        except Exception:
            stream.close()
            temp.unlink(missing_ok=True)
            raise
    try:
        os.replace(temp, destination)
    finally:
        temp.unlink(missing_ok=True)


def preview(platform, origin, output, key_path, notes):
    """局域网仅更新本机测试包的逻辑，不更新资源或向 GitHub 上传文件。"""
    origin = preview_origin(origin)
    output = output.resolve()
    if output.is_relative_to(release.REPO) and not output.is_relative_to(release.REPO / ".codex/work"):
        raise ValueError("预览目录需在仓库外或 .codex/work 内")
    from_pipe = str(key_path) == "-"
    if not from_pipe:
        key_path = key_path.resolve(strict=True)
        if (key_path.is_relative_to(release.REPO) or key_path.is_relative_to(output)
                or not key_path.is_file() or key_path.stat().st_size > 32768):
            raise ValueError("请使用仓库及预览目录之外的独立预览密钥")
    with tempfile.TemporaryDirectory(prefix="revpatch-lan-") as temp:
        build = compile_rules(Path(temp) / "compiled")
    plan = groups.catalog(release.PROJECT / "Assets/StreamingAssets" / platform)
    generation = max(time.time_ns() // 1_000_000, commit_generation() + 1)
    manifest = build.manifest(platform, "preview", generation, sha(groups.encode(plan)), "",
                              f"{origin}/{platform}/patches/", notes)
    # Windows 入口可解密 DPAPI 后仅经管道交付 PEM。Git 和编译器的 stdin 都已关闭。
    raw = sys.stdin.buffer.read(32769) if from_pipe else key_path.read_bytes()
    if not 1 <= len(raw) <= 32768:
        raise ValueError("预览签名资料为空或超过长度限制")
    envelope = signed_index(manifest, raw.decode("utf-8-sig").strip(), lan=True)
    del raw
    for digest, contents in build.objects.items():
        publish_file(output, f"{platform}/patches/{digest}.rvp", contents)
    latest = f"{platform}/updates/preview/latest.json"
    publish_file(output, latest, envelope)
    print(f"请用专用预览服务共享目录 {output}，手机检查 {origin}/{latest}")


def gate(original):
    """复用正式包同一提交的 CI 验收，检查初始代码及可能存在的 AB 回写提交。"""
    import release_checks
    api = os.environ.get("GITHUB_API_URL", "https://api.github.com")
    site = os.environ.get("GITHUB_SERVER_URL", "https://github.com")
    repository = os.environ["GITHUB_REPOSITORY"]

    def fetch(path):
        """回执查询步骤只读，不会替用户启动任何游戏出包流程。"""
        return release_checks.github_get(path, api, os.environ.get("GH_TOKEN"))

    for revision in dict.fromkeys((original, source_id())):
        if not re.fullmatch("[0-9a-f]{40}", revision):
            raise ValueError("补丁门禁缺少完整提交号")
        # 常规 CI 已经在跑时可等待 Unity 编译。完全没有回执时只容忍 API 列表短暂延迟。
        appeared_by = time.monotonic() + 90

        def read():
            """机器人回写后回执列表可能稍晚出现，短时缺失和进行中一样继续等待。"""
            results = release_checks.read_checks(fetch, repository, revision, site)
            if time.monotonic() >= appeared_by:
                return results
            return [release_checks.CheckResult(item.name, "queued", item.url)
                    if item.status == "未找到该提交的 main 常规检查" else item for item in results]

        verified = release_checks.wait_for_checks(read, timeout=3600, interval=15)
        if not verified or any(item.status != "success" for item in verified):
            raise RuntimeError(f"RevPatch 拒绝签发未通过常规 CI 的提交 {revision}，检查结果 {verified}")
        print(f"RevPatch 已核对提交 {revision} 的常规 CI")


def main():
    """只提供无密钥构建、同提交 CI 门禁与局域网预览三个命令，正式签发由现有单写者执行。"""
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(required=True, dest="operation")
    build = commands.add_parser("build", help="生成受限 C# 补丁并确认调用桥已同步")
    build.add_argument("--out", type=Path, required=True)
    build.add_argument("--player", action="store_true", help="仅在基础包构建时另外生成 AOT 静态代码")
    checks = commands.add_parser("gate", help="核对云端源提交和 AB 回写提交的 CI 结果")
    checks.add_argument("--source", required=True)
    lan = commands.add_parser("lan", help="仅为测试包准备局域网签名目录")
    lan.add_argument("--out", type=Path, required=True)
    lan.add_argument("--key-file", type=Path, required=True, help="仓库和共享目录外的预览 PEM，填 - 从标准输入读取")
    lan.add_argument("--platform", choices=tuple(groups.TARGETS), required=True)
    lan.add_argument("--origin", required=True, help="如 http://192.168.1.20:8765，不含路径")
    lan.add_argument("--notes", default="局域网开发预览，仅应用逻辑变化")
    args = parser.parse_args()
    if args.operation == "build":
        compile_rules(args.out, args.player)
    elif args.operation == "gate":
        gate(args.source)
    else:
        preview(args.platform, args.origin, args.out, args.key_file, args.notes)


if __name__ == "__main__":
    main()
