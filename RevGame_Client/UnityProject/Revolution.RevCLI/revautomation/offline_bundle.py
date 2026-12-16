"""RevAB 离线发行工具。仅重封装本地 UnityFS，不导入 Unity、不联网、不修改输入。"""

import argparse
import hashlib
import json
import lzma
from pathlib import Path
import re
import shutil
import struct
import zlib


# 只处理已验证的 UnityFS 8 前置目录布局，其他版本保持原样。
_PREFIX = b"UnityFS\0\0\0\0\x08"
# 限定单包解码峰值，移动端按包串行处理。
_LIMIT = 64 * 1024 * 1024
# 单独标记离线交付格式，普通包沿用原清单。
FORMAT = "revab-lzma-1"
# Unity 使用五字节的 LZMA1 属性头，实际长度由块表保存。
_PROPS = b"\x5d\x00\x00\x80\x00"
# 属性字节 0x5d 对应 lc=3、lp=0、pb=2，字典为 8 MiB。
_FILTERS = [{"id": lzma.FILTER_LZMA1, "dict_size": 1 << 23, "lc": 3, "lp": 0, "pb": 2}]


def _sha(data):
    """对实际文件或完整解码数据计算摘要。"""
    return hashlib.sha256(data).hexdigest()


def _length(data, pos, value):
    """解开 LZ4 的扩展长度，连续的 255 表示还有后续字节。"""
    if value == 15:
        while True:
            if pos >= len(data):
                raise ValueError("LZ4 长度截断")
            extra = data[pos]
            value += extra
            pos += 1
            if extra != 255:
                break
    return value, pos


def _lz4(data, size):
    """解出独立的 LZ4/LZ4HC 块。重叠回引用只能读取本块已经生成的字节。"""
    out = bytearray()
    pos = 0
    while pos < len(data):
        tag = data[pos]
        count, pos = _length(data, pos + 1, tag >> 4)
        if pos + count > len(data) or len(out) + count > size:
            raise ValueError("LZ4 字面量越界")
        out.extend(data[pos:pos + count])
        pos += count
        if pos == len(data):
            break
        if pos + 2 > len(data):
            raise ValueError("LZ4 距离截断")
        distance = data[pos] | data[pos + 1] << 8
        count, pos = _length(data, pos + 2, tag & 15)
        count += 4
        if not 0 < distance <= len(out) or len(out) + count > size:
            raise ValueError("LZ4 回引用越界")
        start = len(out) - distance
        if count <= distance:
            out.extend(out[start:start + count])
        else:
            out.extend((out[start:] * ((count + distance - 1) // distance))[:count])
    if len(out) != size:
        raise ValueError("LZ4 块实际长度不匹配")
    return bytes(out)


def _decode(block, size, mode):
    """按块表还原字节，拒绝未知的压缩算法、字典、错误长度和尾随数据。"""
    if not 0 < size <= _LIMIT:
        raise ValueError("非法块大小")
    if mode in (2, 3):
        return _lz4(block, size)
    if mode == 0 and len(block) == size:
        return block
    if mode == 1 and block.startswith(_PROPS):
        reader = lzma.LZMADecompressor(format=lzma.FORMAT_RAW, filters=_FILTERS)
        decoded = reader.decompress(block[5:], max_length=size + 1)
        if len(decoded) == size and reader.eof and not reader.unused_data:
            return decoded
    raise ValueError("不支持的 UnityFS 数据块或长度不一致")


def _aligned(value):
    """UnityFS 8 文件头与块数据均按 16 字节对齐。"""
    return (value + 15) & ~15


def _read(data, packed=False):
    """保留版本、内容散列及完整节点目录，仅拆开物理存储块，不反序列化资产。"""
    if not data.startswith(_PREFIX):
        raise ValueError("不是 UnityFS 8")
    start = data.index(b"\0", data.index(b"\0", len(_PREFIX)) + 1) + 1
    length, stored, size, flags = struct.unpack_from(">QIII", data, start)
    if length != len(data) or flags not in ((0x240,) if packed else (0x242, 0x243, 0x240)):
        raise ValueError("不支持的 UnityFS 目录布局")
    base = _aligned(start + 20)
    info = _decode(data[base:base + stored], size, flags & 63)
    count, = struct.unpack_from(">I", info, 16)
    if not 1 <= count <= 4096 or (packed and count != 1):
        raise ValueError("UnityFS 块数越界")
    cursor = _aligned(base + stored)
    body = bytearray()
    for i in range(count):
        raw, encoded, mode = struct.unpack_from(">IIH", info, 20 + i * 10)
        if mode not in ((0x41,) if packed else (0, 2, 3)) or len(body) + raw > _LIMIT:
            raise ValueError("不支持的块或超出单包预算")
        body.extend(_decode(data[cursor:cursor + encoded], raw, mode & 63))
        cursor += encoded
    nodes = info[20 + 10 * count:]
    if cursor != length or len(nodes) < 4:
        raise ValueError("UnityFS 数据截断或存在多余数据")
    return data[:start], info[:16], nodes, bytes(body)


def _pack(parts):
    """将完整内容编码成原生 UnityFS 流式 LZMA 块，保留目录中的顺序、名称、偏移和类型。"""
    prefix, digest, nodes, body = parts
    block = _PROPS + lzma.compress(body, format=lzma.FORMAT_RAW, filters=_FILTERS)
    info = digest + struct.pack(">IIIH", 1, len(body), len(block), 0x41) + nodes
    base = _aligned(len(prefix) + 20)
    offset = _aligned(base + len(info))
    head = prefix + struct.pack(">QIII", offset + len(block), len(info), len(info), 0x240)
    return (head.ljust(base, b"\0") + info).ljust(offset, b"\0") + block


def _path(root, name):
    """仅接收平台目录内普通文件。路径不兼容时整份候选退回常规发布。"""
    if not re.fullmatch(r"[a-zA-Z0-9_-][a-zA-Z0-9_.-]*", name):
        raise ValueError("当前离线格式只支持单级 AB 名称")
    file = root / name
    if file.is_symlink() or not file.is_file() or file.resolve().parent != root.resolve():
        raise ValueError(f"非法 AB 文件 {name}")
    return file


def _manifest(folder):
    """校验源清单的主包、业务包和每份依赖清单。"""
    doc = json.loads(_path(folder, "BuildManifest.json").read_text(encoding="utf-8-sig"))
    if doc.get("integrityVersion") != 1 or doc.get("offlineFormat") or not doc["bundles"]:
        raise ValueError("需要未封装的 RevAB v1 清单")
    main = folder.name
    files = {main: doc["mainSha256"], main + ".manifest": doc["mainManifestSha256"]}
    for row in doc["bundles"]:
        name = row["name"]
        if name in files or name + ".manifest" in files or name == "BuildManifest.json":
            raise ValueError("AB 名称重复")
        files[name] = row["sha256"]
        files[name + ".manifest"] = row["manifestSha256"]
        if _path(folder, name).stat().st_size != row["size"]:
            raise ValueError(f"AB 长度不匹配 {name}")
    for name, sha in files.items():
        if _sha(_path(folder, name).read_bytes()) != sha:
            raise ValueError(f"AB 摘要不匹配 {name}")
    return doc


def _crc(source, name, body):
    """用 Unity 构建产生的原始 CRC 作独立对照，运行时转码也传入同一 CRC。"""
    manifest = _path(source, name + ".manifest").read_text(encoding="utf-8-sig")
    found = re.search(r"^CRC: (\d+)$", manifest, re.M)
    if not found or int(found[1]) != zlib.crc32(body) or int(found[1]) == 0:
        raise ValueError(f"Unity CRC 不符或缺少可用 CRC {name}")
    return int(found[1])


def _describe(row, encoded, parts, crc):
    """清单记录原文件、交付文件及未压缩内容的身份，Unity 依赖哈希保持不变。"""
    row.update(sourceSha256=row["sha256"], sourceSize=row["size"], offlineCrc=crc,
               payloadSha256=_sha(parts[-1]), sha256=_sha(encoded), size=len(encoded))


def verify(source, output):
    """独立从磁盘重读两套包，逐项核对未封装文件及每个转换包的完整节点和数据。"""
    source, output = Path(source), Path(output)
    doc = _manifest(source)
    shipped = json.loads(_path(output, "BuildManifest.json").read_text(encoding="utf-8-sig"))
    doc["offlineFormat"] = FORMAT
    saved = 0
    for name in (source.name, source.name + ".manifest"):
        if _path(source, name).read_bytes() != _path(output, name).read_bytes():
            raise ValueError("离线主包不一致")
    for row in doc["bundles"]:
        name = row["name"]
        if _sha(_path(output, name + ".manifest").read_bytes()) != row["manifestSha256"]:
            raise ValueError(f"依赖清单已变动 {name}")
        encoded = _path(output, name).read_bytes()
        if _sha(encoded) == row["sha256"]:
            continue
        parts = _read(_path(source, name).read_bytes())
        if _read(encoded, packed=True) != parts or len(encoded) >= row["size"]:
            raise ValueError(f"离线还原不一致或体积未减小 {name}")
        saved += row["size"] - len(encoded)
        _describe(row, encoded, parts, _crc(source, name, parts[-1]))
    if not saved or doc != shipped:
        raise ValueError("离线清单不匹配或没有收益")
    return saved


def keep_dependencies(source, names, roots):
    """加载遮罩必须在本地转码之前可用，递归保留指定包与其原生依赖。"""
    keep = set()
    todo = list(roots)
    while todo:
        name = todo.pop()
        if name in keep:
            continue
        if name not in names:
            raise ValueError(f"清单缺少启动资源 {name}")
        keep.add(name)
        text = _path(source, name + ".manifest").read_text(encoding="utf-8-sig")
        _, header, deps = text.rpartition("\nDependencies:")
        if not header:
            raise ValueError(f"无法识别启动包依赖 {name}")
        if deps.strip() == "[]":
            continue
        for line in deps.strip().splitlines():
            if not line.startswith("- "):
                raise ValueError(f"无法解析启动包依赖 {name}")
            todo.append(line[2:].strip().replace("\\", "/").rsplit("/", 1)[-1])
    return keep


def prepare(source, output, keep=()):
    """只写全新目录，保留全部 .meta。未验证的候选不允许替代原始发布。"""
    source, output = Path(source), Path(output)
    doc = _manifest(source)
    if output.resolve().is_relative_to(source.resolve()):
        raise ValueError("候选不能写入源资源目录")
    if any(p.is_symlink() or not p.is_file() for p in source.iterdir()):
        raise ValueError("离线首包只接受平铺的普通文件")
    retained = keep_dependencies(source, {row["name"] for row in doc["bundles"]}, keep)
    shutil.copytree(source, output)
    doc["offlineFormat"] = FORMAT
    count = 0
    for row in doc["bundles"]:
        # 小文件只省数百字节，解压和缓存管理开销更大，直接沿用原文件。
        if row["name"] in retained or row["size"] < 65536 or row["size"] > _LIMIT:
            continue
        name = row["name"]
        original = (source / name).read_bytes()
        try:
            parts = _read(original)
        except (ValueError, struct.error):
            continue
        encoded = _pack(parts)
        if len(encoded) + 8192 >= len(original):
            continue
        _describe(row, encoded, parts, _crc(source, name, parts[-1]))
        (output / name).write_bytes(encoded)
        count += 1
    (output / "BuildManifest.json").write_text(
        json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    saved = verify(source, output)
    print(f"RevAB 离线封装 {count} 包，业务包合计节省 {saved:,} 字节，已还原核对全部内容。")
    return saved


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--verify", action="store_true", help="只核验既有候选")
    parser.add_argument("--keep", action="append", default=[], help="保持原格式的启动包，可多次指定")
    args = parser.parse_args()
    if args.verify:
        verify(args.source, args.output)
    else:
        prepare(args.source, args.output, args.keep)
