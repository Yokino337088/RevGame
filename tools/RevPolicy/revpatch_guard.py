"""以同一份低频白名单检查工作区、Git 索引、PR 快照和离线编译器真实输出。"""

from io import BytesIO
import json
import re
import subprocess


# 两条发布路径和规则检查共用固定位置，不接受命令行提供的替代策略。
POLICY = "tools/RevPolicy/revpatch_allowlist.json"
# 这里只缩小送入 Roslyn 的文本量。转义标识符和反射调用也必须交给语法树。
INTERESTING = re.compile(rb"GameRules|RevPatch|\\[uU]|Get(?:Type|Method|Field|Propert|Member|Runtime|Exported)"
                         rb"|CreateDelegate|InvokeMember|DeclaredMethod|DeclaredField|FindMembers")


def rules(data):
    """验证编号、签名、调用者和评审理由，拒绝空表、通配符及重复编号。"""
    doc = json.loads(data)
    if doc.get("schema") != 1 or not isinstance(doc.get("rules"), list) or not doc["rules"]:
        raise ValueError("REV250 RevPatch 缺少有效的低频规则白名单")
    names = set()
    selected = {}
    for item in doc["rules"]:
        key = item["id"]
        if (not re.fullmatch("[A-Za-z][A-Za-z0-9_.-]{0,95}", key)
                or not re.fullmatch(r"(int|float|bool)\((?:(?:int|float|bool)(?:,(?:int|float|bool)){0,7})?\)",
                                    item["signature"])
                or not re.fullmatch(r"(?:[A-Za-z0-9_]+/)+[A-Za-z0-9_.]+\.cs", item["file"])
                or not re.fullmatch(r"RevGame(?:\.[A-Za-z_][A-Za-z0-9_]*)+", item["owner"])
                or not all(re.fullmatch("[A-Za-z_][A-Za-z0-9_]*", item[field]) for field in ("method", "caller"))
                or not re.fullmatch("[A-Za-z0-9_,.]*", item["parameters"])
                or not item["reason"].strip() or key in selected or item["method"] in names):
            raise ValueError(f"REV250 RevPatch 需要逐项登记唯一的方法与精确调用位置，问题条目 {key}")
        selected[key] = item["signature"]
        names.add(item["method"])
    return selected


def sources(snapshot, names):
    """工作区读取实际文件，暂存区和提交只读取 Git 对象，使用一次批处理避免逐文件拉起 Git。"""
    if not snapshot.tree and not snapshot.staged:
        for path in names:
            yield path, snapshot.read(path)
        return
    if any("\n" in name or "\r" in name for name in names):
        raise ValueError("业务脚本路径不得含换行")
    listing = "".join(f"{snapshot.tree or ''}:{path}\n" for path in names).encode("utf-8")
    data = subprocess.check_output(["git", "-C", str(snapshot.root), "cat-file", "--batch"],
                                   input=listing, timeout=90)
    result = BytesIO(data)
    for path in names:
        header = result.readline().split()
        if len(header) != 3 or header[1] != b"blob":
            raise ValueError(f"无法读取 RevPatch 业务脚本 {path}")
        text = result.read(int(header[2]))
        if result.read(1) != b"\n":
            raise ValueError("读取 RevPatch 快照时数据不完整")
        yield path, text


def scope(snapshot, assets, changes, from_base=False, force=False):
    """只要触及业务脚本或名单，就重新检查全体调用者。旧违规、未变脚本和生成目录都不豁免。"""
    prefix = assets + "/GameScripts/"
    relevant = any(path and (path == POLICY or path.startswith("tools/RevPolicy/") or
                             path.startswith(prefix) and path.lower().endswith(".cs"))
                   for pair in changes for path in pair)
    if not force and not relevant:
        return None
    # 不使用 RevPatch 的独立框架示例没有此游戏业务目录。
    names = sorted(p for p in snapshot.files if p.startswith(prefix) and p.lower().endswith(".cs"))
    if not names and POLICY not in snapshot.files and not force:
        return None
    if POLICY not in snapshot.files:
        raise ValueError("REV250 缺少 RevPatch 白名单，禁止编译")
    data = snapshot.read(POLICY, old=from_base).decode("utf-8-sig")
    rules(data)
    files = {name[len(prefix):]: text.decode("utf-8-sig") for name, text in sources(snapshot, names)
             if INTERESTING.search(text) or name.startswith(prefix + "Core/Patches/")}
    return {"Root": prefix, "Rules": json.loads(data)["rules"], "Files": files}
