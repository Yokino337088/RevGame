// 由 Config/GenerateDuelConfig.py 生成。
#pragma once
#include <array>
#include <cstdint>

namespace RevGameCore
{
    // 开局和整帧包的协议版本。接入方按此校验，旧布局不会进入世界。
    constexpr int WireVersion = 10;
    // 鸦袭命中后保留的逻辑帧数。
    constexpr int RavenMarkFrames = 60;
    // 每次掠羽最多结算一次额外伤害。
    constexpr int RavenBonus = 10;
    // 每个逻辑帧对应的真实毫秒数，开局配置须与这个固定步长一致。
    constexpr int FrameMilliseconds = 50;
    // 白方六项距离从这里开始。默认用鸦鸦数据，宿主开局时按该席所选角色填值。
    constexpr int YayaRangeOffset = 66;
    // 原生回归与托管开局包共用的规则字，防止测试继续使用旧招式布局。
    inline constexpr std::array<int32_t, 72> DefaultDuelSettings{ 300, 4500, 140, 0, 1700, 100, 1, 12, 50, 9, 1568, 3, 8, 0, 15, 2520, 4, 12, 16, 32, 3360, 7, 20, 55, 540, 68, 480, 18, 2016, 5, 14, 20, 10, 1680, 3, 8, 0, 13, 1859, 4, 11, 0, 4, 8, 0, 15, 5, 12, 420, 12, 21, 16, 210, 0, 6, 13, 100, 6, 4, 9, 110, 15, 5, 11, 150, 14, 1523, 2856, 3528, 2296, 1635, 1770 };
}
