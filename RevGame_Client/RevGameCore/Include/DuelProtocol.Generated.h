// 由 Config/GenerateDuelConfig.py 生成。
#pragma once
#include <array>
#include <cstdint>

namespace RevGameCore
{
    // 开局和整帧包的协议版本。接入方按此校验，旧布局不会进入世界。
    constexpr int WireVersion = 11;
    // 线格式允许的请求槽上限，与实际动作号分开。
    constexpr int MaxActionInput = 6;
    // 含派生技能在内的实际动作数量，与配置偏移表同长。
    constexpr int ActionCount = 8;
    // 规则允许的地面起手选择，空中由原生屏蔽挑羽。
    constexpr int GroundedNeutralOptions = 47;
    // 鸦袭命中后保留的逻辑帧数。
    constexpr int RavenMarkFrames = 60;
    // 每次掠羽最多结算一次额外伤害。
    constexpr int RavenBonus = 10;
    // 每个逻辑帧对应的真实毫秒数，开局配置须与这个固定步长一致。
    constexpr int FrameMilliseconds = 50;
    // 按动作号减一读取该招五字基础区的下标。
    inline constexpr std::array<int, ActionCount> DuelAttackOffsets{ 9, 14, 19, 27, 32, 37, 72, 82 };
    // 按动作号减一读取该招四字取消区的下标。
    inline constexpr std::array<int, ActionCount> DuelChainOffsets{ 42, 46, 50, 54, 58, 62, 77, 87 };
    // 按动作号减一读取白方命中距离的专有下标。
    inline constexpr std::array<int, ActionCount> DuelWhiteRangeOffsets{ 66, 67, 68, 69, 70, 71, 81, 91 };
    // 每个动作可以声明的后继请求位。开局据此拒绝非法路由。
    inline constexpr std::array<int32_t, ActionCount> DuelAllowedFollowups{ 15, 12, 0, 6, 31, 46, 8, 4 };
    // 原生回归与托管开局包共用的规则字，防止测试继续使用旧招式布局。
    inline constexpr std::array<int32_t, 92> DefaultDuelSettings{ 300, 4500, 140, 0, 1700, 100, 1, 12, 50, 9, 1568, 3, 8, 0, 15, 2520, 4, 12, 16, 32, 3360, 7, 20, 55, 540, 68, 480, 18, 2016, 5, 14, 20, 10, 1680, 3, 8, 0, 13, 1859, 4, 11, 0, 4, 8, 0, 15, 5, 12, 420, 12, 21, 16, 210, 0, 6, 13, 100, 6, 4, 9, 110, 31, 5, 11, 150, 46, 1523, 2856, 3528, 2296, 1635, 1770, 11, 1350, 3, 10, 0, 4, 9, 60, 8, 1350, 17, 1850, 3, 14, 20, 5, 11, 100, 4, 1850 };
}
