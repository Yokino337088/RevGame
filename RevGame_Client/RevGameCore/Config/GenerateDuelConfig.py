"""把策划 JSON 编成两端共享的只读配置。路径按仓库相对位置解析，不依赖作者电脑。"""
from pathlib import Path
import json
from xml.etree import ElementTree
from zipfile import ZipFile


def pick_duration(workbook):
    """读取 PvpRule 的 Excel 数值；仅生成权威准备时钟，不改变原生配置包。"""
    # Excel 解包后的单元格标签都带这个 OpenXML 命名空间。
    ns = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
    # xlsx 是 ZIP 容器；在退出读取范围时自动关闭文件。
    with ZipFile(workbook) as book:
        # PvpRule 这份表使用首个工作表，直接读 XML 以免引入额外依赖。
        sheet = ElementTree.fromstring(book.read("xl/worksheets/sheet1.xml"))
        # 没有共享字符串表时先用空列表，内联字符串仍可正常读取。
        shared = []
        # 检查该工作簿是否把单元格文本去重保存在独立文件。
        if "xl/sharedStrings.xml" in book.namelist():
            # 解出共享文本表，与工作表单元格的索引对应。
            strings = ElementTree.fromstring(book.read("xl/sharedStrings.xml"))
            # 一个共享字符串可能分成多段格式化文本，需要完整拼回。
            shared = ["".join(t.text or "" for t in s.iter(ns + "t")) for s in strings]

        # 从单个 Excel 单元格提取可比较的文字或可转整数的数值字符串。
        def cell_value(cell):
            # 内联文本直接存于这个单元格，无需查共享字符串表。
            if cell.get("t") == "inlineStr":
                # 保留单元格实际的各段文本，空内容接成空串。
                return "".join(t.text or "" for t in cell.iter(ns + "t"))
            # 取数值节点，普通数字就是文本，共享字符串则是数字索引。
            value = cell.findtext(ns + "v")
            # 根据单元格类型查共享文本或保留原始数值。
            return shared[int(value)] if cell.get("t") == "s" else value

        # 收集所有同名配置的值，便于同时拒绝缺失和重名配置。
        values = []
        # 按 XML 中的行遍历，逐行核对配置名。
        for row in sheet.iter(ns + "row"):
            # 把地址如 B7 转成列名 B，同时解出该格内容。
            cells = {c.get("r").rstrip("0123456789"): cell_value(c) for c in row}
            # 约定 B 列是配置名，仅匹配目标配置。
            if cells.get("B") == "DuelPickDurationMs":
                # 对应 C 列应填写整数毫秒，转换失败会停止生成。
                values.append(int(cells["C"]))
    # 关闭文件后确认命中一项且时长合理，再交给托管的权威计时。
    if len(values) != 1 or not 1000 <= values[0] <= 60000:
        # 无合法的唯一值就终止，避免构建进一个错误的选角时间。
        raise ValueError("九路围棋配置必须包含唯一的 DuelPickDurationMs，范围 1000 到 60000 毫秒")
    # 返回已核对的毫秒数，生成的原生规则字不使用它。
    return values[0]

# 以生成器位置为起点，使 CI、服务器开发机和 Unity 工程使用同一个数值来源。
folder = Path(__file__).resolve().parent
# 选角时间由既有棋局 Excel 提供，路径相对于客户端目录。
pick_ms = pick_duration(folder.parents[1] / "配置表/九路围棋配置.xlsx")
# 决斗战斗数值从同目录 JSON 以 UTF-8 读取。
data = json.loads((folder / "Duel.v1.json").read_text(encoding="utf-8"))
# 场地规则包含初始血量、边界、位移、能量和时限。
arena = data["arena"]
# 原生 FIFO 和联机握手共享这个协议版本。
protocol = data["coreProtocol"]
# 鸦印参数同时生成到原生和托管端，并纳入联机规则指纹。
mark = data["ravenMark"]
if any(type(mark[key]) is not int or not 1 <= mark[key] <= 600 for key in ("frames", "bonus")):
    raise ValueError("鸦印帧数和额外伤害应为 1 至 600 的整数")
# 对账间隔以逻辑帧为单位，供托管宿主定时交换指纹。
hash_sample_frames = data["hashSampleFrames"]
# 帧上限为零时仍按血量结算，正数开启限时。
frame_limit = arena["frameLimit"]
# 不接受小数或布尔值；限时值还须位于原生支持的闭区间内。
if type(frame_limit) is not int or (frame_limit != 0 and not 10 <= frame_limit <= 10000):
    # 遇到运行端不能接纳的时限立即失败，避免生成不可启动的配置。
    raise ValueError("决斗帧上限必须为 0（不限时）或 10 到 10000")
# 采样周期必须是有效正整数，有限时还需能在本局长度内采到。
if (type(hash_sample_frames) is not int or not 1 <= hash_sample_frames <= 10000
        or (frame_limit > 0 and hash_sample_frames > frame_limit)):
    # 直接指出对账周期错误，而不是生成一直收不到样本的配置。
    raise ValueError("决斗对账间隔必须是正整数，限时对局中不得超过对局帧上限")
# 规则与两端的固定 20 Hz 时钟必须匹配。
if arena["frameMilliseconds"] != 50:
    # 拒绝不一致的步长，以免表现计时和原生判定失去同步。
    raise ValueError("决斗逻辑帧固定为 50 毫秒（20 Hz）")
# 跳跃配置单独保存原始千分格参数。
jump = data["jump"]
# 分别取每帧初始位移及每帧减少的速度。
jump_speed, jump_gravity = jump["speed"], jump["gravity"]
# 初速和重力要是原生接受的正整数，确保定点轨迹有效。
if (type(jump_speed) is not int or not 1 <= jump_speed <= 600
        or type(jump_gravity) is not int or not 1 <= jump_gravity <= 200):
    # 越界时中止，防止生成一份开局就会拒绝的配置。
    raise ValueError("决斗跳跃初速或重力超出原生配置范围")
# 原生先加本帧速度再扣重力。累加正速度段得到峰值，只供表现阶段选择。
ascent_frames = (jump_speed + jump_gravity - 1) // jump_gravity
# 将正速度的等差数列求和，得只供表现使用的千分格峰值。
jump_apex_height = ascent_frames * jump_speed - jump_gravity * ascent_frames * (ascent_frames - 1) // 2
# 顺序是小端配置包的契约。新增字段需要同时核对托管端协议与 C++ 消费位置。
words = [arena[k] for k in ("health", "extent", "movePerFrame", "frameLimit", "spawnOffset",
                             "energy", "energyPerFrame", "energyPerHit", "frameMilliseconds")]
# 顺序为普攻一段、技能一、大招、技能二、普攻二段、普攻三段。前 27 字保留场地和跳跃下标。
attacks = data["attacks"]
# 确认固定的六招布局，防止后续下标或生成的协议字数错位。
assert len(attacks) == 6
# 记住每个动作距离在原生包的下标，托管端选角后使用这些位置覆盖。
hit_range_offsets = []
# 先写传统协议靠前的三个动作。
for attack in attacks[:3]:
    # 距离是五字招式块的第二字，记录未来的实际写入位置。
    hit_range_offsets.append(len(words) + 1)
    # 按原生 AttackOffset 使用的顺序附加基础属性。
    words += [attack[k] for k in ("damage", "range", "hitFrame", "duration", "cost")]
# 按既有协议留出跳跃三字区，后面招式从下一字继续。
words += [jump[k] for k in ("speed", "gravity", "hitHeight")]
# 追加技能二和两段普攻派生动作。
for attack in attacks[3:]:
    # 同样记录这一段的距离下标，以便选择角色后覆盖。
    hit_range_offsets.append(len(words) + 1)
    # 保持五字布局与前三招完全一致。
    words += [attack[k] for k in ("damage", "range", "hitFrame", "duration", "cost")]
# 后续窗口的位 0～3 对应玩家四个输入槽。派生普攻段位只由原生世界选择。
for attack in attacks:
    # 每招附加四项连段规则，取消与硬直用帧，前冲用千分格。
    words += [attack[k] for k in ("cancelFrame", "stun", "advance", "next")]
# 生成的默认配置把鸦鸦距离放在白方槽。按动作号追加六字，保留原招式和跳跃下标。
yaya_ranges = data["yayaRanges"]
# 覆盖表必须每招恰好一项，范围不得大于场地全宽。
if len(yaya_ranges) != len(attacks) or any(type(r) is not int or not 1 <= r <= arena["extent"] * 2 for r in yaya_ranges):
    # 配置不合法时直接指出白方命中距离问题。
    raise ValueError("鸦鸦的六项距离必须是场地宽度以内的正整数")
# 记录白方距离块的起点，供两端以相同布局访问。
yaya_range_offset = len(words)
# 附加六个白方距离值，前面的规则下标保持原位。
words += yaya_ranges
# 编码前统一确认配置字都是原生可接受的非负有界整数。
assert all(type(x) is int and 0 <= x <= 100000 for x in words)
# 生成每个招式的 C# 时长分支，槽号从 1 开始。
duration_cases = "\n".join(f'                {slot} => {attack["duration"]},'
                            for slot, attack in enumerate(attacks, 1))
# 用相同顺序生成各招的命中年龄分支。
hit_cases = "\n".join(f'                {slot} => {attack["hitFrame"]},'
                       for slot, attack in enumerate(attacks, 1))
# 配对共用招式和白方距离，生成托管端按角色取范围的分支。
range_cases = "\n".join(f'                {slot} => white ? {yaya_range} : {attack["range"]},'
                         for slot, (attack, yaya_range) in enumerate(zip(attacks, yaya_ranges), 1))
# 同时把入场资格和战斗数值纳入指纹，防止两端只更新了一半。
# 从约定的规则指纹初值开始。
fingerprint = 2166136261
# 依序混入规则字、棋局资格、协议版本和联机采样间隔。
for word in words + [data["eligibility"]["minimumMove"], data["eligibility"]["minimumLeadHalfPoints"], protocol, hash_sample_frames, mark["frames"], mark["bonus"]]:
    # 将每次计算结果限制为 32 位，让 Python 大整数遵循协议的回绕方式。
    fingerprint = ((fingerprint ^ word) * 16777619) & 0xffffffff
# 根据生成器位置找到 Unity 工程中托管配置的固定路径。
target = folder.parents[1] / "UnityProject/RevGame.Unity/Assets/GameScripts/Pvp/Duel/DuelConfig.Generated.cs"
# 让临时构建环境也能新建输出的父目录。
target.parent.mkdir(parents=True, exist_ok=True)
# 生成供托管 HUD、AI、选角和开局包调用的 C# 配置类。
target.write_text(f"""// 由 RevGameCore/Config/GenerateDuelConfig.py 生成，请编辑 Duel.v1.json 后重新生成。
namespace RevGame.Pvp.Duel
{{
    // 两端共用的生成配置。策划改 JSON 后重新生成，并让客户端和服务端一起使用新指纹。
    public static class DuelConfig
    {{
        // 原生 FIFO 协议版本，同时纳入联机决斗指纹。
        internal const int CoreProtocol = {protocol};
        // 鸦印有效逻辑帧数，重复命中时刷新。
        public const int RavenMarkFrames = {mark["frames"]};
        // 掠羽引爆时增加的伤害。
        public const int RavenBonus = {mark["bonus"]};
        // 从第几手开始允许判定中局劣势。
        public const int MinimumMove = {data["eligibility"]["minimumMove"]};
        // 入场最小估算分差，单位为半目。
        public const int MinimumLead = {data["eligibility"]["minimumLeadHalfPoints"]};
        // 每席的初始生命值，也是 HUD 血条的满值。
        public const int Health = {arena["health"]};
        // 能量上限，用于 HUD 比例换算。
        public const int Energy = {arena["energy"]};
        // 两席距离场地中心的初始横向距离，单位千分格。
        public const int SpawnOffset = {arena["spawnOffset"]};
        // 原生左右边界的绝对横坐标，单位千分格。场景按此坐标布置结界。
        public const int ArenaExtent = {arena["extent"]};
        // 读取指定角色的招式距离，单位为千分格。表现用它对齐枪芒，判伤仍由原生结算。
        public static int ActionRange(bool yaya, int action)
        {{
            return action switch
            {{
{range_cases.replace("white ?", "yaya ?")}
                _ => 0
            }};
        }}
        // AI 选择技能意图需要的能量；是否真正扣除由原生招式规则决定。
        public const int SkillCost = {data["attacks"][1]["cost"]};
        // 技能二的能量门槛，HUD 和 AI 共用。
        public const int SkillTwoCost = {data["attacks"][3]["cost"]};
        // AI 选择大招意图需要的能量。
        public const int UltimateCost = {data["attacks"][2]["cost"]};
        // 0 表示不限时。正数是限时规则的逻辑帧上限。
        public const int FrameLimit = {frame_limit};
        // 逻辑帧对应的毫秒数，用于宿主限速和显示时间换算。
        public const int FrameMs = {arena["frameMilliseconds"]};
        // 普通跳跃的原生峰值，单位为千分格。仅供角色表现按高度分段。
        internal const int JumpApexHeight = {jump_apex_height};
        // 联机每隔多少个已执行逻辑帧交换一次指纹。终局另外校验。
        public const int HashSampleFrames = {hash_sample_frames};
        // 九路围棋配置表导出的完整选角窗口，单位毫秒，由决斗权威计时。
        public const int PickDurationMs = {pick_ms};
        // 招式持续的逻辑帧数，用于表现采样和输入缓冲。
        public static int ActionDuration(int action)
        {{
            return action switch
            {{
{duration_cases}
                _ => 0
            }};
        }}
        // 权威判伤的动作年龄。表现用它对齐枪尖接触与实际命中时刻。
        public static int ActionHitFrame(int action)
        {{
            return action switch
            {{
{hit_cases}
                _ => 0
            }};
        }}
        // 两席握手比较的 31 位规则指纹。
        public const int Fingerprint = {fingerprint & 0x7fffffff};
        // 每局构造一份配置包内容，调用方可按小端协议写入本端实例。
        public static int[] CreateCoreWords(bool firstYaya = false, bool secondYaya = true)
        {{
            int[] result = {{ {", ".join(map(str, words))} }};
            // 原生字节布局仍按座位。锁角后把对应角色的距离写进原座位槽，不改变 FIFO 或 DLL。
{chr(10).join(f"            result[{offset}] = ActionRange(firstYaya, {i});" for i, offset in enumerate(hit_range_offsets, 1))}
{chr(10).join(f"            result[{yaya_range_offset + i - 1}] = ActionRange(secondYaya, {i});" for i in range(1, 7))}
            return result;
        }}
    }}
}}
""", encoding="utf-8")
# C++ 头文件和托管配置一次生成，减少手工同步的风险。
native_target = folder.parent / "Include/DuelProtocol.Generated.h"
# 用同一批规则字输出原生协议常量和回归默认配置。
native_target.write_text(f"""// 由 Config/GenerateDuelConfig.py 生成。
#pragma once
#include <array>
#include <cstdint>

namespace RevGameCore
{{
    // 开局和整帧包的协议版本。接入方按此校验，旧布局不会进入世界。
    constexpr int WireVersion = {protocol};
    // 鸦袭命中后保留的逻辑帧数。
    constexpr int RavenMarkFrames = {mark["frames"]};
    // 每次掠羽最多结算一次额外伤害。
    constexpr int RavenBonus = {mark["bonus"]};
    // 每个逻辑帧对应的真实毫秒数，开局配置须与这个固定步长一致。
    constexpr int FrameMilliseconds = {arena["frameMilliseconds"]};
    // 白方六项距离从这里开始。默认用鸦鸦数据，宿主开局时按该席所选角色填值。
    constexpr int YayaRangeOffset = {yaya_range_offset};
    // 原生回归与托管开局包共用的规则字，防止测试继续使用旧招式布局。
    inline constexpr std::array<int32_t, {len(words)}> DefaultDuelSettings{{ {", ".join(map(str, words))} }};
}}
""", encoding="utf-8")
