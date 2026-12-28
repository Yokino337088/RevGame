"""在已校验的原包上计算 Lite 闭包。发布使用独立 Git 索引，绝不切换开发工作区。"""
import argparse
import base64
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

import release
import resource_catalog as v2


# 发行与 RevPolicy 使用同一份分组声明，新增未归组的包不能静默进入 Lite。
OWNERSHIP = json.loads(Path(__file__).with_name("resource_ownership.json").read_text(encoding="utf-8"))
ROOTS = {group: tuple(prefixes) for group, prefixes in OWNERSHIP["roots"].items()}
RAW = "https://raw.githubusercontent.com/Yokino337088/RevGame"
# 玩家下载前经预算服务取得一次性跳转，原件仍在不可变的 game-assets 提交中。
LITE_GATE = "https://revgame-quota-yokino.pages.dev/lite/"
TARGETS = {"PC": "StandaloneWindows64", "Android": "Android"}
# V1 资源、更新清单与固定提交永不改写。新客户端只检查 V2 命名空间。
UPDATES = "updates/v2"


def bundle_root(commit, platform, version):
    """只生成能用固定提交复核实际大小的分包地址，禁止客户端传入任意源站。"""
    if (platform not in TARGETS or not re.fullmatch("[0-9a-f]{40}", commit)
            or not re.fullmatch("[0-9a-f]{64}", version)):
        raise ValueError("分包下载入口的版本或平台无效")
    return f"{LITE_GATE}{version}/{commit}/{platform}/bundles/"


def encode(value):
    """保留旧发布工具的公开入口，所有 V2 文件统一使用同一确定性编码。"""
    return v2.encode(value)


def catalog(folder):
    """从平台主清单的直接依赖计算 Core 与各可选入口的完整范围。"""
    import release_asset_bundles as ab
    platform = folder.name
    assets = folder.parent.parent
    doc, _ = release.bundle_manifest_inventory(folder.parent, TARGETS[platform], platform)
    rows = {row["name"]: row for row in doc["bundles"]}
    if len(rows) != len(doc["bundles"]) or doc.get(ab.GENERATED_FIELD) != ab.generated_digest(assets):
        raise ValueError("V2 包名重复，或映射/路径常量与这批 AB 不一致")
    graph = v2.dependencies(folder, rows)
    reachable = v2.closures(graph)

    def closure(roots):
        """把根和所有传递依赖合并，避免重复加载共享 AB。"""
        result = set(roots)
        for name in roots:
            result.update(reachable[name])
        return result

    groups = {key: {name for name in rows if name.startswith(prefix)} for key, prefix in ROOTS.items()}
    optional_names = set().union(*groups.values())
    core = closure(set(rows) - optional_names)
    unexpected = (core - set(OWNERSHIP["core"])) | (core & optional_names)
    if unexpected:
        raise ValueError(f"{platform} 未登记首包或可选包回流：{sorted(unexpected)}")
    if not {"ui_loading", "font_cjk"}.issubset(core):
        raise ValueError("启动依赖缺失")
    optional = {key: closure(roots) - core for key, roots in groups.items()}
    files = []
    for name in sorted(rows):
        row = rows[name]
        files.append(dict(name=name, size=row["size"], sha256=row["sha256"],
                          groups=sorted(key for key, members in optional.items() if name in members),
                          dependencies=sorted(graph[name])))
    plan = dict(schema=2, platform=platform, files=files, map=v2.map_bytes(assets),
                compatibility=v2.compatibility(platform, ROOTS))
    v2.validate(plan, ROOTS)
    v2.path_constants(assets)
    for key in groups:
        print(platform, key, sum(item["size"] for item in files if key in item["groups"]))
    return plan


def public_key():
    """客户端只内置公钥。私钥由受信任的 main 发布作业读取。"""
    return Path(__file__).with_name("asset_public_key.txt").read_text(encoding="ascii").strip()


def sign(payload, key, expected_modulus=None):
    """对清单原始 UTF-8 字节签名。资源、逻辑、预览各自校对公钥，禁止串用私钥。"""
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import padding, rsa
    private = serialization.load_pem_private_key(key.encode(), password=None)
    expected = expected_modulus if expected_modulus is not None else public_key()
    if (not isinstance(private, rsa.RSAPrivateKey) or private.public_key().public_numbers().e != 65537
            or private.key_size < 2048 or int.from_bytes(base64.b64decode(expected, validate=True), "big")
            != private.public_key().public_numbers().n):
        raise ValueError("签名密钥与安装包信任根不匹配")
    data = encode(payload)
    signature = private.sign(data, padding.PKCS1v15(), hashes.SHA256())
    private.public_key().verify(signature, data, padding.PKCS1v15(), hashes.SHA256())
    envelope = dict(payload=base64.b64encode(data).decode(), signature=base64.b64encode(signature).decode())
    if "version" in payload:
        # 保留已有 Lite 下载器从外层读取资源版本的格式。
        envelope["version"] = payload["version"]
    return encode(envelope)


def detached(payload, key):
    """固定提交中的目录和预算许可都提供独立签名，Worker 用内置资源公钥验原始字节。"""
    envelope = json.loads(sign(json.loads(payload), key))
    if base64.b64decode(envelope["payload"], validate=True) != payload:
        raise ValueError("签名目录编码发生变化")
    return envelope["signature"].encode("ascii")


def builtin(plan, delivery=None):
    """Full 仅使用已验本地清单；Lite 额外保留已签版本绑定的下载根。两个包型都携带全体条目。"""
    v2.validate(plan, ROOTS)
    version = v2.digest(encode(plan))
    if delivery is None:
        delivery = dict(plan, version=version, generation=0, root="")
    elif (delivery.get("version") != version or not all(delivery.get(key) == value for key, value in plan.items())
          or set(delivery) != set(plan) | {"root", "version", "generation"}):
        raise ValueError("Lite 交付清单与同版全量安装目录不符")
    return dict(delivery, modulus=public_key(), latest=f"{RAW}/game-assets/{plan['platform']}/{UPDATES}/resources.json")


def update_notes(old, current):
    """计算本批代码差异和升级原因，下载大小另由各个设备根据自身缓存估算。"""
    before = {item["id"]: item["sha256"] for item in old.get("files", [])}
    changed = [row for row in current["files"] if before.get(row["id"]) != row["sha256"]]
    upgrade = bool(old) and any(old.get(k) != current[k] for k in ("host", "contract", "compatibility"))
    notes = "基础程序或接口已变化，请安装新版客户端。" if upgrade else ""
    if old.get("resourceVersion") != current["resourceVersion"]:
        notes += "游戏资源已更新。"
    notes += f"本次涉及 {len(changed)} 个逻辑方法。"
    if changed:
        notes += " " + "、".join(item["id"] for item in changed[:12])
    return notes, changed, upgrade


def publish(revpatch_folder=None):
    """保留所有 V1 文件，先形成 V2 不可变内容，再一次快进发布资源、测试和正式联合指针。"""
    import revpatch

    asset_key = os.environ.pop("REVGAME_ASSET_SIGNATURE_KEY", "")
    patch_key = os.environ.pop("REVGAME_PATCH_SIGNATURE_KEY", "")
    if revpatch_folder is None or not asset_key.strip() or not patch_key.strip():
        raise ValueError("V2 必须由同一提交的补丁、资源及两把独立密钥共同签发，原 V1 / V2 保持不动")
    build = revpatch.read_build(revpatch_folder)
    assets = release.PROJECT / "Assets"
    base = assets / "StreamingAssets"
    constants = v2.path_constants(assets)
    key_id = v2.digest(revpatch.modulus().encode("ascii"))
    source = revpatch.source_id()
    published = max(time.time_ns() // 1_000_000, revpatch.commit_generation() + 1)
    with tempfile.TemporaryDirectory() as tmp:
        env = dict(os.environ, GIT_INDEX_FILE=str(Path(tmp) / "index"))

        def git(*args, data=None):
            """使用专用索引，不切换宿主检出；子进程不能继承已取出的私钥。"""
            return subprocess.run(["git", "-c", "core.sparseCheckout=false", *args], input=data, stdout=subprocess.PIPE,
                                  check=True, env=env).stdout.decode().strip()

        branch = "refs/heads/game-assets"
        parent = git("ls-remote", "origin", branch).split()
        if parent:
            git("fetch", "--no-tags", "--depth=1", "origin", branch)
            git("read-tree", parent[0])
        else:
            git("read-tree", "--empty")
        # 从完整旧树继续，永不执行按“本次清单”删除旧对象的操作。V1 固定地址和指针保留原字节。
        known = {}
        for line in git("ls-files", "--stage").splitlines():
            meta, name = line.split("\t", 1)
            known[name] = meta.split()[1]

        def put(path, data):
            """复核已存在的对象；除 V2 指针与契约外，任何同名内容都不允许被覆盖。"""
            oid = git("hash-object", "-w", "--stdin", data=data)
            if path in known:
                if known[path] == oid:
                    return
                if not any(path.startswith(f"{platform}/{UPDATES}/") for platform in TARGETS):
                    raise ValueError("拒绝覆盖已发布的旧文件或不可变对象 " + path)
            git("update-index", "--add", "--cacheinfo", "100644", oid, path)

        def previous(path):
            """只从签发前的固定父提交取上一次内容，不跟随任何移动分支。"""
            return git("show", f"{parent[0]}:{path}").encode("utf-8")

        if "lite-gate.txt" not in known:
            put("lite-gate.txt", LITE_GATE.encode("ascii"))
        plans = {}
        needs_index = False
        for platform, target in TARGETS.items():
            release.bundle_inventory(base, target, platform)
            folder = base / platform
            plan = catalog(folder)
            v2.validate(plan, ROOTS)
            payload = encode(plan)
            version = v2.digest(payload)
            permission = v2.grant(plan, version)
            permit = v2.digest(permission)
            host = revpatch.host_id(platform, build.compiler_host, build.contract)
            prefix = f"{platform}/{UPDATES}"
            catalog_key = f"{prefix}/catalog.json"
            old = json.loads(previous(catalog_key)) if catalog_key in known else {}
            # 按宿主隔离历史承诺。另一宿主发布过后再回到本宿主，也不得删掉其已公开地址。
            history = f"{prefix}/hosts/{host}.json"
            protected = dict(schema=2, platform=platform, host=host, resourceVersion=version, constants=constants)
            if old.get("host") == host and history not in known:
                raise ValueError("同宿主缺少历史地址承诺，禁止把更新误当成首次签发")
            if history in known:
                supported = v2.verify_envelope(previous(history), public_key())
                if (supported["schema"] != 2 or supported["host"] != host or supported["platform"] != platform
                        or not v2.DIGEST.fullmatch(supported["resourceVersion"])):
                    raise ValueError("V2 上次签发的宿主承诺与本平台不符")
                if any(constants.get(k) != value for k, value in supported["constants"].items()):
                    raise ValueError("原有路径常量不能删除、改名或改值，需要新基础客户端")
                old_version = supported["resourceVersion"]
                archived = previous(f"{platform}/manifests/{old_version}.json")
                if v2.digest(archived) != old_version:
                    raise ValueError("历史 V2 安装目录完整性错误")
                v2.check_upgrade(json.loads(archived), plan, ROOTS)
            contract = sign(protected, asset_key)
            if len(contract) > v2.MAX_SIGNED:
                raise ValueError("V2 路径常量承诺超出签发上限")
            put(history, contract)
            # 同一平台的每个文件都必须在内容提交里真实存在，旧版已有文件也比较实际字节。
            for item in plan["files"]:
                data = (folder / item["name"]).read_bytes()
                if len(data) != item["size"] or v2.digest(data) != item["sha256"]:
                    raise ValueError("签发前 AB 已改变 " + item["name"])
                put(f"{platform}/bundles/{item['sha256']}.ab", data)
            for digest, data in ((version, payload), (permit, permission)):
                put(f"{platform}/manifests/{digest}.json", data)
                put(f"{platform}/manifests/{digest}.sig", detached(data, asset_key))
            for digest, blob in build.objects.items():
                put(f"{platform}/patches/{digest}.rvp", blob)
            current = dict(host=host, keyId=key_id, contract=build.contract, codeVersion=build.code_version,
                           files=build.files, resourceVersion=version, compatibility=plan["compatibility"])
            put(catalog_key, encode(current))
            needs_index |= f"{prefix}/resources.json" not in known
            for channel in revpatch.CHANNELS:
                key = f"{prefix}/{channel}/latest.json"
                needs_index |= key not in known
                if key in known and old.get("keyId") == key_id:
                    stamp = revpatch.published_generation(json.loads(previous(key)), platform, channel)
                    published = max(published, stamp + 1)
            plans[platform] = (plan, version, permit, old, current)

        tree = git("write-tree")
        if parent and not needs_index and tree == git("rev-parse", parent[0] + "^{tree}"):
            print("两端 V2 目录和内容未改变，保留原发布批次", parent[0])
            return
        content = git("commit-tree", tree, *(["-p", parent[0]] if parent else []),
                      data=f"Publish V2 objects {source}\n".encode())
        for platform, (plan, version, permit, old, current) in plans.items():
            # 资源版本与下载许可分别寻址。预算服务的授权字段绝不进入玩家分组信息。
            delivery = dict(plan, version=version, generation=published, root=bundle_root(content, platform, permit))
            resource_index = sign(delivery, asset_key)
            if len(resource_index) > v2.MAX_SIGNED:
                raise ValueError("V2 资源信封超过 2 MiB")
            prefix = f"{platform}/{UPDATES}"
            put(f"{prefix}/resources.json", resource_index)
            notes, changed, upgrade = update_notes(old, current)
            for channel in revpatch.CHANNELS:
                snapshot = build.manifest(platform, channel, published, version, resource_index.decode("utf-8"),
                                          f"{RAW}/{content}/{platform}/patches/", notes)
                # 按最终的双层 Base64 实际字节数拦截超限，不只比较压缩前的对象大小。
                put(f"{prefix}/{channel}/latest.json", revpatch.signed_index(snapshot, patch_key))
            summary = (f"{platform} V2 · {'需新版客户端' if upgrade else '兼容宿主可增量更新'} · "
                       f"本批变化方法 {len(changed)} 个 / {sum(x['size'] for x in changed)} 字节，"
                       f"逻辑 {build.code_version}，资源 {version}，下载许可 {permit}，内容提交 {content}")
            print(summary)
            if os.environ.get("GITHUB_STEP_SUMMARY"):
                with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as report:
                    print(f"- {summary}", file=report)
        signed = git("commit-tree", git("write-tree"), "-p", content, data=b"Sign PC and Android V2 catalogs\n")
        if git("ls-remote", "--exit-code", "origin", "refs/heads/main").split()[0] != source:
            raise RuntimeError("main 已前进，拒绝发布过时版本")
        git("push", "origin", signed + ":" + branch)
        print("V2 已签发", signed)


def published_commit():
    """只在开始时发现一次发布提交，后续读回不再追随移动的 game-assets 分支。"""
    ref = subprocess.check_output(["git", "ls-remote", "--exit-code", "origin", "refs/heads/game-assets"], text=True)
    commit = ref.split()[0] if ref.split() else ""
    if not re.fullmatch("[0-9a-f]{40}", commit):
        raise ValueError("V2 资源分支提交身份无效")
    return commit


def read_published(commit, platform, key, limit=v2.MAX_SIGNED):
    """只读取固定仓库的目录、签名和小型补丁，绝不从此工具直连下载需预算许可的 AB。"""
    if (not re.fullmatch("[0-9a-f]{40}", commit) or platform not in TARGETS
            or not re.fullmatch(r"updates/v2/(?:resources\.json|(?:preview|release)/latest\.json)"
                                r"|manifests/[0-9a-f]{64}\.(?:json|sig)|patches/[0-9a-f]{64}\.rvp", key)):
        raise ValueError("V2 回读只能访问本仓库固定提交的已知清单或代码对象")
    url = f"{RAW}/{commit}/{platform}/{key}"
    for attempt in range(4):
        try:
            with urllib.request.urlopen(url, timeout=25) as response:
                if response.geturl() != url:
                    raise ValueError("V2 固定地址意外重定向")
                data = response.read(limit + 1)
                if not 0 < len(data) <= limit:
                    raise ValueError(f"V2 回读文件为空或超限 {key}")
                return data
        except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
            if attempt == 3 or (isinstance(error, urllib.error.HTTPError) and
                                error.code not in (404, 408, 429, 500, 502, 503, 504)):
                raise
            # 新提交在 Raw 节点短时不可达时仅重试相同地址，避免跨批次拼接。
            time.sleep(2 ** attempt)


def published_delivery(commit, plan, channels, build, verify_objects=False):
    """校验远端资源与代码互认、许可独立签名、平台和原生入口身份。任何不一致均停止出包。"""
    import revpatch

    v2.validate(plan, ROOTS)
    platform = plan["platform"]
    payload = encode(plan)
    version = v2.digest(payload)
    grant = v2.grant(plan, version)
    permit = v2.digest(grant)
    resources = read_published(commit, platform, f"{UPDATES}/resources.json")
    delivery = v2.verify_envelope(resources, public_key())
    expected = builtin(plan, delivery)
    match = re.fullmatch(re.escape(LITE_GATE + permit) + r"/([0-9a-f]{40})/" + platform + r"/bundles/", delivery["root"])
    if not match or type(delivery["generation"]) is not int or not 0 < delivery["generation"] < 2 ** 63 - 1:
        raise ValueError(f"{platform} V2 下载根未绑定本次预算许可或批次不合法")
    origin = match[1]
    for digest, data in ((version, payload), (permit, grant)):
        remote = read_published(origin, platform, f"manifests/{digest}.json", len(data))
        signature = read_published(origin, platform, f"manifests/{digest}.sig", 1024)
        v2.verify_signature(remote, signature, public_key())
        if remote != data:
            raise ValueError(f"{platform} V2 安装目录或下载许可与实际内容不一致")
    for channel in channels:
        if channel not in revpatch.CHANNELS:
            raise ValueError("V2 未知发布渠道")
        index = read_published(commit, platform, f"{UPDATES}/{channel}/latest.json")
        snapshot = v2.verify_envelope(index, revpatch.modulus())
        if (snapshot["schema"] != 1 or snapshot["platform"] != platform or snapshot["channel"] != channel
                or snapshot["generation"] != delivery["generation"] or snapshot["resourceVersion"] != version
                or snapshot["resources"].encode("utf-8") != resources
                or snapshot["root"] != f"{RAW}/{origin}/{platform}/patches/"
                or not re.fullmatch("[0-9a-f]{40}", snapshot["source"])):
            raise ValueError(f"{platform} {channel} 联合清单与资源清单不匹配")
        if build and (snapshot["contract"] != build.contract or snapshot["codeVersion"] != build.code_version
                      or snapshot["files"] != build.files
                      or snapshot["host"] != revpatch.host_id(platform, build.compiler_host, build.contract)):
            raise ValueError(f"{platform} {channel} 签发版本与实际程序不匹配，请等待同版 V2 发布完成")
    if verify_objects and build:
        for digest, data in build.objects.items():
            if read_published(origin, platform, f"patches/{digest}.rvp", len(data)) != data:
                raise ValueError(f"{platform} 远端逻辑对象与构建不符 {digest}")
    print(f"{platform} 已核对 V2 目录、下载许可与 {','.join(channels)} 双签清单，签发 {commit}，内容 {origin}")
    return expected


def verify_published(folder):
    """在无签名密钥的后续步骤固定本次结果，复验双端两渠道和小型逻辑对象可达。"""
    import revpatch

    build = revpatch.read_build(folder)
    commit = published_commit()
    for platform in TARGETS:
        plan = catalog(release.PROJECT / "Assets/StreamingAssets" / platform)
        published_delivery(commit, plan, revpatch.CHANNELS, build, verify_objects=True)


def stage(streaming, stash, platform, preview=False, patch_folder=None):
    """Lite 先比对固定提交下的对应渠道，再只剥离可选 AB，BuildManifest.delivery 保留全量 V2 目录。"""
    import revpatch

    selected = streaming / platform
    plan = catalog(selected)
    build = revpatch.read_build(patch_folder) if patch_folder is not None else None
    delivery = published_delivery(published_commit(), plan, ("preview" if preview else "release",), build)
    work = stash / "lite"
    saved = work / platform
    work.mkdir()
    candidate = work / "delivery"
    shutil.copytree(selected, candidate)
    manifest = candidate / "BuildManifest.json"
    doc = json.loads(manifest.read_text(encoding="utf-8-sig"))
    names = {item["name"] for item in plan["files"] if item["groups"]}
    for name in names:
        for suffix in ("", ".meta", ".manifest", ".manifest.meta"):
            (candidate / (name + suffix)).unlink(missing_ok=True)
    doc["bundles"] = [row for row in doc["bundles"] if row["name"] not in names]
    doc["delivery"] = delivery
    data = encode(doc)
    if len(data) > v2.MAX_SIGNED:
        raise ValueError("V2 Lite 内置 BuildManifest 超过 2 MiB")
    manifest.write_bytes(data)
    selected.rename(saved)
    candidate.rename(selected)
    return release.bundle_inventory(streaming, TARGETS[platform], platform)


def restore(streaming, stash):
    """Android 先归还离线压缩副本，再归还拆分前的原始目录。"""
    work = stash / "lite"
    if not work.exists():
        return
    if release.is_link(work) or work.resolve().parent != stash.resolve():
        raise ValueError("分包暂存路径异常")
    for platform in TARGETS:
        saved = work / platform
        if saved.is_dir():
            target = streaming / platform
            if target.exists():
                target.rename(work / "returned")
            saved.rename(target)
    shutil.rmtree(work)


def audit(mode, selected=None):
    """按包型核对内置范围，报告的是原始 AB 字节数，最终体积以签名成品为准。"""
    lines = ["| 平台 | 包型 | 内置 AB 字节 | 按需 AB 字节 |", "|---|---|---:|---:|"]
    for platform, target in TARGETS.items():
        if selected and platform != selected:
            continue
        base = release.PROJECT / "Assets/StreamingAssets"
        release.bundle_inventory(base, target, platform)
        plan = catalog(base / platform)
        files = plan["files"]
        available = {group for item in files for group in item["groups"]}
        for kind in (("Full", "Lite") if mode == "Both" else (mode,)):
            # 不能只检查组名存在，否则独立面板被核心引用拖回首包时，仍会显示一个很小的下载项。
            if kind == "Lite":
                for group, names in OWNERSHIP["required"].items():
                    required = set(names)
                    grouped = {item["name"] for item in files if group in item["groups"]}
                    if required - grouped:
                        raise ValueError(f"{platform} {group} 缺少独立资源或被首包反向引用：{sorted(required - grouped)}")
                for chapter in range(1, 7):
                    key = f"Chapter{chapter:02d}"
                    prefixes = ROOTS.get(key, tuple(prefix.replace("02", "01") for prefix in ROOTS["Chapter02"]))
                    for prefix in prefixes:
                        if not any(row["name"].startswith(prefix) and
                                   (not row["groups"] if chapter == 1 else key in row["groups"]) for row in files):
                            raise ValueError(f"{platform} 章节归属异常：{prefix}")
            if kind == "Lite" and available != set(ROOTS):
                raise ValueError("可选玩法未形成独立资源组")
            total = sum(item["size"] for item in files)
            remote = sum(item["size"] for item in files if kind == "Lite" and item["groups"])
            lines.append(f"| {platform} | {kind} | {total - remote} | {remote} |")
    print("\n".join(lines))
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
            print("\n".join(lines), file=summary)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--audit", choices=("Full", "Lite", "Both"))
    parser.add_argument("--platform", choices=tuple(TARGETS), help="只核对本次实际重建的平台，云端默认合验 PC 和 Android")
    parser.add_argument("--revpatch", type=Path, help="经同一提交的检查通过且已编译的补丁目录")
    parser.add_argument("--verify-published", action="store_true", help="只读回 V2 双端两渠道，不写入资源分支")
    args = parser.parse_args()
    if args.platform and not args.audit:
        parser.error("--platform 只可用于审计")
    if args.verify_published and not args.revpatch:
        parser.error("回读 V2 需要同版 --revpatch")
    if args.revpatch and args.audit:
        parser.error("只读资源审计不签发补丁")
    if args.verify_published:
        verify_published(args.revpatch)
    elif args.audit:
        audit(args.audit, args.platform)
    else:
        publish(args.revpatch)
