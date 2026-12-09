"""检查 Android ARM64 ELF 的装载对齐和 APK 内未压缩库的数据起点。"""

import argparse
from pathlib import Path
from struct import Struct
from zipfile import BadZipFile, ZipFile, ZIP_DEFLATED, ZIP_STORED


# Android 16 KiB 页的字节数，同时用来检查 ELF 与 ZIP 两层对齐。
PAGE_SIZE = 16384
# ELF64 小端文件头和程序头布局，程序头描述动态链接器需要映射的段。
ELF_HEADER = Struct("<16sHHIQQQIHHHHHH")
PROGRAM_HEADER = Struct("<IIQQQQQQ")
# ZIP 本地文件头带有可变长文件名和额外字段，库的数据随后开始。
ZIP_LOCAL_HEADER = Struct("<4s22xHH")


def check_elf(stream, size):
    """验证一个 ARM64 动态库的所有 PT_LOAD 段，返回最小对齐值。"""
    header = stream.read(ELF_HEADER.size)
    if len(header) != ELF_HEADER.size or not header.startswith(b"\x7fELF\x02\x01\x01"):
        raise ValueError("缺少 ELF64 小端文件头")
    _, kind, machine, _, _, table, _, _, _, entry_size, count, *_ = ELF_HEADER.unpack(header)
    if kind != 3 or machine != 183:
        raise ValueError("不是 ARM64 ELF 动态库")
    if table < ELF_HEADER.size or entry_size != PROGRAM_HEADER.size or table + entry_size * count > size:
        raise ValueError("ELF 程序头表越界或格式异常")

    alignments = []
    stream.seek(table)
    for _ in range(count):
        segment, _, offset, address, _, file_size, memory_size, alignment = PROGRAM_HEADER.unpack(
            stream.read(entry_size)
        )
        if segment != 1:
            continue
        if alignment < PAGE_SIZE or alignment & (alignment - 1) or (offset - address) % alignment:
            raise ValueError(f"PT_LOAD 未按 16 KiB 对齐（p_align=0x{alignment:x}, p_offset=0x{offset:x}, p_vaddr=0x{address:x}）")
        if offset + file_size > size or file_size > memory_size:
            raise ValueError("ELF 装载段大小越界")
        alignments.append(alignment)
    if not alignments:
        raise ValueError("ELF 中缺少 PT_LOAD 装载段")
    return min(alignments)


def zip_storage(raw_apk, entry):
    """压缩库解压后装载，未压缩库在 APK 内的实际起点仍须对齐。"""
    if entry.compress_type == ZIP_DEFLATED:
        return "压缩存储"
    if entry.compress_type != ZIP_STORED:
        raise ValueError("APK 原生库采用不支持的压缩格式")

    raw_apk.seek(entry.header_offset)
    signature, filename_size, extra_size = ZIP_LOCAL_HEADER.unpack(raw_apk.read(ZIP_LOCAL_HEADER.size))
    offset = entry.header_offset + ZIP_LOCAL_HEADER.size + filename_size + extra_size
    if signature != b"PK\x03\x04" or offset % PAGE_SIZE:
        raise ValueError(f"APK 未压缩库的数据起点未按 16 KiB 对齐（offset={offset}）")
    return f"未压缩，数据偏移 {offset}"


def check_apk(apk):
    """检查 APK 中每个 ARM64 原生库，两层失败分别显示，便于一次定位。"""
    results = []
    errors = []
    with apk.open("rb") as raw_apk, ZipFile(apk) as package:
        entries = [info for info in package.infolist()
                   if info.filename.startswith("lib/arm64-v8a/") and info.filename.endswith(".so")]
        if not entries or len({info.filename for info in entries}) != len(entries):
            raise ValueError("APK 缺少 ARM64 原生库或存在重复的库路径")
        for entry in entries:
            try:
                with package.open(entry) as stream:
                    alignment = check_elf(stream, entry.file_size)
                results.append(f"{entry.filename}  PT_LOAD 0x{alignment:x}，{zip_storage(raw_apk, entry)}")
            except (BadZipFile, ValueError) as error:
                errors.append(f"{entry.filename}  {error}")
    if errors:
        raise ValueError("Android 16 KiB 页兼容校验失败：\n" + "\n".join(errors))
    return results


def main():
    """供 CI 和本地诊断读取真实二进制，失败时返回非零退出码。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kind", choices=("elf", "apk"))
    parser.add_argument("file", type=Path)
    args = parser.parse_args()
    try:
        if args.kind == "apk":
            print("\n".join(check_apk(args.file)))
        else:
            with args.file.open("rb") as stream:
                alignment = check_elf(stream, args.file.stat().st_size)
            print(f"{args.file.name}  PT_LOAD 0x{alignment:x}")
    except (BadZipFile, OSError, ValueError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()
