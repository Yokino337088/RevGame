#pragma once

#include "DeterministicRandom.h"
#include "DuelTypes.h"

namespace RevGameCore
{
    // 黑方输入字的位 6（从 0 数）用作整帧免伤。低六位仍保存黑方意图。
    constexpr int32_t NoDamageFrameBit = 1 << 6;

    // 持有一局确定性规则和角色状态，生命周期由原生桥接实例管理。
    class DuelWorld
    {
    public:
        // 单席检查点包含八项运动和技能字段，以及四项连招状态和鸦印倒计时。
        static constexpr int32_t FighterWords = 13;
        // 固定长度的完整原生状态，独立于表现快照。
        // 头部七个字、配置、两席角色、四个随机状态字和一个尾部校验字，每个字四字节。
        static constexpr int32_t CheckpointBytes = (7 + ConfigWords + 2 * FighterWords + 4 + 1) * 4;

        // 初始化两席并复制配置。配置非法或实例已开局时返回 false。
        bool Start(const Settings& settings, uint64_t seed);
        // 入参是同一权威帧两席已封口的输入；0 表示该席无动作。
        // 只执行下一连续帧并填充输出；校验失败时不改世界。
        bool Advance(int32_t frame, int32_t first, int32_t second, Snapshot& snapshot);

        // 只读导出已经执行完的帧。调用方负责确认 FIFO 无待处理帧，并提供 CheckpointBytes 字节。
        void SaveCheckpoint(uint8_t* data) const;
        // 在原配置和初始种子下校验、重建并替换世界。失败不改当前状态或表现基线。
        bool RestoreCheckpoint(const uint8_t* data, Snapshot& baseline);

    private:
        // 开局配置是否已通过校验。未开局不允许步进。
        bool Valid = false;
        // 本局经校验的配置副本，运行期间保持固定。
        Settings Config{};
        // 黑方在索引 0，白方在索引 1，和线上封帧顺序一致。
        DuelFighters Fighters{};
        // 由开局包的种子初始化。本局独占，当前固定招式规则不抽样。
        DeterministicRandom Random;
        // 用于识别检查点归属。恢复时同时核对固定配置，不允许覆盖当前对局身份。
        uint64_t InitialSeed = 0;
        // 最后执行的逻辑帧号。0 为初始状态，不等于宿主已提交上界。
        int32_t Frame = 0;
        // 0 继续、1/2 对应胜者座位、3 平局。
        int32_t Result = 0;

        // 按固定阶段推进跳跃、招式时钟、水平移动及新招式。
        void MoveAndStart(Fighter& fighter, int32_t input);
        // 根据本帧结算后的状态计算下一帧允许接纳的玩家输入槽。
        int32_t ActionOptions(const Fighter& fighter) const;
        // 按协议顺序复制世界快照，并计算原生状态指纹。
        void Produce(Snapshot& snapshot) const;
    };
}
