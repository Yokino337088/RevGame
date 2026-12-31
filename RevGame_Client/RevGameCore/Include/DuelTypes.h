#pragma once

#include "FixedPoint.h"
#include "DuelProtocol.Generated.h"
#include <array>
#include <cstddef>
#include <cstdint>

namespace RevGameCore
{
    // 席位是固定身份，也是存储下标。所有战斗阶段以相同的黑、白顺序遍历。
    enum Seat : std::size_t
    {
        // 黑方角色数组下标为 0，在完整帧中先于白方编码为独立输入字。
        Black = 0,
        // 白方角色数组下标为 1，在完整帧中后于黑方编码为独立输入字。
        White = 1
    };

    // 当前决斗仅有两席，用固定数组表达顺序，无需排序或依赖哈希桶顺序。
    constexpr std::array<Seat, 2> SeatOrder{Black, White};

    // 开局配置的大小随生成的规则字数组确定，FIFO 和检查点共用这一长度。
    constexpr int ConfigWords = static_cast<int>(DefaultDuelSettings.size());
    // 单条表现输出字数。恢复格式另有隐藏状态，字数和快照不同。
    constexpr int SnapshotWords = 27;
    // 宿主开局包中按固定下标排列的规则整数，运行期间不变。
    using Settings = std::array<int32_t, ConfigWords>;
    // 原生输出给宿主的值副本，跨 ABI 逐个整数写小端字节。
    using Snapshot = std::array<int32_t, SnapshotWords>;

    // 六位意图分别携带方向、动作请求和跳跃。普攻派生动作 5/6 只能由内核从槽 1 选出。
    constexpr int InputMask = 63;
    // 单席输入的跳跃位。
    constexpr int JumpInput = 32;
    // 普攻请求，用于区分空挥后仍能使用的唯一取消位。
    constexpr int JabRequest = 1;
    // 鸦袭请求，在同一连段内与挑羽共享一次选择机会。
    constexpr int RavenRequest = 2;
    // 掠羽请求，已用状态继续单独保留。
    constexpr int SweepRequest = 4;
    // 沉踢请求，只能接在已命中的普攻二段后。
    constexpr int LowKickRequest = 5;
    // 挑羽请求，可独立起手或接在已命中的普攻三段后。
    constexpr int RisingFeatherRequest = 6;
    // 派生二段踢的实际动作号。
    constexpr int SecondJabAction = 5;
    // 派生旋踢的实际动作号。
    constexpr int ThirdJabAction = 6;
    // 沉踢的实际动作号，与请求槽 5 不同。
    constexpr int LowKickAction = 7;
    // 挑羽的实际动作号，与请求槽 6 不同。
    constexpr int RisingFeatherAction = 8;

    // 将已核对范围的请求槽转换为可用招式或已用技能的标记位。
    constexpr int RequestBit(int request)
    {
        return 1 << (request - 1);
    }

    // 已用状态只存两种技能组的原始位，挑羽沿用鸦袭位。
    constexpr int UsedSkillsMask = RequestBit(RavenRequest) | RequestBit(SweepRequest);
    // 八个动作分布在多条互斥路线，任意连续取消路线最多命中六次。
    constexpr int MaxComboHits = 6;

    // 解析方向后的三位招式槽。0 表示只移动或跳跃。
    constexpr int ActionInput(int input)
    {
        // 跳过方向的两个低位，再取三位招式编号，排除跳跃位的影响。
        return (input >> 2) & 7;
    }

    // 拒绝冲突方向和保留请求槽 7。实际起手条件由原生世界检查。
    constexpr bool ValidSeatInput(int input)
    {
        // 先限制到六位，方向不能同时为左和右，招式不能超出玩家输入槽。
        return input >= 0 && input <= InputMask && (input & 3) != 3 && ActionInput(input) <= MaxActionInput;
    }

    // 用经过校验的动作号找五字区，依次为伤害、距离、命中年龄、总时长和耗能。
    constexpr int AttackOffset(int action)
    {
        // 追加招式与原有动作的物理布局不同，使用生成器给出的真实下标。
        return DuelAttackOffsets[action - 1];
    }

    // 黑方用招式表中的距离槽，白方用包尾的独立距离块。宿主在开局时按各席所选角色填值。
    constexpr int HitRangeOffset(Seat seat, int action)
    {
        // 黑方用招式块的第二字，白方使用逐招生成的独立范围下标。
        return seat == Black ? AttackOffset(action) + 1 : DuelWhiteRangeOffsets[action - 1];
    }

    // 用经过校验的动作号找四字区，依次存取消年龄、受击硬直、前冲和后继槽掩码。
    constexpr int ChainOffset(int action)
    {
        return DuelChainOffsets[action - 1];
    }

    // 不限时使用 0。运行和检查点验收共用判定，避免同一帧在恢复时被误当作超时终局。
    constexpr bool ReachedTimeLimit(const Settings& config, int32_t frame)
    {
        // 先确认配置真的有限时，再判断当前帧是否达到上限。
        return config[3] > 0 && frame >= config[3];
    }

    // 由一局原生世界持有的单席权威状态。
    struct Fighter
    {
        // 横向位置，单位千分格。场地中心为 0，左负右正。
        FixedPoint X;
        // 生命值使用整数点数，除初始化外统一经伤害模块提交。
        int32_t Hp = 0;
        // 可用于出招的能量，单位为整数点。
        int32_t Energy = 0;
        // 0 空闲，1 至 8 表示真实执行的动作，包括派生段和新动作。
        int32_t Action = 0;
        // 招式已经推进的逻辑帧数。
        int32_t Age = 0;
        // 1 向右，-1 向左；同坐标时保留上帧方向。
        int32_t Facing = 1;
        // 离地高度，单位千分格。落地时归零，不允许为负。
        FixedPoint Y;
        // 垂直速度用每逻辑帧的千分格表示，负值朝下，落地时归零。
        FixedPoint VerticalSpeed;
        // 仍需跳过的输入帧数。受击后继续推进空中物理。
        int32_t Stun = 0;
        // 当前动作是否实际命中。技能提前取消需要命中，普攻续段可按配置空挥接续。
        bool Landed = false;
        // 当前连段已启动的技能组掩码。鸦袭与挑羽共享槽 2 的位。
        int32_t UsedSkills = 0;
        // 当前连段已确认命中次数，供 HUD 与原生检查点读取。
        int32_t ComboHits = 0;
        // 本席身上的鸦印剩余帧数；零表示未标记。
        int32_t Mark = 0;
    };

    // 一局的两席原生状态，所有阶段遍历同一席位顺序。
    using DuelFighters = std::array<Fighter, SeatOrder.size()>;
    // 下标是发出命中的一席，值为原始命中伤害，免伤时仍保留给表现层。
    using DuelHits = std::array<int32_t, SeatOrder.size()>;

    // 决斗只有两席，对手身份由席位唯一决定。
    constexpr Seat Opponent(Seat seat)
    {
        // 黑白是唯二有效席位，返回与参数相反的那一席。
        return seat == Black ? White : Black;
    }
}
