#pragma once

#include <cstdint>

namespace RevGameCore
{
    // 战斗坐标以千分格存储。配置和 FIFO 用原始整数，只有内核做定点运算。
    class FixedPoint
    {
      public:
        // 1000 个原始单位等于 1 格，与现有决斗配置和显示协议一致。
        static constexpr int32_t Scale = 1000;

        // 默认零，用于地面、空位移和初始速度。
        constexpr FixedPoint() = default;

        // 原始值已包含小数刻度，直接载入，不做缩放或浮点转换。
        static constexpr FixedPoint FromRaw(int32_t raw)
        {
            // 参数已经是原始千分格，交给私有构造函数直接保存。
            return FixedPoint(raw);
        }

        // 从整数格转换。超出可表示范围时停在有符号边界。
        static FixedPoint FromInt(int32_t value);

        // 导出原始千分格，供快照和状态指纹读取。
        constexpr int32_t RawValue() const
        {
            // 返回值和输入使用相同的千分格单位，不做整数格取整。
            return Raw;
        }

        // 两个相同刻度的数相加。中间值扩为 64 位，最后饱和到原始值的范围。
        FixedPoint operator+(FixedPoint other) const;
        // 两个相同刻度的数相减，负差值保留方向。
        FixedPoint operator-(FixedPoint other) const;
        // 乘积除回一次刻度，按语言整数除法向零截断。
        FixedPoint operator*(FixedPoint other) const;

        // 绝对值也经过饱和，避免对最小有符号整数直接取负。
        FixedPoint Abs() const;

        // 相同刻度可直接比较原始整数的大小。
        constexpr bool operator<(FixedPoint other) const
        {
            // 同一刻度下原始整数的顺序就是坐标的顺序。
            return Raw < other.Raw;
        }

        // 用于含边界的距离、场地范围等判定。
        constexpr bool operator<=(FixedPoint other) const
        {
            // 保留等号，使恰好达到攻击半径或场地边界时仍满足条件。
            return Raw <= other.Raw;
        }

        // 定点比较不需要浮点容差，相同原始值就是同一坐标。
        constexpr bool operator==(FixedPoint other) const
        {
            // 只有两个千分格整数完全相同，才判为同一点。
            return Raw == other.Raw;
        }

      private:
        // 唯一存储的数值，负数表示左侧位置或向下速度。
        int32_t Raw = 0;

        // 只由受控的工厂入口构造，明确参数已经是千分格。
        explicit constexpr FixedPoint(int32_t raw) : Raw(raw)
        {
        }

        // 窄化前统一检查范围，避免编译器自行定义有符号窄化结果。
        static FixedPoint FromWide(int64_t value);
    };
}
