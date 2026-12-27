"""在已校验的原包上计算 Lite 闭包。发布使用独立 Git 索引，绝不切换开发工作区。"""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time
import urllib.request

import release


# 发行与 RevPolicy 使用同一份分组声明，新增未归组的包不能静默进入 Lite。
OWNERSHIP = json.loads(Path(__file__).with_name("resource_ownership.json").read_text(encoding="utf-8"))
ROOTS = {group: tuple(prefixes) for group, prefixes in OWNERSHIP["roots"].items()}
RAW = "https://raw.githubusercontent.com/Yokino337088/RevGame"
# 玩家下载前经预算服务取得一次性跳转，原件仍在不可变的 game-assets 提交中。
LITE_GATE = "https://revgame-quota-yokino.pages.dev/lite/"
TARGETS = {"PC": "StandaloneWindows64", "Android": "Android"}


def bundle_root(commit, platform, version):
    """只生成能用固定提交复核实际大小的分包地址，禁止客户端传入任意源站。"""
    if (platform not in TARGETS or not re.fullmatch("[0-9a-f]{40}", commit)
            or not re.fullmatch("[0-9a-f]{64}", version)):
        raise ValueError("分包下载入口的版本或平台无效")
    return f"{LITE_GATE}{version}/{commit}/{platform}/bundles/"


def encode(value):
    """固定字段顺序和换行，跨平台计算同一内容地址。"""
    return json.dumps(value, ensure_ascii=True, sort_keys=True, separators=(",", ":")).encode()


def catalog(folder):
    """主清单提供平台无关的依赖名。决斗需在匹配前装好，归入围棋组。"""
    platform = folder.name
    doc, _ = release.bundle_manifest_inventory(folder.parent, TARGETS[platform], platform)
    rows = {row["name"]: row for row in doc["bundles"]}
    deps = {}
    for line in (folder / (platform + ".manifest")).read_text(encoding="utf-8-sig").splitlines():
        field, _, value = line.strip().partition(": ")
        if field == "Name":
            current = value
            deps[current] = set()
        elif field.startswith("Dependency_"):
            deps[current].add(value)
    if set(deps) != set(rows) or any(not re.fullmatch("[a-z0-9_-]+", name) for name in rows):
        raise ValueError("主清单与原包名不一致")

    def closure(roots):
        """传递依赖只计算一次，缺包时立即阻止发行。"""
        todo = list(roots)
        result = set()
        while todo:
            key = todo.pop()
            if key not in result:
                result.add(key)
                todo.extend(deps[key] - result)
        return result

    groups = {key: {name for name in rows if name.startswith(prefix)} for key, prefix in ROOTS.items()}
    core = closure(set(rows).difference(*groups.values()))
    # 共享内容也须明确登记。发现公共包把可选依赖拖回时应先查实际引用链。
    unexpected = core - set(OWNERSHIP["core"])
    if unexpected:
        raise ValueError(f"{platform} 未登记首包或可选包回流：{sorted(unexpected)}")
    if not {"ui_loading", "font_cjk"}.issubset(core):
        raise ValueError("启动依赖缺失")
    optional = {key: closure(roots) - core for key, roots in groups.items()}
    files = []
    for name in sorted(rows):
        row = rows[name]
        files.append(dict(name=name, size=row["size"], sha256=row["sha256"],
                          groups=[key for key, members in optional.items() if name in members]))
    for key in groups:
        print(platform, key, sum(item["size"] for item in files if key in item["groups"]))
    # 同一组必须保持依赖、资源映射和核心包相同，避免旧主清单解释新版依赖。
    contract = [platform, doc["revGameGeneratedSha256"], {k: sorted(v) for k, v in deps.items()},
                [row for row in files if not row["groups"]], [(row["name"], row["groups"]) for row in files]]
    return {"schema": 1, "platform": platform, "files": files,
            "compatibility": hashlib.sha256(encode(contract)).hexdigest()}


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


def publish(revpatch_folder=None):
    """代码和资源共用一个写入者。先生成不可变内容提交，再一次性更新两端新旧索引。"""
    import revpatch
    key_material = os.environ.pop("REVGAME_ASSET_SIGNATURE_KEY")
    patch_key = os.environ.pop("REVGAME_PATCH_SIGNATURE_KEY", "")
    if revpatch_folder is not None and not patch_key.strip():
        # 不得用资源私钥代签代码。旧客户端仍可下载资源，已签发的联合版本保持原状。
        print("::warning::缺少 REVGAME_PATCH_SIGNATURE_KEY，仅发布旧版资源清单，保留原联合更新版本。")
    build = revpatch.read_build(revpatch_folder) if revpatch_folder is not None and patch_key.strip() else None
    base = release.PROJECT / "Assets/StreamingAssets"
    with tempfile.TemporaryDirectory() as tmp:
        env = dict(os.environ, GIT_INDEX_FILE=str(Path(tmp) / "index"))

        def git(*args, data=None):
            """通过标准输入传递清单和提交说明，使用检出自带的 Git 凭据。"""
            return subprocess.run(["git", "-c", "core.sparseCheckout=false", *args], input=data, stdout=subprocess.PIPE,
                                  check=True, env=env).stdout.decode().strip()

        ref = "refs/heads/game-assets"
        parent = git("ls-remote", "origin", ref).split()
        if parent:
            git("fetch", "--no-tags", "--depth=1", "origin", ref)
            git("read-tree", parent[0])
        else:
            git("read-tree", "--empty")
        known = set(git("ls-files").splitlines())
        # 避免将不是本轮资源的旧文件带入最新树，旧提交仍为已发行客户端保留。
        current = set()
        if not build:
            current.update(name for name in known if re.match(r"^(PC|Android)/(patches|updates)/", name))

        def put(path, data):
            """新包按字节写入，不经过检出换行转换或 LFS。"""
            oid = git("hash-object", "-w", "--stdin", data=data)
            git("update-index", "--add", "--cacheinfo", "100644", oid, path)

        # 即使本次没有更换 AB，下载入口首次上线或迁移也要重新签发两端目录。
        current.add("lite-gate.txt")
        put("lite-gate.txt", LITE_GATE.encode("ascii"))
        plans = {}
        previous = {}
        needs_index = False
        for platform, target in TARGETS.items():
            release.bundle_inventory(base, target, platform)
            folder = base / platform
            plan = catalog(folder)
            for item in plan["files"]:
                key = platform + "/bundles/" + item["sha256"] + ".ab"
                current.add(key)
                if key not in known:
                    put(key, (folder / item["name"]).read_bytes())
            payload = encode(plan)
            version = hashlib.sha256(payload).hexdigest()
            current.update((f"{platform}/manifests/{version}.json", f"{platform}/latest.json"))
            put(f"{platform}/manifests/{version}.json", payload)
            plans[platform] = (version, plan)
            if build:
                # 即使没有一份 .rvp 变化，宿主或契约变更也必须产生新版客户端提示。
                catalog_key = f"{platform}/patches/catalog.json"
                # 还要记录本次被联合签发的资源版。若此前因缺代码密钥只发布过资源，恢复密钥后也能补签。
                patch_catalog = dict(host=revpatch.host_id(platform, build.compiler_host, build.contract),
                                     keyId=revpatch.sha(revpatch.modulus().encode("ascii")),
                                     contract=build.contract, codeVersion=build.code_version, files=build.files,
                                     resourceVersion=version, compatibility=plan["compatibility"])
                current.add(catalog_key)
                put(catalog_key, encode(patch_catalog))
                if catalog_key in known:
                    previous[platform] = json.loads(git("show", f"{parent[0]}:{catalog_key}"))
                for digest, blob in build.objects.items():
                    key = f"{platform}/patches/{digest}.rvp"
                    current.add(key)
                    # 方法文件很小，每次都取本次已验证的字节，避免只凭同名文件复用错误对象。
                    put(key, blob)
                for channel in revpatch.CHANNELS:
                    key = f"{platform}/updates/{channel}/latest.json"
                    current.add(key)
                    needs_index |= key not in known
        for stale in known - current:
            git("update-index", "--force-remove", "--", stale)
        tree = git("write-tree")
        if parent and not needs_index and tree == git("rev-parse", parent[0] + "^{tree}"):
            print("资源与本次可发布的逻辑没有变化", parent[0])
            return
        source = git("rev-parse", "HEAD")
        commit = git("commit-tree", tree, *(["-p", parent[0]] if parent else []),
                     data=("Publish bundles and patches " + source + "\n").encode())
        # 内容提交和签名索引提交一起推送，客户端读取的 URL 指向不可变的父提交。
        generation = int(git("show", "-s", "--format=%ct", commit))
        if build:
            # 老资源清单使用秒，联合清单使用毫秒。签名版本不依赖源码提交说明或主分支移动。
            published = max(time.time_ns() // 1_000_000, revpatch.commit_generation() + 1)
            for platform in plans:
                for channel in revpatch.CHANNELS:
                    key = f"{platform}/updates/{channel}/latest.json"
                    if (key in known and previous.get(platform, {}).get("keyId") ==
                            revpatch.sha(revpatch.modulus().encode("ascii"))):
                        # 换信任根后由新客户端独立计数。旧密钥下的批次不能支配新签名目录。
                        old = json.loads(git("show", f"{parent[0]}:{key}"))
                        published = max(published, revpatch.published_generation(old, platform, channel) + 1)
        for platform, (version, plan) in plans.items():
            delivery = dict(version=version, compatibility=plan["compatibility"], generation=generation,
                            files=[item for item in plan["files"] if item["groups"]],
                            root=bundle_root(commit, platform, version))
            resource_index = sign(delivery, key_material)
            put(f"{platform}/latest.json", resource_index)
            if build:
                old = previous.get(platform, {})
                before = {row["id"]: row["sha256"] for row in old.get("files", [])}
                changed = [item for item in build.files if before.get(item["id"]) != item["sha256"]]
                # 选择可读的变更方法名。拒绝将不受限制的提交说明直接当游戏富文本。
                host = revpatch.host_id(platform, build.compiler_host, build.contract)
                needs_player = bool(old) and (old["host"] != host or old["contract"] != build.contract
                                               or old.get("compatibility") != plan["compatibility"])
                notes = "客户端或基础资源变化，旧版需要安装新客户端。" if needs_player else ""
                if version != old.get("resourceVersion"):
                    notes += "游戏资源已更新。"
                notes += f"本次涉及 {len(changed)} 个逻辑方法。"
                if changed:
                    notes += " " + "、".join(item["id"] for item in changed[:12])
                if needs_player:
                    print(f"::notice::{platform} 包含原生代码或接口修改，旧客户端需要升级，禁止单独激活补丁。")
                for channel in revpatch.CHANNELS:
                    snapshot = build.manifest(platform, channel, published, version, resource_index.decode("utf-8"),
                                              f"{RAW}/{commit}/{platform}/patches/", notes)
                    put(f"{platform}/updates/{channel}/latest.json", revpatch.signed_index(snapshot, patch_key))
                summary = (f"{platform} · {'需新版客户端' if needs_player else '兼容主机按需更新'} · "
                           f"相对上一批新增或改变 {len(changed)} 个方法 / {sum(x['size'] for x in changed)} 字节，"
                           f"宿主 {host}，逻辑 {build.code_version}，资源 {version}")
                print(summary)
                if os.environ.get("GITHUB_STEP_SUMMARY"):
                    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as report:
                        print(f"- {summary}", file=report)
        commit = git("commit-tree", git("write-tree"), "-p", commit, data=b"Sign resource catalogs\n")
        if build and git("ls-remote", "--exit-code", "origin", "refs/heads/main").split()[0] != source:
            raise RuntimeError("main 已前进，禁止将过时的逻辑清单发布到 game-assets")
        git("push", "origin", commit + ":" + ref)
        print(commit)


def stage(streaming, stash, platform):
    """出包前核对远端同版清单，固定提交和每个可下载文件的 SHA。"""
    selected = streaming / platform
    plan = catalog(selected)
    payload = encode(plan)
    version = hashlib.sha256(payload).hexdigest()
    # 公开仓库的 Player 作业不持有写权限，也无需在构建机持久化令牌。
    commit = subprocess.check_output(["git", "ls-remote", "origin", "refs/heads/game-assets"], text=True).split()[0]
    if not re.fullmatch("[0-9a-f]{40}", commit):
        raise ValueError("资源分支版本无效")
    root = f"{RAW}/{commit}/{platform}"
    with urllib.request.urlopen(f"{root}/manifests/{version}.json", timeout=60) as response:
        if response.read() != payload:
            raise ValueError("远端资源清单与当前发行源码不一致")
    work = stash / "lite"
    saved = work / platform
    work.mkdir()
    candidate = work / "delivery"
    shutil.copytree(selected, candidate)
    manifest = candidate / "BuildManifest.json"
    doc = json.loads(manifest.read_text(encoding="utf-8-sig"))
    optional = [item for item in plan["files"] if item["groups"]]
    names = {item["name"] for item in optional}
    for name in names:
        for suffix in ("", ".meta", ".manifest", ".manifest.meta"):
            (candidate / (name + suffix)).unlink(missing_ok=True)
    doc["bundles"] = [row for row in doc["bundles"] if row["name"] not in names]
    with urllib.request.urlopen(root + "/latest.json", timeout=60) as response:
        envelope = json.load(response)
    signed = json.loads(base64.b64decode(envelope["payload"]))
    if signed["version"] != version or signed["files"] != optional or signed["compatibility"] != plan["compatibility"]:
        raise ValueError("远端签名目录与本次 Lite 分包不符")
    doc["delivery"] = dict(version=version, root=bundle_root(commit, platform, version), files=optional,
                           generation=signed["generation"],
                           compatibility=plan["compatibility"], modulus=public_key(),
                           latest=f"{RAW}/game-assets/{platform}/latest.json")
    manifest.write_bytes(encode(doc))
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
    args = parser.parse_args()
    if args.platform and not args.audit:
        parser.error("--platform 只可用于审计")
    if args.revpatch and args.audit:
        parser.error("只读资源审计不签发补丁")
    if args.audit:
        audit(args.audit, args.platform)
    else:
        publish(args.revpatch)
