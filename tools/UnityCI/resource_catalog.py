"""V2 原生资源目录。按稳定逻辑名授权，不把 AB 的内容变化或依赖重排误判为客户端升级。"""

import base64
import gzip
from graphlib import CycleError, TopologicalSorter
import hashlib
from io import BytesIO
import json
import re
import struct
import unicodedata


# 只有这三份由工具生成的内容可通过资源清单更新。RevSoundPath 的固定根和所有 .meta 仍受宿主保护。
READABLE_MAP = "Revolution/Editor/RevResourceSystem/ResMap.txt"
PACKED_MAP = "Revolution/Resources/ResourceSystem/ResMapPacked.bytes"
CONSTANTS = "Revolution/Generation/RevResPath.cs"
RESOURCE_DATA = (READABLE_MAP, PACKED_MAP, CONSTANTS)
# 交付端与 RevBundleGroups、预算入口共用边界，Base64 及双层签名后的总容量还会单独检查。
MAX_RVMP = 384 * 1024
MAX_TEXT = 8 * 1024 * 1024
MAX_SIGNED = 2 * 1024 * 1024
MAX_GRANT = 1024 * 1024
MAX_BUNDLE = 100 * 1024 * 1024
HEADER = struct.Struct("<4siii32s")
BUNDLE_NAME = re.compile("[a-z0-9_-]{1,128}")
GROUP_NAME = re.compile("[A-Za-z][A-Za-z0-9_-]{0,63}")
DIGEST = re.compile("[a-f0-9]{64}")
# 对齐 Revolution.Editor.ResPathNaming.ToConstName，只有生成器规定的纯字符串常量可脱离宿主指纹。
KEYWORDS = frozenset(("abstract as base bool break byte case catch char checked class const continue decimal "
                      "default delegate do double else enum event explicit extern false finally fixed float for "
                      "foreach goto if implicit in int interface internal is lock long namespace new null object "
                      "operator out override params private protected public readonly ref return sbyte sealed "
                      "short sizeof stackalloc static string struct switch this throw true try typeof uint ulong "
                      "unchecked unsafe ushort using virtual void volatile while").split())


def encode(value):
    """签名与内容寻址只使用这套稳定字段顺序，避免不同宿主重排字典。"""
    return json.dumps(value, ensure_ascii=True, sort_keys=True, separators=(",", ":")).encode()


def digest(data):
    """对传输中的确切字节计算文件名和版本。"""
    return hashlib.sha256(data).hexdigest()


def compatibility(platform, groups):
    """兼容窗口仅锚定可执行的协议、平台和已登记玩法名，内容迁移逐个逻辑名另查。"""
    if (platform not in ("PC", "Android") or not 1 <= len(groups) <= 64
            or any(not GROUP_NAME.fullmatch(name) or name == "Core" for name in groups)):
        raise ValueError("V2 资源平台或已登记组名无效")
    return digest(encode([2, platform, "RVMP1", sorted(groups)]))


def relative_name(name):
    """与 RevResMapCodec 对齐，拒绝目录穿越、空段、分隔符、控制字符和绝对地址。"""
    if (not name or name != name.strip() or any(segment in ("", ".", "..") for segment in name.split("/"))
            or any(c in "\\:%?#|\ufeff" or unicodedata.category(c) == "Cc" for c in name)):
        raise ValueError(f"V2 非法相对地址 {name!r}")


def path_constants(assets):
    """整份文件必须符合生成器的类型与字段结构。拒绝插入方法、条件编译、转义串和伪装的改名。"""
    source = assets / CONSTANTS
    if not source.is_file() or source.resolve() != source.absolute() or source.stat().st_size > MAX_TEXT:
        raise ValueError("RevResPath 必须是本次工程内的普通生成文件")
    text = source.read_text(encoding="utf-8-sig")
    if any(ch in text for ch in ("\x00", "\u0085", "\u2028", "\u2029")):
        raise ValueError("RevResPath 含控制符或非常规换行")
    lines = [line.strip() for line in text.split("\n") if line.strip() and not line.lstrip().startswith("//")]
    if lines[:4] != ["namespace Revolution", "{", "public static class RevResPath", "{"] or lines[-2:] != ["}", "}"]:
        raise ValueError("RevResPath 不是受支持的生成常量类")
    result = {}
    previous = b""
    for line in lines[4:-2]:
        match = re.fullmatch(r'public const string (\w+) = "([^"\\]+)/";', line)
        if not match:
            raise ValueError("RevResPath 只允许生成器的单行 public const string 字段")
        key, directory = match.groups()
        relative_name(directory)
        sort_key = directory.encode("utf-16-be")
        name = "".join(c if c.isalpha() or c.isdecimal() or c == "_" else "_" for c in directory)
        expected = "_" + name if name[0].isdecimal() or name in KEYWORDS else name
        if key != expected or key in result or sort_key <= previous:
            raise ValueError(f"RevResPath 目录与字段名不符、重复或未按生成顺序排列 {key}")
        # 空目录也能合法保留，使用其真实 Unity 文件夹元数据证明来源。
        meta = assets / "GameRes" / (directory + ".meta")
        if (not meta.is_file() or meta.resolve() != meta.absolute() or
                "folderAsset: yes" not in meta.read_text(encoding="utf-8-sig").splitlines()):
            raise ValueError(f"RevResPath 常量缺少对应的 Unity 目录 {key}")
        previous = sort_key
        result[key] = directory + "/"
    if not result:
        raise ValueError("RevResPath 生成常量为空")
    return result


def verify_signature(data, signature, modulus):
    """用随检出固定的公钥验证原始载荷；私钥只在发布步骤出现，Lite 构建无需私钥。"""
    from cryptography.exceptions import InvalidSignature
    from cryptography.hazmat.primitives import hashes
    from cryptography.hazmat.primitives.asymmetric import padding, rsa

    public = rsa.RSAPublicNumbers(65537, int.from_bytes(base64.b64decode(modulus, validate=True), "big")).public_key()
    try:
        public.verify(base64.b64decode(signature, validate=True), data, padding.PKCS1v15(), hashes.SHA256())
    except InvalidSignature as error:
        raise ValueError("V2 资源或联合目录签名无效") from error


def verify_envelope(raw, modulus):
    """先验签再读取目录，不信任信封外层附带的未签字段。"""
    if not 0 < len(raw) <= MAX_SIGNED:
        raise ValueError("V2 清单信封超过 2 MiB 上限")
    envelope = json.loads(raw)
    data = base64.b64decode(envelope["payload"], validate=True)
    verify_signature(data, envelope["signature"], modulus)
    return json.loads(data)


def unpack(packed):
    """在解压之前检查 RVMP 头、压缩范围和原始摘要，解压时再限制实际输出长度。"""
    if not HEADER.size < len(packed) <= MAX_RVMP:
        raise ValueError("V2 的 RVMP 文件超过 384 KiB 或不完整")
    magic, schema, length, compressed, checksum = HEADER.unpack_from(packed)
    payload = packed[HEADER.size:]
    if (magic != b"RVMP" or schema != 1 or not 0 < length <= MAX_TEXT or compressed != len(payload)
            or hashlib.sha256(payload).digest() != checksum):
        raise ValueError("V2 的 RVMP 头、容量或摘要不匹配")
    with gzip.GzipFile(fileobj=BytesIO(payload)) as source:
        plain = source.read(length + 1)
    if len(plain) != length:
        raise ValueError("V2 的 RVMP 解压长度不符")
    return plain


def address_map(encoded, bundles):
    """跨版比较只看逻辑地址与可达范围，允许同组内更换包名、包内文件名和依赖。"""
    if len(encoded) > MAX_RVMP * 4 // 3:
        raise ValueError("V2 的 RVMP Base64 超长")
    plain = unpack(base64.b64decode(encoded, validate=True)).decode("utf-8-sig")
    addresses = {}
    seen = set()
    for row in plain.replace("\r\n", "\n").replace("\r", "\n").split("\n"):
        line = row.strip()
        if not line or line.startswith("#"):
            continue
        fields = line.split("|")
        if len(fields) != 3:
            raise ValueError("V2 的资源映射必须是逻辑路径、包名、包内名三列")
        logical, name, inner = fields
        relative_name(logical)
        relative_name(inner)
        if name not in bundles or logical.casefold() in seen:
            raise ValueError(f"V2 逻辑名重复或引用不存在的包 {logical} → {name}")
        addresses[logical] = name
        seen.add(logical.casefold())
        if len(addresses) > 100000:
            raise ValueError("V2 逻辑地址超过 100000 条")
    if not addresses:
        raise ValueError("V2 资源映射为空")
    return addresses


def map_bytes(assets):
    """把构建使用的原始 RVMP 直接装入清单。严禁重新压缩导致同版 Windows / Android 内容地址漂移。"""
    path = assets / PACKED_MAP
    if not path.is_file() or path.resolve() != path.absolute() or path.stat().st_size > MAX_RVMP:
        raise ValueError("V2 缺少受信任的压缩资源映射或超过 384 KiB")
    packed = path.read_bytes()
    readable = assets / READABLE_MAP
    if (not readable.is_file() or readable.resolve() != readable.absolute() or readable.stat().st_size > 2 * MAX_TEXT + 3
            or unpack(packed).decode("utf-8-sig") != readable.read_text(encoding="utf-8-sig")):
        raise ValueError("V2 压缩映射与同版 ResMap.txt 不相同")
    return base64.b64encode(packed).decode("ascii")


def dependencies(folder, names):
    """解析平台主清单中每条有向边，保留文件声明的直接依赖，不展开成传递关系。"""
    graph = {}
    current = None
    for line in (folder / (folder.name + ".manifest")).read_text(encoding="utf-8-sig").splitlines():
        field, _, value = line.strip().partition(": ")
        if field == "Name":
            if value in graph or value not in names or not BUNDLE_NAME.fullmatch(value):
                raise ValueError(f"V2 主清单出现重复或未知包名 {value}")
            current = value
            graph[current] = set()
        elif field.startswith("Dependency_"):
            if current is None or value in graph[current] or value not in names or value == current:
                raise ValueError(f"V2 非法直接依赖 {current} → {value}")
            graph[current].add(value)
    if graph.keys() != set(names):
        raise ValueError("V2 平台主清单与原包集合不匹配")
    return graph


def closures(graph):
    """在有界拓扑序上求每个包的依赖闭包。多组共享同一文件时只累计一次。"""
    if (not 1 <= len(graph) <= 4096 or any(len(edges) > 1024 for edges in graph.values())
            or sum(map(len, graph.values())) > 65536):
        raise ValueError("V2 文件数或直接依赖规模超过限制")
    resolved = {}
    count = 0
    try:
        for name in TopologicalSorter(graph).static_order():
            if name not in graph:
                raise ValueError(f"V2 缺少所需的 AB {name}")
            found = set(graph[name])
            for child in graph[name]:
                found.update(resolved[child])
            count += len(found)
            if count > 262144:
                raise ValueError("V2 传递依赖项累计超过 262144")
            resolved[name] = found
    except CycleError as error:
        raise ValueError("V2 资源依赖存在环 " + " → ".join(error.args[1])) from error
    return resolved


def validate(plan, groups):
    """按安装包真实语义同时验证平台、组、文件、依赖闭包、字节和映射。"""
    if (plan["schema"] != 2 or plan["compatibility"] != compatibility(plan["platform"], groups)
            or not 1 <= len(plan["files"]) <= 4096):
        raise ValueError("V2 清单协议、兼容范围或文件数量错误")
    owners = {}
    graph = {}
    hashes = {}
    total = 0
    previous = ""
    for row in plan["files"]:
        name, size, sha = row["name"], row["size"], row["sha256"]
        tags, edges = row["groups"], row["dependencies"]
        if (not BUNDLE_NAME.fullmatch(name) or name <= previous or not DIGEST.fullmatch(sha)
                or type(size) is not int or not 0 < size <= MAX_BUNDLE or hashes.setdefault(sha, size) != size):
            raise ValueError(f"V2 文件名、顺序、大小或摘要错误 {name}")
        if (not isinstance(tags, list) or not isinstance(edges, list) or tags != sorted(set(tags))
                or not set(tags) <= set(groups) or edges != sorted(set(edges)) or name in edges):
            raise ValueError(f"V2 组或依赖必须有序、唯一且不能自引用 {name}")
        total += size
        previous = name
        owners[name] = set(tags)
        graph[name] = set(edges)
    if total > 2 ** 63 - 1 or all(owners.values()) or set().union(*owners.values()) != set(groups):
        raise ValueError("V2 资源总量异常、缺少核心包或缺少已登记分组")
    closures(graph)
    for name, children in graph.items():
        for dep in children:
            # 每个直接边都可达，传递关系自然成立。空组是内置，不能依赖任何可选独占项。
            if owners[dep] and (not owners[name] or not owners[dep].issuperset(owners[name])):
                raise ValueError(f"V2 文件依赖超出组范围 {name} → {dep}")
    return address_map(plan["map"], owners)


def check_upgrade(previous, current, groups):
    """同宿主只能增加地址或扩大可用范围。物理分包和包内路径变化不自动要求玩家升级。"""
    old = validate(previous, groups)
    new = validate(current, groups)
    if previous["compatibility"] != current["compatibility"]:
        raise ValueError("V2 同宿主不能改变平台、目录协议或组名集合")
    before = {item["name"]: set(item["groups"]) for item in previous["files"]}
    after = {item["name"]: set(item["groups"]) for item in current["files"]}
    for logical, bundle in old.items():
        if logical not in new:
            raise ValueError(f"V2 不能删除或改名仍受支持的逻辑地址 {logical}")
        required, available = before[bundle], after[new[logical]]
        if available and (not required or not available.issuperset(required)):
            raise ValueError(f"V2 逻辑地址可用范围缩小 {logical}")


def grant(plan, version):
    """下载许可只用于预算服务。Core 在许可中有明确资格，在真实安装目录中仍为空组。"""
    files = {}
    for item in plan["files"]:
        sha = item["sha256"]
        row = files.setdefault(sha, dict(sha256=sha, size=item["size"], groups=set()))
        if row["size"] != item["size"]:
            raise ValueError("同一 SHA 的文件大小不一致")
        row["groups"].update(item["groups"] or ["Core"])
    records = [dict(files[key], groups=sorted(files[key]["groups"])) for key in sorted(files)]
    payload = encode(dict(schema=2, platform=plan["platform"], purpose="download",
                          resourceVersion=version, files=records))
    if len(payload) > MAX_GRANT:
        raise ValueError("V2 下载许可超过现有预算服务 1 MiB 的上限")
    return payload
