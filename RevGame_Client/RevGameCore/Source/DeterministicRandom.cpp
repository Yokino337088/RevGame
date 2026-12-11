#include "DeterministicRandom.h"

namespace RevGameCore
{
    namespace
    {
        // 先按固定步长推进种子，再混合成一个状态字。构造函数连续调用两次，得到两个初始字。
        uint64_t SplitMix64(uint64_t& seed)
        {
            // 先把种子推进一个固定步长。再次调用会使用推进后的种子。
            seed += 0x9E3779B97F4A7C15ULL;
            // 用工作副本做位混合，使调用者留下的是步进序列状态。
            uint64_t mixed = seed;
            // 第一轮把高位折入低位，再乘以 SplitMix64 规定的常数。
            mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9ULL;
            // 用第二组移位与乘法继续打散相近种子的位模式。
            mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBULL;
            // 最后再折入一次高位，得到这个 64 位初始状态字。
            return mixed ^ (mixed >> 31);
        }
    }

    // 两次调用依次推进同一个局部种子，生成完整的双字初始状态。
    DeterministicRandom::DeterministicRandom(uint64_t seed) : State0(SplitMix64(seed)), State1(SplitMix64(seed))
    {
    }

    // 用旧双字计算新状态与输出。移位和加法都在无符号类型内执行。
    uint64_t DeterministicRandom::NextUInt64()
    {
        // 留住原来的第一个状态字作为工作值，下面会覆盖成员。
        uint64_t first = State0;
        // 留住原来的第二个状态字，状态推进和输出都需要它。
        const uint64_t second = State1;
        // 把旧的第二个状态字挪到第一位。
        State0 = second;
        // 左移后异或，把旧第一个字的低位混入高位。
        first ^= first << 23;
        // 按 xorshift128+ 的固定移位组合两份旧状态，写回新的第二个字。
        State1 = first ^ (first >> 17) ^ second ^ (second >> 26);
        // 用无符号加法把新字和旧第二个字合成抽样结果。
        return State1 + second;
    }

    // 在 [0, bound) 均匀抽样。没有合法范围时直接返回且不消耗随机序列。
    uint32_t DeterministicRandom::NextBelow(uint32_t bound)
    {
        // 空范围没有合法取值，也不应改变后续抽样顺序。
        if (bound == 0)
        {
            // 用约定的 0 表示空范围。
            return 0;
        }
        // 去掉使 2^32 个输入无法平均分桶的最小区间，剩余输入可等概率取余。
        const uint32_t threshold = (uint32_t{0} - bound) % bound;
        // 暂存每次试抽的高 32 位，直到进入可平均分配的区间。
        uint32_t value;
        // 至少抽一次；抽到有偏的前缀时会继续试抽。
        do
        {
            // 取下一次抽样的高 32 位作为候选值。它可以覆盖整个 uint32 范围。
            value = static_cast<uint32_t>(NextUInt64() >> 32);
            // 小于阈值就丢掉这次候选，已消耗的随机状态不回退。
        } while (value < threshold);
        // 对剩余的均匀区间取余得到 [0, bound) 内的值。
        return value % bound;
    }

    // 以固定顺序复制状态，不改变下一次抽样值。
    std::array<uint64_t, 2> DeterministicRandom::StateWords() const
    {
        // 按检查点约定复制前、后状态字，源对象不会被推进。
        return {State0, State1};
    }

    // 全零状态会永久卡在零，因此先拒绝再提交两个字，失败时保留旧状态。
    bool DeterministicRandom::RestoreState(const std::array<uint64_t, 2>& words)
    {
        // 数组两个字全为零才是无效状态，或运算可一次判定。
        if ((words[0] | words[1]) == 0)
        {
            // 拒绝后两个成员都仍是原来的值。
            return false;
        }
        // 先写检查点里排序第一的状态字。
        State0 = words[0];
        // 再写第二个状态字，恢复后下一抽样会一起读取。
        State1 = words[1];
        // 两个字都已替换，向调用方报告成功。
        return true;
    }
}
