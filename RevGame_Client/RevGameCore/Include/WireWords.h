#pragma once

#include <cstdint>
#include <limits>

namespace RevGameCore
{
    // 明确逐字节读写小端整数。FIFO 和检查点共用这一规则，不依赖结构体填充或对齐。
    inline uint32_t ReadWord(const uint8_t* data)
    {
        // 先把每字节扩为无符号 32 位，再移到它在小端整数中的位置并合并。
        return uint32_t(data[0]) | (uint32_t(data[1]) << 8) | (uint32_t(data[2]) << 16) | (uint32_t(data[3]) << 24);
    }

    // C++17 无符号超范围转有符号由实现决定。先在 64 位内还原二补码，再做有界转换。
    inline int32_t ReadSignedWord(const uint8_t* data)
    {
        // 先读位模式，以无符号整数保留最高位。
        const uint32_t bits = ReadWord(data);
        // 最高位为 0 时数值不变，最高位为 1 时减去 2³² 还原负数。
        const int64_t value = bits <= uint32_t(std::numeric_limits<int32_t>::max())
                                  ? static_cast<int64_t>(bits)
                                  : static_cast<int64_t>(bits) - (int64_t{1} << 32);
        // 还原后的值已能用 int32 表示，最后才缩窄类型。
        return static_cast<int32_t>(value);
    }

    // 每次写低八位再右移。调用方提供至少四字节，写入顺序在大小端机器上保持一致。
    inline void WriteWord(uint8_t* data, uint32_t value)
    {
        // 一个协议字由连续四个字节组成，从低到高逐个写入。
        for (int i = 0; i < 4; ++i)
        {
            // 右移到当前字节后截出低八位，再写到对应位置，供接收端按相同的字节下标读取。
            data[i] = static_cast<uint8_t>(value >> (i * 8));
        }
    }
}
