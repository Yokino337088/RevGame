"""只读取 Git 快照中的资源声明、序列化引用和分平台依赖图，不执行候选提交的代码。"""
from collections import defaultdict, deque
import json
from pathlib import PurePosixPath
import re
import subprocess


RULES = "tools/UnityCI/resource_ownership.json"
SERIALIZED = (".prefab", ".asset", ".unity", ".spriteatlasv2", ".mat", ".anim",
              ".controller", ".overridecontroller", ".playable", ".rendertexture", ".mixer")
GUID = re.compile(rb"\bguid:\s*([a-fA-F0-9]{32})\b")
NAME = re.compile(rb"(?m)^ *assetBundleName:[ \t]*([\w.-]+)")
APP = "Revolution/Editor/RevResourceSystem/ResMap.txt"


def documents(snapshot, paths):
    """批量读取索引或提交，稀疏检出时也以仓库对象为准。工作区则读取实际修改。"""
    if not snapshot.staged and not snapshot.tree:
        for path in paths:
            yield path, snapshot.read(path)
        return
    refs = [f"{snapshot.tree or ''}:{path}" for path in paths]
    if any("\n" in ref for ref in refs):
        raise ValueError("资源文件名含换行")
    raw = subprocess.run(["git", "-C", str(snapshot.root), "cat-file", "--batch"],
                         input=("\n".join(refs) + "\n").encode(), stdout=subprocess.PIPE,
                         check=True, timeout=180).stdout
    pos = 0
    for path in paths:
        end = raw.index(b"\n", pos)
        info = raw[pos:end].split()
        if len(info) != 3 or info[1] != b"blob":
            raise ValueError(f"缺少资源对象 {path}")
        size = int(info[2])
        yield path, raw[end + 1:end + 1 + size]
        pos = end + 2 + size


def group_map(rules):
    """分组按 AB 名称前缀认领，跨玩法共享时允许一个包同时命中多组。"""
    prefixes = {key: tuple(values) for key, values in rules["roots"].items()}
    if not prefixes or any(not values or not all(values) for values in prefixes.values()):
        raise ValueError("分包组或前缀为空")
    return lambda name: {key for key, values in prefixes.items() if name.startswith(values)}


def platform_errors(rules, document, text):
    """从每个内置起点做广度优先搜索，按最短路径解释可选包回流。"""
    groups = group_map(rules)
    expected = {row["name"] for row in document["bundles"]}
    core = set(rules["core"])
    graph = {}
    node = None
    for line in text.splitlines():
        field, _, value = line.strip().partition(": ")
        if field == "Name":
            if value in graph:
                raise ValueError("平台主清单包名重复 " + value)
            node = value
            graph[node] = []
        elif field.startswith("Dependency_"):
            if node is None or value not in expected:
                raise ValueError(f"无效依赖 {node} → {value}")
            graph[node].append(value)
    if graph.keys() != expected:
        raise ValueError("平台主清单与 BuildManifest 包集合不一致")
    queue = deque()
    for name in sorted(expected):
        if name in core and groups(name):
            yield "REV141", f"{name} 同时登记为核心和可选包"
        if not groups(name):
            queue.append([name])
            if name not in core:
                yield "REV141", f"未声明归属的 AB {name} 将默认内置，请登记核心理由或可选组"
    seen = set()
    while queue:
        chain = queue.popleft()
        current = chain[-1]
        if current in seen:
            continue
        seen.add(current)
        if groups(current):
            yield "REV142", "首包依赖可选资源：" + " → ".join(chain)
        for dep in graph[current]:
            queue.append(chain + [dep])


def scene_guids(path, data):
    """发行构建只删除 Duel 制作根。相机及其他根仍要检查，不能豁免整个场景。"""
    if path != "Scenes/PvpDuelScene.unity":
        return set(GUID.findall(data))
    parts = re.split(rb"(?m)^--- !u!\d+ &(-?\d+).*$", data)
    objects = dict(zip(parts[1::2], parts[2::2]))
    stripped = set()
    for body in objects.values():
        if re.search(rb"(?m)^  m_Father: \{fileID: 0\}", body):
            owner = re.search(rb"m_GameObject: \{fileID: (\d+)\}", body)
            if owner and re.search(rb"(?m)^  m_Name: Duel\r?$", objects.get(owner[1], b"")):
                stripped.add(owner[1])
    if len(stripped) != 1:
        raise ValueError("决斗制作场景必须恰有一个 Duel 根")
    # GameObject 拥有组件，Transform 的直接子项仍属于制作副本。
    queue = list(stripped)
    while queue:
        body = objects[queue.pop()]
        links = re.findall(rb"component: \{fileID: (\d+)\}", body)
        if b"m_Father:" in body:
            links += re.findall(rb"m_GameObject: \{fileID: (\d+)\}", body)
            links += re.findall(rb"- \{fileID: (\d+)\}", body.partition(b"m_Children:")[2].partition(b"m_Father:")[0])
        for item in links:
            if item in objects and item not in stripped:
                stripped.add(item)
                queue.append(item)
    return set(GUID.findall(parts[0] + b"\n".join(v for k, v in objects.items() if k not in stripped)))


def inspect_ownership(snapshot, project, changes, force=False, baseline=False):
    """从资源目录、清单和启用场景反查内置依赖，覆盖隐式素材和场景直接打入的文件。"""
    root = project + "/Assets/"
    settings = project + "/ProjectSettings/EditorBuildSettings.asset"
    relevant = (root + "GameRes/", root + "GameShader/", root + "Scenes/", root + "StreamingAssets/",
                root + APP, "tools/UnityCI/resource_groups.py", RULES, settings, "tools/RevPolicy/ownership.py")
    touched = {p for pair in changes for p in pair if p}
    if not force and not any(p.startswith(relevant) or "/Resources/" in p or
                             p.lower().endswith((".unity", ".prefab", ".spriteatlasv2")) for p in touched):
        return
    if RULES not in snapshot.files:
        yield RULES, "REV140", "缺少资源归属规则"
        return
    rules = json.loads(snapshot.read(RULES, old=baseline).decode("utf-8-sig"))
    groups = group_map(rules)
    core = set(rules["core"])
    exceptions = set(rules["coreExceptions"])
    # 所有受支持平台均读主清单。WebGL 只审计归属，仍按 Pages 全资源交付。
    counts = []
    for platform in ("PC", "Android", "WebGL"):
        folder = root + "StreamingAssets/" + platform + "/"
        manifest = folder + "BuildManifest.json"
        if manifest not in snapshot.files:
            if any(p.startswith(folder) for p in snapshot.files):
                yield manifest, "REV140", "平台目录缺少 BuildManifest.json"
            continue
        doc = json.loads(snapshot.read(manifest).decode("utf-8-sig"))
        counts.append(f"{platform}={len(doc['bundles'])}")
        path = folder + platform + ".manifest"
        if path not in snapshot.files:
            yield manifest, "REV140", "缺少平台依赖主清单"
            continue
        try:
            for code, message in platform_errors(rules, doc, snapshot.read(path).decode("utf-8-sig")):
                yield path, code, platform + " " + message
        except ValueError as error:
            yield path, "REV140", str(error)

    enabled = set(re.findall(r"enabled: 1\s+path: Assets/([^\r\n]+)", snapshot.read(settings).decode("utf-8-sig")))
    paths = sorted(p for p in snapshot.files if p.startswith(root) and
                   not p.startswith(root + "StreamingAssets/") and p.lower().endswith((".meta", *SERIALIZED)))
    by_guid, assigned, refs = {}, {}, {}
    for path, data in documents(snapshot, paths):
        key = path[len(root):]
        if key.endswith(".meta"):
            asset = key[:-5]
            match = re.search(rb"(?m)^guid: ([0-9a-fA-F]{32})", data)
            if match:
                by_guid[match[1]] = asset
            match = NAME.search(data)
            if match:
                assigned[asset] = match[1].decode()
        elif not key.endswith(".unity") or key in enabled:
            refs[key] = scene_guids(key, data)

    if force:
        print(f"资源归属审计：{' '.join(counts)}，启用场景 {len(enabled)}，序列化文件 {len(refs)}，GUID {len(by_guid)}")

    def owner(asset):
        """单文件覆盖文件夹标记，向上查到第一个声明。"""
        while asset:
            if asset in assigned:
                return assigned[asset]
            asset = asset.rpartition("/")[0]
        return ""

    def required(asset):
        """源目录表达专属用途，具体文件的例外优先于目录规则。"""
        key = asset.removeprefix("GameRes/")
        if key in exceptions:
            return set()
        found = [(len(prefix), group) for group, prefixes in rules["paths"].items()
                 for prefix in prefixes if key.startswith(prefix)]
        if found:
            return {max(found)[1]}
        match = re.match(r"(?:Art/Boss/Chapter|ChapterBackground/Chapter|Config/Boss/BossChapter|Material/(?:Board|Background|BossDeath)/Chapter|Audio/(?:Sfx/Boss|Bgm)/Chapter|GameShader/(?:Background|Board|BossDeath)/Chapter)(0[2-6])", key)
        return {"Chapter" + match[1]} if match else set()

    # 物理包未显式标记时仍需追踪专属素材，不能依靠删除 .meta 包名绕开检查。
    if not enabled:
        yield settings, "REV140", "未识别启用场景，不能跳过场景依赖审计"
    for scene in enabled:
        if scene not in refs:
            yield settings, "REV140", f"启用的场景未找到序列化文件：{scene}"
    for asset in sorted(assigned):
        bundle = assigned[asset]
        if bundle in core and groups(bundle):
            yield root + asset + ".meta", "REV141", f"{bundle} 同时登记为首包与按需组"
    # 以所有内置资产、Resources 和启用场景为起点，沿序列化 GUID 追踪嵌套引用。
    graph = {key: sorted({by_guid[guid] for guid in values if guid in by_guid}) for key, values in refs.items()}
    used = set()
    consumers = defaultdict(set)
    atlases = defaultdict(set)
    for key, children in graph.items():
        for child in children:
            used.add(child)
            if key.endswith(".spriteatlasv2"):
                atlases[child].add(key)
            elif owner(key) or key in enabled:
                consumers[child].add(key)
    # 逻辑路径在资源映射中必须仍指向实际导入标记。按文件夹继承时也要逐个核对。
    mapping = {}
    for line in snapshot.read(root + APP).decode("utf-8-sig").splitlines():
        if not line or line.startswith("#"):
            continue
        logical, bundle, _ = line.split("|", 2)
        if logical in mapping and mapping[logical] != bundle:
            yield root + APP, "REV147", f"同一逻辑路径出现在多个包：{logical}"
        mapping[logical] = bundle
    declared = set()
    for asset in sorted(set(by_guid.values()) | set(assigned)):
        if not asset.startswith(("GameRes/", "GameShader/")) or root + asset not in snapshot.files:
            continue
        bundle = owner(asset)
        if not bundle:
            continue
        logical = asset.removeprefix("GameRes/").rsplit(".", 1)[0]
        declared.add(logical)
        if mapping.get(logical) != bundle:
            yield root + asset + ".meta", "REV147", f"{logical} 实际为 {bundle}，映射为 {mapping.get(logical)}"
    for orphan in sorted(mapping.keys() - declared):
        yield root + APP, "REV147", f"资源映射未找到同名、同包源文件：{orphan}"

    # 要求所有声明的专属包实际有可加载的资源，平台清单由合验阶段再逐端验证。
    exported = set(mapping.values())
    for group, names in rules["required"].items():
        for name in names:
            if name not in exported or group not in groups(name):
                yield RULES, "REV149", f"{group} 必备包 {name} 没有正确登记或未进入映射"
    for asset in sorted(set(assigned) | used | {p for p in by_guid.values() if owner(p)}):
        bundle = owner(asset)
        if not bundle:
            continue
        if bundle not in core and not groups(bundle):
            yield root + asset + ".meta", "REV141", f"未登记的 AB {bundle}，请在 {RULES} 声明归属"
        if not asset.startswith(("GameRes/", "GameShader/")):
            continue
        expected = required(asset)
        if expected and not expected <= groups(bundle):
            yield root + asset + ".meta", "REV143", f"{asset} 应属于 {sorted(expected)}，当前为 {bundle}"
        if asset.removeprefix("GameRes/") in exceptions and bundle not in core:
            yield root + asset + ".meta", "REV143", "大厅或备战共享切片必须在核心包"
    # 场景导出副本中的未标记原画跟随所属预制体，不应被第二个包隐式复制。
    for child, parents in consumers.items():
        for prefix, allowed in rules["implicitOwners"].items():
            if child.startswith("GameRes/" + prefix):
                for source in parents:
                    if owner(source) != allowed:
                        yield root + source, "REV148", f"{child} 应随 {allowed} 隐式交付，被 {source} 引用"
    # 还要检查非图集的材质、音频、配置和预制体。动态字符串读取必须有明确理由。
    for asset, sources in sorted(consumers.items()):
        if asset in atlases or owner(asset) not in core or not all(groups(owner(s)) for s in sources):
            continue
        if not rules.get("dynamicCore", {}).get(asset.removeprefix("GameRes/")):
            yield root + asset, "REV145", f"核心资源仅被可选内容引用：{sorted(sources)}，如有动态读取请登记调用者"
    for sprite, packs in sorted(atlases.items()):
        active = [a for a in packs if owner(a)]
        if len(active) > 1 or any(owner(sprite) != owner(a) for a in active):
            yield root + sprite + ".meta", "REV144", f"切片与图集归属不唯一或标记不一致：{active}"
        sources = consumers[sprite]
        if (active and owner(active[0]) in core and sources and all(groups(owner(s)) for s in sources)
                and not rules.get("dynamicCore", {}).get(sprite.removeprefix("GameRes/"))):
            yield root + active[0], "REV145", f"公共图集包含仅由可选内容使用的 {sprite}，引用者 {sorted(sources)}"

    queue = deque([key] for key in sorted(set(graph) | set(by_guid.values()))
                  if key in enabled or "/Resources/" in "/" + key or owner(key) in core)
    seen = set()
    while queue:
        chain = queue.popleft()
        key = chain[-1]
        if key in seen:
            continue
        seen.add(key)
        forbidden = groups(owner(key)) or required(key)
        if forbidden:
            yield root + chain[0], "REV146", "内置引用跨入可选内容：" + " → ".join(chain) + " " + str(sorted(forbidden))
            continue
        for child in graph.get(key, ()):
            if child not in seen:
                queue.append(chain + [child])
