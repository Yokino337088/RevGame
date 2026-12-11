#pragma once

#include <cstddef>
#include <cstdint>

namespace RevGameCore
{
    // FNV-1a 的 32 位初始值。帧指纹和检查点校验各自从同一个初值开始。
    constexpr uint32_t Fnv1aOffsetBasis = 0x811c9dc5u;
    // FNV-1a 的固定乘数，改变它会改变所有帧和检查点的校验结果。
    constexpr uint32_t Fnv1aPrime = 0x01000193u;

    // FNV-1a 每次只混入一个字节，乘法按无符号 32 位回绕。
    constexpr uint32_t Fnv1aByte(uint32_t hash, uint8_t value)
    {
        // 先异或输入字节，再乘固定常数，32 位溢出按无符号回绕。
        return (hash ^ value) * Fnv1aPrime;
    }

    // 将逻辑字段按小端字节依次混入，与 CPU 大小端和结构体布局无关。
    constexpr uint32_t Fnv1aWord(uint32_t hash, uint32_t value)
    {
        // 依次右移 0、8、16、24 位，按小端顺序选取四个字节。
        for (int shift = 0; shift < 32; shift += 8)
        {
            // 截出这一步最低八位，把它混入前一步的哈希。
            hash = Fnv1aByte(hash, static_cast<uint8_t>(value >> shift));
        }
        // 四个字节混合完毕，调用方可接着加入其他字段。
        return hash;
    }

    // 64 位种子和随机状态先混低字，再混高字，保留全部位。
    constexpr uint32_t Fnv1aDoubleWord(uint32_t hash, uint64_t value)
    {
        // 转成 32 位保留低半字，先混入这四个字节。
        hash = Fnv1aWord(hash, static_cast<uint32_t>(value));
        // 右移 32 位取高半字，再混入剩余四个字节。
        return Fnv1aWord(hash, static_cast<uint32_t>(value >> 32));
    }

    // 检查点本身已经是小端字节流，可以直接逐字节校验。
    constexpr uint32_t Fnv1aBytes(const uint8_t* data, std::size_t length)
    {
        // 从标准初值开始计算这段字节自己的校验值。
        uint32_t hash = Fnv1aOffsetBasis;
        // 按字节地址递增读取，length 由调用方保证不超过实际缓冲。
        for (std::size_t i = 0; i < length; ++i)
        {
            // 每读一个字节就更新累积值，保持序列的原有顺序。
            hash = Fnv1aByte(hash, data[i]);
        }
        // 返回整段的校验值；长度为 0 时返回初值。
        return hash;
    }
}
