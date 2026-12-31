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
# 当前构建的配置由此处唯一选定。Duel.v1.json 保留为旧规则资料。
rules_file = "Duel.v2.json"
# 决斗战斗数值从选定的 JSON 以 UTF-8 读取。
data = json.loads((folder / rules_file).read_text(encoding="utf-8"))
# 场地规则包含初始血量、边界、位移、能量和时限。
arena = data["arena"]
# 原生 FIFO 和联机握手共享这个协议版本。
protocol = data["coreProtocol"]
# v11 的线格式为六个请求、八个实际动作。升版时须随生成布局一起调整。
if protocol != 11:
    raise ValueError("决斗生成器当前支持 v11 的八动作布局")
# 请求槽 1 到 6 由线格式接受，7 保留。动作号 5、6 仍是普攻派生段。
max_request_slot = 6
# 每项限制对应动作在命中后的合法后继。用不同于动作号的请求位表示。
allowed_followups = (15, 12, 0, 6, 31, 46, 8, 4)
# 站在地面且当前连段已经结束时，可发四个普通请求和挑羽。
grounded_neutral_options = 15 | (1 << (max_request_slot - 1))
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
# 依次为原有六动作、沉踢、挑羽。前 72 字保留 v10 的字段下标。
attacks = data["attacks"]
# 鸦鸦所有动作的横向命中距离，仍可按所选角色覆盖任一席。
yaya_ranges = data["yayaRanges"]
if len(attacks) != len(allowed_followups):
    raise ValueError("v11 决斗需要原有六动作、沉踢和挑羽")
if len(yaya_ranges) != len(attacks) or any(type(r) is not int or not 1 <= r <= arena["extent"] * 2 for r in yaya_ranges):
    raise ValueError("鸦鸦的每项动作距离必须是场地宽度以内的正整数")
for action, (attack, allowed) in enumerate(zip(attacks, allowed_followups), 1):
    if type(attack["next"]) is not int or attack["next"] < 0 or attack["next"] & ~allowed:
        raise ValueError(f"第 {action} 个决斗动作包含禁止的后继请求")

# 三组偏移由同一次打包得到。原生用它们索引，托管用席位距离下标覆盖选角配置。
attack_offsets = []
chain_offsets = []
white_range_offsets = []


def append_attack(attack):
    """保存五字动作区和实际下标，第二字是该席的横向距离。"""
    attack_offsets.append(len(words))
    words.extend(attack[k] for k in ("damage", "range", "hitFrame", "duration", "cost"))


def append_chain(attack):
    """保存取消年龄、受击硬直、前移和后继请求位。"""
    chain_offsets.append(len(words))
    words.extend(attack[k] for k in ("cancelFrame", "stun", "advance", "next"))


def append_white_range(distance):
    """白方距离字仍在该动作的席位专属区，保留自身的物理下标。"""
    white_range_offsets.append(len(words))
    words.append(distance)


# v10 布局固定有六个实际动作，v11 继续用同一组槽与字段位置。
legacy_action_count = 6
# 先写传统协议靠前的三个动作。
for attack in attacks[:3]:
    append_attack(attack)
# 按既有协议留出跳跃三字区，后面招式从下一字继续。
words += [jump[k] for k in ("speed", "gravity", "hitHeight")]
# 追加技能二和两段普攻派生动作。
for attack in attacks[3:legacy_action_count]:
    append_attack(attack)
# 原有连段区和白方距离位置保持固定，新增请求位照样填入本动作的后继掩码。
for attack in attacks[:legacy_action_count]:
    append_chain(attack)
for distance in yaya_ranges[:legacy_action_count]:
    append_white_range(distance)
if len(words) != 72:
    raise ValueError("v11 的旧动作区必须占 72 字")
# 每个新动作使用紧凑十字块，先五项招式、再四项连段、最后白方距离。
for attack, distance in zip(attacks[legacy_action_count:], yaya_ranges[legacy_action_count:]):
    append_attack(attack)
    append_chain(attack)
    append_white_range(distance)
# 编码前统一确认配置字都是原生可接受的非负有界整数。
if len(words) != 92 or any(type(x) is not int or not 0 <= x <= 100000 for x in words):
    raise ValueError("v11 决斗配置需要 92 个非负整数规则字")
# 生成每个招式的 C# 时长分支，槽号从 1 开始。
duration_cases = "\n".join(f'                {slot} => {attack["duration"]},'
                            for slot, attack in enumerate(attacks, 1))
# 用相同顺序生成各招的命中年龄分支。
hit_cases = "\n".join(f'                {slot} => {attack["hitFrame"]},'
                       for slot, attack in enumerate(attacks, 1))
# 按实际动作号生成客户端可读的能量和取消年龄。
cost_cases = "\n".join(f'                {slot} => {attack["cost"]},'
                        for slot, attack in enumerate(attacks, 1))
cancel_cases = "\n".join(f'                {slot} => {attack["cancelFrame"]},'
                          for slot, attack in enumerate(attacks, 1))
# 配对共用招式和白方距离，生成托管端按角色取范围的分支。
range_cases = "\n".join(
    f'                {slot} => {yaya_range},' if yaya_range == attack["range"] else
    f'                {slot} => yaya ? {yaya_range} : {attack["range"]},'
    for slot, (attack, yaya_range) in enumerate(zip(attacks, yaya_ranges), 1)
)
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
target.write_text(f"""// 由 RevGameCore/Config/GenerateDuelConfig.py 生成，请编辑 {rules_file} 后重新生成。
namespace RevGame.Pvp.Duel
{{
    // 两端共用的生成配置。策划改 JSON 后重新生成，并让客户端和服务端一起使用新指纹。
    public static class DuelConfig
    {{
        // 原生 FIFO 协议版本，同时纳入联机决斗指纹。
        internal const int CoreProtocol = {protocol};
        // 可从输入字读取的最大请求槽。它与实际动作的编号上限独立。
        public const int MaxRequestSlot = {max_request_slot};
        // 实际动作编号最大值，包含只能通过原生派生的动作。
        public const int ActionCount = {len(attacks)};
        // 刚开局的地面席位可申请四个普通槽和挑羽。
        internal const int GroundedNeutralOptions = {grounded_neutral_options};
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
{range_cases}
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
        // 按实际动作号查询起手所需的能量，未知编号返回零。
        public static int ActionCost(int action)
        {{
            return action switch
            {{
{cost_cases}
                _ => 0
            }};
        }}
        // 按实际动作号查询开始接受取消的年龄。大于招式时长表示不可取消。
        public static int ActionCancelFrame(int action)
        {{
            return action switch
            {{
{cancel_cases}
                _ => 0
            }};
        }}
        // 两席握手比较的 31 位规则指纹。
        public const int Fingerprint = {fingerprint & 0x7fffffff};
        // 每局构造一份配置包内容，调用方可按小端协议写入本端实例。
        public static int[] CreateCoreWords(bool firstYaya = false, bool secondYaya = true)
        {{
            int[] result = {{ {", ".join(map(str, words))} }};
            // 从同一组生成偏移覆盖两席距离。首段与追加招式的物理布局不同。
{chr(10).join(f"            result[{offset + 1}] = ActionRange(firstYaya, {i});" for i, offset in enumerate(attack_offsets, 1))}
{chr(10).join(f"            result[{offset}] = ActionRange(secondYaya, {i});" for i, offset in enumerate(white_range_offsets, 1))}
            return result;
        }}
    }}
}}
""", encoding="utf-8", newline="\n")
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
    // 线格式允许的请求槽上限，与实际动作号分开。
    constexpr int MaxActionInput = {max_request_slot};
    // 含派生技能在内的实际动作数量，与配置偏移表同长。
    constexpr int ActionCount = {len(attacks)};
    // 规则允许的地面起手选择，空中由原生屏蔽挑羽。
    constexpr int GroundedNeutralOptions = {grounded_neutral_options};
    // 鸦袭命中后保留的逻辑帧数。
    constexpr int RavenMarkFrames = {mark["frames"]};
    // 每次掠羽最多结算一次额外伤害。
    constexpr int RavenBonus = {mark["bonus"]};
    // 每个逻辑帧对应的真实毫秒数，开局配置须与这个固定步长一致。
    constexpr int FrameMilliseconds = {arena["frameMilliseconds"]};
    // 按动作号减一读取该招五字基础区的下标。
    inline constexpr std::array<int, ActionCount> DuelAttackOffsets{{ {", ".join(map(str, attack_offsets))} }};
    // 按动作号减一读取该招四字取消区的下标。
    inline constexpr std::array<int, ActionCount> DuelChainOffsets{{ {", ".join(map(str, chain_offsets))} }};
    // 按动作号减一读取白方命中距离的专有下标。
    inline constexpr std::array<int, ActionCount> DuelWhiteRangeOffsets{{ {", ".join(map(str, white_range_offsets))} }};
    // 每个动作可以声明的后继请求位。开局据此拒绝非法路由。
    inline constexpr std::array<int32_t, ActionCount> DuelAllowedFollowups{{ {", ".join(map(str, allowed_followups))} }};
    // 原生回归与托管开局包共用的规则字，防止测试继续使用旧招式布局。
    inline constexpr std::array<int32_t, {len(words)}> DefaultDuelSettings{{ {", ".join(map(str, words))} }};
}}
""", encoding="utf-8", newline="\n")
