#include "DuelWorld.h"
#include "DuelProtocol.Generated.h"
#include "Fnv1a.h"
#include "WireWords.h"

namespace RevGameCore
{
    namespace
    {
        // 小端文件标记 RGCP，用于区分检查点、整帧包和录像文件。
        constexpr uint32_t CheckpointMagic = 0x50434752u;
        // v11 扩展了开局配置区，单席状态维持 13 字。独立保存检查点布局号。
        constexpr uint32_t CheckpointSchema = 4;
        // 配置从字节 28 开始，之前依次是文件标记、格式版本、协议版本、帧号、胜负和两字种子。
        constexpr int ConfigOffset = 7 * 4;
        // 单席状态的字节数，包括普通快照未输出的垂直速度。
        constexpr int FighterBytes = DuelWorld::FighterWords * 4;
        // 第一席起点，紧跟完整配置包。
        constexpr int FightersOffset = ConfigOffset + ConfigWords * 4;
        // 随机源起点，紧跟黑白两席，不依赖 C++ 结构体内存排版。
        constexpr int RandomOffset = FightersOffset + static_cast<int>(SeatOrder.size()) * FighterBytes;
        // 尾部校验字，前面恰好有两个 64 位随机状态字。
        constexpr int ChecksumOffset = RandomOffset + 16;
        // 编译时核对末尾校验字的终点，改布局时必须同步调整总长。
        static_assert(ChecksumOffset + 4 == DuelWorld::CheckpointBytes);

        // 64 位值拆成两个小端字，不读写平台结构体布局。
        void WriteDoubleWord(uint8_t* data, uint64_t value)
        {
            // 写最低 32 位，占用缓冲区前四字节。
            WriteWord(data, static_cast<uint32_t>(value));
            // 右移取最高 32 位，接在低字后面。
            WriteWord(data + 4, static_cast<uint32_t>(value >> 32));
        }

        // 先读低 32 位，再将高字左移拼接，宿主必须保证有足够字节。
        uint64_t ReadDoubleWord(const uint8_t* data)
        {
            // 先把高字扩成 64 位再左移，避免在 32 位里移位丢数据。
            return ReadWord(data) | (static_cast<uint64_t>(ReadWord(data + 4)) << 32);
        }

        // 校验序列化字节，检测传输或保存中的损坏。权限校验仍由持有权威检查点的宿主负责。
        uint32_t Checksum(const uint8_t* data)
        {
            // 只计算尾部校验字之前的内容，保存和恢复使用同一个范围。
            return Fnv1aBytes(data, ChecksumOffset);
        }

        // 八项原运动和技能状态后追加五项连招状态。恢复后可在同一帧判断后续取消。
        void WriteFighter(uint8_t* data, const Fighter& fighter)
        {
            // 先按文件协议排成定长整数数组。这里的顺序与下面的 ReadFighter 成对维护。
            const std::array<int32_t, DuelWorld::FighterWords> values{
                // 写横坐标、血量、能量和动作号，坐标以原始整数表示。
                fighter.X.RawValue(), fighter.Hp,     fighter.Energy,       fighter.Action,
                // 接着写动作年龄、朝向、高度和垂直速度，后两项保留完整跳跃状态。
                fighter.Age,          fighter.Facing, fighter.Y.RawValue(), fighter.VerticalSpeed.RawValue(),
                // 最后写硬直和连段状态，布尔值编码为 0 或 1。
                fighter.Stun, fighter.Landed ? 1 : 0, fighter.UsedSkills, fighter.ComboHits, fighter.Mark};
            // 按下标依次序列化固定的十三个字段。
            for (std::size_t i = 0; i < values.size(); ++i)
            {
                // 每个字段占四字节，有符号值保留原位模式。
                WriteWord(data + i * 4, static_cast<uint32_t>(values[i]));
            }
        }

        // 从固定下标解码一个临时角色。调用方验证合法性之后才替换当前世界。
        Fighter ReadFighter(const uint8_t* data)
        {
            // 第 0 字是横向位置，解出有符号的千分格。
            return Fighter{FixedPoint::FromRaw(ReadSignedWord(data)),
                           // 第 1 字是整数血量。
                           ReadSignedWord(data + 4),
                           // 第 2 字是整数能量。
                           ReadSignedWord(data + 8),
                           // 第 3 字是正在执行的动作编号。
                           ReadSignedWord(data + 12),
                           // 第 4 字是该动作已经走过的帧数。
                           ReadSignedWord(data + 16),
                           // 第 5 字是带正负号的朝向。
                           ReadSignedWord(data + 20),
                           // 第 6 字是离地高度，单位为千分格。
                           FixedPoint::FromRaw(ReadSignedWord(data + 24)),
                           // 第 7 字是垂直速度，单位为每帧千分格。
                           FixedPoint::FromRaw(ReadSignedWord(data + 28)),
                           // 第 8 字是尚未消耗的硬直帧数。
                           ReadSignedWord(data + 32),
                           // 第 9 字是本招是否命中；调用方另外拒绝大于 1 的非法编码。
                           ReadWord(data + 36) == 1,
                           // 第 10 字是本连段已用的技能掩码。
                           ReadSignedWord(data + 40),
                           // 第 11 字是已经确认的连击数。
                           ReadSignedWord(data + 44),
                           // 第 12 字记录受击者的鸦印，恢复后按剩余帧继续。
                           ReadSignedWord(data + 48)};
        }

        // 原生跳跃逐帧先移动再减重力。由速度反求已经走了几步，再核对高度是否可能。
        bool ValidJump(const Fighter& fighter, const Settings& config, int32_t frame)
        {
            // 用千分格整数读出存档高度。
            const int32_t height = fighter.Y.RawValue();
            // 速度保持有符号，负数表示朝地面下落。
            const int32_t velocity = fighter.VerticalSpeed.RawValue();
            // 从本局规则读起跳的初始每帧位移。
            const int32_t launch = config[24];
            // 同一规则给出每步减少的速度，已在开局保证为正。
            const int32_t gravity = config[25];
            // 零高度表示在地面，按落地逻辑检查。
            if (height == 0)
            {
                // 有高度时才可继续积分；地面检查点的速度必须已归零。
                return velocity == 0;
            }
            // 排除负高度，以及不可能出现在离地状态中的速度区间。
            if (height < 0 || velocity > launch - gravity || velocity < -launch - gravity)
            {
                // 先拒绝明显越界的输入，下面才对速度做差。
                return false;
            }
            // 初速与当前速度的差对应累积扣掉的重力。
            const int32_t difference = launch - velocity;
            // 反推出已执行的跳跃步数，扩为 64 位给后面的等差数列计算留空间。
            const int64_t steps = difference / gravity;
            // 速度每步减去一次重力，所以差值必须能整除。高度是前 steps 次速度的等差数列和。
            return difference % gravity == 0 && steps <= frame &&
                   height == steps * (2 * launch - (steps - 1) * gravity) / 2;
        }

        // 在临时对象里核对数值和招式边界，防止非法状态进入下一帧的数组下标或算术。
        bool ValidFighter(const Fighter& fighter, const Settings& config, Seat seat, int32_t frame)
        {
            // 横向位置用原始千分格检查是否仍在场地边界内。
            const int32_t x = fighter.X.RawValue();
            // 基础值都要落在规则允许区间。挑羽使用鸦袭的位，检查点仍只接受两组技能位。
            if (x < -config[1] || x > config[1] || fighter.Hp < 0 || fighter.Hp > config[0] || fighter.Energy < 0 ||
                fighter.Energy > config[5] || fighter.Action < 0 || fighter.Action > ActionCount || fighter.Age < 0 ||
                fighter.Stun < 0 || fighter.Stun > 60 || (fighter.UsedSkills & ~UsedSkillsMask) != 0 ||
                fighter.Mark < 0 || fighter.Mark > RavenMarkFrames || (frame == 0 && fighter.Mark != 0) ||
                fighter.ComboHits < 0 || fighter.ComboHits > MaxComboHits ||
                (fighter.Facing != 1 && fighter.Facing != -1) || !ValidJump(fighter, config, frame))
            {
                // 非法字段不进入后续状态推导，尤其不能用未校验的动作号索引配置。
                return false;
            }
            // 帧 0 没有消费过角色意图，因此必须匹配开局状态。
            if (frame == 0)
            {
                // 根据席位推导初始朝向，与开局函数使用相同约定。
                const int32_t facing = seat == Black ? 1 : -1;
                // 比对初始站位、满血和默认的动作、能量、硬直与连段记录。
                return x == -facing * config[4] && fighter.Facing == facing && fighter.Hp == config[0] &&
                       fighter.Energy == 0 && fighter.Action == 0 && fighter.Age == 0 && fighter.Stun == 0 &&
                       !fighter.Landed && fighter.UsedSkills == 0 && fighter.ComboHits == 0;
            }
            // 空闲状态没有活动招式，跳跃仍可以继续。
            if (fighter.Action == 0)
            {
                // 动作年龄、命中标记和连段历史应随空闲一起清零。
                return fighter.Age == 0 && !fighter.Landed && fighter.UsedSkills == 0 && fighter.ComboHits == 0;
            }
            // 现在动作号已校验为 1 到 8，可以安全定位生成的招式区。
            const int attack = AttackOffset(fighter.Action);
            // 两个新动作的起手与整个动作期间均保持贴地。挑羽起手时一定写入鸦袭组的已用位。
            const bool groundedBranch = fighter.Action == LowKickAction || fighter.Action == RisingFeatherAction;
            if ((groundedBranch && fighter.Y.RawValue() != 0) ||
                (fighter.Action == RisingFeatherAction && (fighter.UsedSkills & RequestBit(RavenRequest)) == 0))
            {
                return false;
            }
            // 活动招式不能同时处于硬直，且年龄必须在已执行帧数和该招总时长内。
            return fighter.Stun == 0 && fighter.Age < frame && fighter.Age <= config[attack + 3] &&
                // 只有达到招式命中年龄且确实记录过连击，才允许存档声称当前招已命中。
                (!fighter.Landed || (fighter.ComboHits > 0 && fighter.Age >= config[attack + 2]));
        }

        // 两席相等时保留前一帧的朝向。胜负必须符合当前血量与逻辑帧上限。
        bool ValidOutcome(const DuelFighters& fighters, const Settings& config, int32_t frame, int32_t result)
        {
            // 从暂存状态取出黑方作为左、右关系的比较基准。
            const auto& black = fighters[Black];
            // 同时取同一帧的白方，以两份最终状态校验跨席约定。
            const auto& white = fighters[White];
            // 双方朝向必须相反；坐标不同还要与各自所处的左右位置一致。
            if (black.Facing != -white.Facing ||
                (!(black.X == white.X) && black.Facing != (black.X < white.X ? 1 : -1)))
            {
                // 冲突的朝向说明该存档无法由正常步进得到。
                return false;
            }
            // 任一席血量归零或到达时限，才进入结算状态。
            const bool finished = black.Hp == 0 || white.Hp == 0 || ReachedTimeLimit(config, frame);
            // 使用与步进相同的剩余血量规则推导胜者，未结束为 0。
            const int32_t expected = !finished ? 0 : black.Hp == white.Hp ? 3 : black.Hp > white.Hp ? 1 : 2;
            // 只接受把这一帧胜负记录正确的检查点。
            return result == expected;
        }
    }

    // 写入执行完的帧及全部未来可变状态，读取随机字不会推进随机序列。
    void DuelWorld::SaveCheckpoint(uint8_t* data) const
    {
        // 首字写入 RGCP 文件标识，恢复时据此识别文件类型。
        WriteWord(data, CheckpointMagic);
        // 第二字记录检查点布局版本。
        WriteWord(data + 4, CheckpointSchema);
        // 第三字记录 FIFO 规则协议版本。
        WriteWord(data + 8, WireVersion);
        // 第四字写已执行的逻辑帧，不包含尚未执行的输入。
        WriteWord(data + 12, static_cast<uint32_t>(Frame));
        // 第五字写同一帧的胜负结果。
        WriteWord(data + 16, static_cast<uint32_t>(Result));
        // 从第 20 字节开始写初始种子的两个字，用于校验对局身份。
        WriteDoubleWord(data + 20, InitialSeed);
        // 规则按开局字序完整保存，恢复时逐项与当前对局比较。
        for (std::size_t i = 0; i < Config.size(); ++i)
        {
            // 把配置的第 i 字写到固定配置块内。
            WriteWord(data + ConfigOffset + i * 4, static_cast<uint32_t>(Config[i]));
        }
        // 按黑、白顺序写入每席完整状态。
        for (const Seat seat : SeatOrder)
        {
            // 依据席位计算角色区起点，再逐字段写入。
            WriteFighter(data + FightersOffset + seat * FighterBytes, Fighters[seat]);
        }
        // 随机状态、垂直速度等字段不能从显示快照推导。少写任一字段，回滚后都可能同帧分歧。
        // 读取随机状态的值副本，随机源不会因此走一步。
        const auto random = Random.StateWords();
        // 把第一个 64 位随机状态字写在随机区起点。
        WriteDoubleWord(data + RandomOffset, random[0]);
        // 第二个状态字紧跟第一个，占用各自的八字节。
        WriteDoubleWord(data + RandomOffset + 8, random[1]);
        // 最后对前面已写好的字节计算校验值并追加在尾部。
        WriteWord(data + ChecksumOffset, Checksum(data));
    }

    // 恢复时使用临时对象完成全部检查，之后一次提交，允许沙盒多次回到相同权威帧。
    bool DuelWorld::RestoreCheckpoint(const uint8_t* data, Snapshot& baseline)
    {
        // 先核对已开局、文件身份、两种版本、初始种子和内容完整性。
        if (!Valid || ReadWord(data) != CheckpointMagic || ReadWord(data + 4) != CheckpointSchema ||
            ReadWord(data + 8) != WireVersion || ReadDoubleWord(data + 20) != InitialSeed ||
            ReadWord(data + ChecksumOffset) != Checksum(data))
        {
            // 拒绝无效检查点，此时世界和快照均未写入。
            return false;
        }
        // 配置属于开局契约，恢复不能换种子、招式数值或时钟步长。
        // 用相同长度逐字对照存档与当前世界的规则。
        for (std::size_t i = 0; i < Config.size(); ++i)
        {
            // 配置区中只要有一个值不同，就说明不能用来恢复本局。
            if (ReadSignedWord(data + ConfigOffset + i * 4) != Config[i])
            {
                // 立即结束校验，保留当前对局状态。
                return false;
            }
        }
        // 解出待恢复的逻辑帧号。
        const int32_t frame = ReadSignedWord(data + 12);
        // 解出记录的胜负，之后用双方血量和时限交叉验证。
        const int32_t result = ReadSignedWord(data + 16);
        // 帧 0 合法，代表还没执行首帧；负数没有对应状态。
        if (frame < 0)
        {
            // 拒绝负帧号，避免把非法时钟交给角色和跳跃检查。
            return false;
        }
        // 先重建临时黑白状态，再核对两席之间的朝向、胜负及随机状态。
        // 用临时黑白数组承接解码结果，直到全部通过才替换世界。
        DuelFighters fighters{};
        // 每席都读取并验证自己的一段固定布局。
        for (const Seat seat : SeatOrder)
        {
            // 计算这一席在检查点内的字节起点。
            const uint8_t* fighterData = data + FightersOffset + seat * FighterBytes;
            // 从固定字段顺序建出该席临时角色。
            fighters[seat] = ReadFighter(fighterData);
            // 命中标记只能是 0 或 1，并且角色状态要符合帧边界。
            if (ReadWord(fighterData + 36) > 1 || !ValidFighter(fighters[seat], Config, seat, frame))
            {
                // 某席非法则整份失败，不保留已经解出的另一席。
                return false;
            }
        }
        // 用同一开局种子建立临时随机源，以便核对帧 0 的原始双字。
        DeterministicRandom random(InitialSeed);
        // 分别读取存档内两个完整的 64 位状态字。
        const std::array<uint64_t, 2> randomWords{ReadDoubleWord(data + RandomOffset),
                                                  ReadDoubleWord(data + RandomOffset + 8)};
        // 比对胜负和帧 0 初始状态，再由随机源拒绝全零。写入对象仍是临时局部变量。
        if (!ValidOutcome(fighters, Config, frame, result) || (frame == 0 && randomWords != random.StateWords()) ||
            !random.RestoreState(randomWords))
        {
            // 任一条件失败就保留现有世界，宿主输出缓冲也没有写入。
            return false;
        }

        // 所有检查都通过才替换当前状态。基线不附带旧命中事件，恢复后只消费后续的新命中。
        // 用经过校验的黑白两席覆盖原角色状态。
        Fighters = fighters;
        // 替换完整随机状态，让后续抽样接着存档时继续。
        Random = random;
        // 将世界逻辑时钟恢复到存档帧。
        Frame = frame;
        // 还原该时刻胜负状态，供后续步进判断是否冻结角色。
        Result = result;
        // 清零快照所有槽位，尤其是恢复时不重发的伤害事件槽。
        baseline = Snapshot{};
        // 从恢复后的世界重建快照和指纹。
        Produce(baseline);
        // 此时世界与输出基线都已指向同一帧，向调用者报告成功。
        return true;
    }
}
