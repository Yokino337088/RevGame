// 与 MiniGameCore 的逻辑分段一致：先接纳两席意图，再结算命中，最后输出只读帧。
#include "DuelWorld.h"
#include "DuelDamage.h"
#include "DuelProtocol.Generated.h"
#include "Fnv1a.h"
#include <algorithm>
#include <limits>

namespace RevGameCore
{
    namespace
    {
        // 位移用累计缓入缓出曲线。相邻采样作差，整数舍入也能在命中帧恰好走完全程。
        int32_t AdvanceAt(int32_t distance, int32_t age, int32_t duration)
        {
            // 把经过帧数限制在起手与命中之间，命中后累计前冲保持在终点。
            const int64_t t = std::clamp(age, 0, duration);
            // 用 64 位保存命中年龄，让下面的三次多项式按 64 位运算。
            const int64_t d = duration;
            // 用整数求平滑曲线 3u²−2u³，u 为经过帧数占命中年龄的比例。最后除法避免提前丢精度。
            return static_cast<int32_t>(distance * t * t * (3 * d - 2 * t) / (d * d * d));
        }
    }

    // 先校验配置范围，再初始化角色，保证后续定点整数运算有界。
    bool DuelWorld::Start(const Settings& settings, uint64_t seed)
    {
        // 时限用逻辑帧表示，0 表示只靠击倒结束对局。
        const int32_t frameLimit = settings[3];
        // 拦截重复开局、超界的场地与角色数值，以及不匹配的帧步长。
        if (Valid || settings[0] < 1 || settings[0] > 10000 || settings[1] < 1000 || settings[1] > 100000 ||
            settings[2] < 1 || settings[2] > 1000 || (frameLimit != 0 && (frameLimit < 10 || frameLimit > 10000)) ||
            settings[4] < 1 || settings[4] >= settings[1] || settings[5] < 1 || settings[5] > 1000 ||
            settings[6] < 0 || settings[6] > settings[5] || settings[7] < 0 || settings[7] > settings[5] ||
            settings[8] != FrameMilliseconds)
        {
            // 配置校验失败直接返回，到这里世界尚未写入。
            return false;
        }
        // 校验跳跃初速、每帧重力和可命中的垂直间距。
        if (settings[24] < 1 || settings[24] > 600 || settings[25] < 1 || settings[25] > 200 ||
            settings[26] < 1 || settings[26] > 4000)
        {
            // 跳跃参数必须有界才能进入离散物理计算。
            return false;
        }
        // 验证招式与连招窗口。取消必须在命中之后，防止在结算前覆盖待命中的旧动作。
        for (int action = 1; action <= ActionCount; ++action)
        {
            // 定位本招伤害、距离、命中时刻、时长和耗能的五字区。
            const int offset = AttackOffset(action);
            // 定位同一招的取消、硬直、前冲和后继槽四字区。
            const int chain = ChainOffset(action);
            // 第四字按位标记可接的玩家输入，稍后核对掩码取值。
            const int next = settings[chain + 3];
            // 取黑方选定角色的横向命中距离，单位是千分格。
            const int emberRange = settings[HitRangeOffset(Black, action)];
            // 白方有独立的距离槽。宿主按选角填这两个槽，其他招式属性两席共用。
            const int yayaRange = settings[HitRangeOffset(White, action)];
            // 检查伤害、距离、命中时刻和耗能，避免招式走完却还未到命中帧。
            if (settings[offset] < 1 || settings[offset] > 10000 || emberRange < 1 || emberRange > settings[1] * 2 ||
                yayaRange < 1 || yayaRange > settings[1] * 2 || settings[offset + 2] < 1 ||
                settings[offset + 3] < settings[offset + 2] || settings[offset + 3] > 600 ||
                settings[offset + 4] < 0 || settings[offset + 4] > settings[5] ||
                // 取消窗口要晚于命中，硬直与前冲需要落在限制范围内。
                settings[chain] <= settings[offset + 2] || settings[chain] > settings[offset + 3] + 1 ||
                settings[chain + 1] < 0 || settings[chain + 1] > 60 ||
                settings[chain + 2] < 0 || settings[chain + 2] > settings[1] ||
                // 各动作只允许规则图声明的后继。新请求不能作为任意动作的取消入口。
                next < 0 || (next & ~DuelAllowedFollowups[action - 1]) != 0)
            {
                // 任一招配置非法就整局拒绝，避免规则部分生效。
                return false;
            }
        }
        // 所有检查完成，复制经验证的配置，供本局各帧读取。
        Config = settings;
        // 保存初始种子作为对账和检查点归属的依据。
        InitialSeed = seed;
        // 从种子建立本局独立的随机状态。
        Random = DeterministicRandom(seed);
        // 按固定的黑、白顺序准备两个角色。
        for (const Seat seat : SeatOrder)
        {
            // 取当前席位的可写状态。
            Fighter& fighter = Fighters[seat];
            // 黑方默认朝右，白方朝左。
            fighter.Facing = seat == Black ? 1 : -1;
            // 起点符号和朝向相反，让双方分别站在中心的左右两侧。
            fighter.X = FixedPoint::FromRaw(-fighter.Facing * Config[4]);
            // 按规则设置满血，其余字段使用角色的初始值。
            fighter.Hp = Config[0];
        }
        // 最后打开步进许可，使随后才可能提交逻辑帧。
        Valid = true;
        // 向桥接层报告开局成功。
        return true;
    }

    // 先检查硬直、恢复和命中。快照发布的掩码描述下一帧，地面新招以当前确认高度为前置条件。
    int32_t DuelWorld::ActionOptions(const Fighter& fighter) const
    {
        // 硬直中、血量归零或对局结束时禁用全部招式输入。
        if (fighter.Stun > 0 || fighter.Hp == 0 || Result != 0)
        {
            // 以全零掩码表示没有可用招式。
            return 0;
        }
        // 空中继续保留旧招资格，沉踢和挑羽两个新槽只在地面启用。
        const int groundedOnly = RequestBit(LowKickRequest) | RequestBit(RisingFeatherRequest);
        const int groundMask = fighter.Y.RawValue() == 0 ? -1 : ~groundedOnly;
        // 空闲或招式走完进入新连段。地面可独立起手挑羽，沉踢仍只从二段踢派生。
        if (fighter.Action == 0 || fighter.Age >= Config[AttackOffset(fighter.Action) + 3])
        {
            return GroundedNeutralOptions & groundMask;
        }
        // 找到当前招式的连招规则。
        const int chain = ChainOffset(fighter.Action);
        // 使用下一次将推进到的年龄判断窗口，因为输入先于年龄更新。
        if (fighter.Age + 1 < Config[chain])
        {
            // 窗口未到，保留旧动作继续推进。
            return 0;
        }
        // 鸦袭位已用时也屏蔽挑羽。已用状态只保留原技能组，不保存挑羽请求位。
        int usedOptions = fighter.UsedSkills;
        if ((usedOptions & RequestBit(RavenRequest)) != 0)
        {
            usedOptions |= RequestBit(RisingFeatherRequest);
        }
        const int options = Config[chain + 3] & ~usedOptions & groundMask;
        // 空挥后只留已配置的普攻接续，两个新分支都必须由真命中开启取消。
        return fighter.Landed ? options : options & RequestBit(JabRequest);
    }

    // 只处理单个座位的意图与时钟。两席使用同一规则，伤害统一延后结算。
    void DuelWorld::MoveAndStart(Fighter& fighter, int32_t input)
    {
        // 地面资格来自上一帧确认结果。保留原有先推进位移、再处理旧招式的时序。
        const bool wasGrounded = fighter.Y.RawValue() == 0;
        // 跳跃用定步长整数积分。空中也推进重力，攻击硬直不会让角色悬停。
        // 用定点零作为地面高度和落地速度。
        const FixedPoint ground;
        // 只有在地面、空闲且未受硬直时才响应跳跃位。
        if (fighter.Y == ground && fighter.Action == 0 && fighter.Stun == 0 && (input & JumpInput) != 0)
        {
            // 配置初速已经以每帧千分格表示，可以直接载入。
            fighter.VerticalSpeed = FixedPoint::FromRaw(Config[24]);
        }
        // 已离地或刚获得上升速度才继续计算空中物理。
        if (ground < fighter.Y || ground < fighter.VerticalSpeed)
        {
            // 用当前速度更新高度，最低贴到地面。
            fighter.Y = std::max(ground, fighter.Y + fighter.VerticalSpeed);
            // 落地就清空速度；仍在空中则减去一次重力。
            fighter.VerticalSpeed = fighter.Y == ground ? ground : fighter.VerticalSpeed - FixedPoint::FromRaw(Config[25]);
        }
        // 受击仍推进重力，剩余硬直帧的移动与技能意图均不执行。
        if (fighter.Stun > 0)
        {
            // 消耗一帧硬直，包含最后一帧。
            --fighter.Stun;
            // 这一帧已经用于硬直，普通移动和招式输入等到下一帧。
            return;
        }

        // 先用上帧状态判断取消资格，再推进动作年龄。相同输入只在一个封口帧执行一次。
        // 从输入字取出招式槽，方向和跳跃位留给各自逻辑。
        int requested = ActionInput(input);
        // 同一封帧字带跳跃时也只压掉两个地面新招，不能拒绝整个连续帧。
        if (requested >= LowKickRequest && (!wasGrounded || (input & JumpInput) != 0))
        {
            requested = 0;
        }
        // 旧招年龄还没到总时长时，要么按许可取消，要么继续推进。
        const bool recovering = fighter.Action != 0 && fighter.Age < Config[AttackOffset(fighter.Action) + 3];
        // 普攻键始终发送同一个槽。接续段由当前动作决定，耗能读取实际要开始的段位。
        int nextAction = requested;
        // 两个新请求先映射到各自的实际动作，不能落到相同编号的普攻派生段。
        if (requested == LowKickRequest)
        {
            nextAction = LowKickAction;
        }
        else if (requested == RisingFeatherRequest)
        {
            nextAction = RisingFeatherAction;
        }
        else if (recovering && requested == JabRequest && (fighter.Action == JabRequest || fighter.Action == SecondJabAction))
        {
            // 同一个普攻请求可从一、二段各自接到下一段。
            nextAction = fighter.Action == JabRequest ? SecondJabAction : ThirdJabAction;
        }
        // 玩家槽有许可且能量够支付实际段位，才接纳本次起手。
        const bool starts = requested != 0 && (ActionOptions(fighter) & RequestBit(requested)) != 0 &&
            fighter.Energy >= Config[AttackOffset(nextAction) + 4];
        // 没有合法新招时，继续尚未结束的原招。
        if (recovering && !starts)
        {
            // 先推进一帧年龄，位移与命中都使用更新后的年龄。
            ++fighter.Age;
            // 命中前才移动。受击取消后动作清零，检查点也能从动作年龄继续计算同一段轨迹。
            // 以命中年龄为前冲耗时，后摇期间不继续前冲。
            const int duration = Config[AttackOffset(fighter.Action) + 2];
            // 读取这一整段招式的前冲距离，单位是千分格。
            const int distance = Config[ChainOffset(fighter.Action) + 2];
            // 由两个相邻累计距离求差，使逐帧位移相加正好得到整段距离。
            const int step = AdvanceAt(distance, fighter.Age, duration) - AdvanceAt(distance, fighter.Age - 1, duration);
            // 沿角色朝向提交前冲，并限制在场地两端内。
            fighter.X = std::clamp(fighter.X + FixedPoint::FromRaw(fighter.Facing * step),
                FixedPoint::FromRaw(-Config[1]), FixedPoint::FromRaw(Config[1]));
            // 原招已推进完，本帧不再处理新招或普通走位。
            return;
        }
        // 合法起手使用解析后的动作号，否则回到空闲。
        const int action = starts ? nextAction : 0;
        // 旧招自然结束或先前空闲时开新连段；取消接招保留连段历史。
        if (!recovering)
        {
            // 清掉上一套连段已使用的技能槽。
            fighter.UsedSkills = 0;
            // 命中数从零开始计入新连段。
            fighter.ComboHits = 0;
        }
        // 用实际动作号起手，或用 0 回到空闲。
        fighter.Action = action;
        // 新动作在当前帧的年龄是 0，从下一帧开始推进。
        fighter.Age = 0;
        // 先前一招的命中不能替新招开放取消窗口。
        fighter.Landed = false;

        // 普通移动和招式位移共用场地边界。起手这一帧只提交动作，前冲从下一帧平滑推进。
        // 低两个方向位分别表示左和右。没有方向时步长为零。
        const int direction = (input & 1) != 0 ? -1 : (input & 2) != 0 ? 1 : 0;
        // 取消接招时不给普通移动；空闲或动作自然结束才按方向走一步。
        const int step = recovering ? 0 : direction * Config[2];
        // 步长已是千分格整数，直接构造成定点位移。
        const auto delta = FixedPoint::FromRaw(step);
        // 把这一步加到原位置，再限制在场地两端内。
        fighter.X = std::clamp(fighter.X + delta, FixedPoint::FromRaw(-Config[1]), FixedPoint::FromRaw(Config[1]));
        // 真正起手才提交能量与技能使用记录。
        if (action != 0)
        {
            // 用实际动作号查扣费，普攻派生段也有自己的配置。
            fighter.Energy -= Config[AttackOffset(action) + 4];
            // 鸦袭和挑羽共享一次连段槽，掠羽继续单独占本来的位。
            fighter.UsedSkills |= requested == RisingFeatherRequest ? RequestBit(RavenRequest) :
                RequestBit(requested) & UsedSkillsMask;
        }
    }

    // 先验整帧再推进世界。胜负确定后，继续接收连续帧但冻结战斗状态。
    bool DuelWorld::Advance(int32_t frame, int32_t first, int32_t second, Snapshot& snapshot)
    {
        // 先验连续帧号且避免加一溢出。黑方输入字另外允许整帧免伤位。
        if (!Valid || Frame == std::numeric_limits<int32_t>::max() || frame != Frame + 1 ||
            first < 0 || first > (InputMask | NoDamageFrameBit) ||
            !ValidSeatInput(first & InputMask) || !ValidSeatInput(second))
        {
            // 拒绝整帧，世界和调用方传入的快照都还没有写入。
            return false;
        }
        // 校验完成后先更新世界帧号，后续阶段共享同一个时间点。
        Frame = frame;
        // 双方命中默认零，终局后的帧也使用这个空结果。
        DuelHits hits{};
        // 对局结束后角色状态冻结，但连续帧号和快照仍可更新。
        if (Result == 0)
        {
            // 把两席意图放在与角色数组一致的位置。
            const std::array<int32_t, SeatOrder.size()> inputs{first, second};
            // 两方各自完成输入和移动，再计算彼此之间的影响。
            for (const Seat seat : SeatOrder)
            {
                // 只推进该席的走位、跳跃与动作时钟，此时未提交伤害。
                // 先让上一帧的印记自然过期，再结算本帧双方命中。
                if (Fighters[seat].Mark > 0)
                {
                    --Fighters[seat].Mark;
                }
                MoveAndStart(Fighters[seat], inputs[seat]);
            }
            // 两席都先完成移动，再重算朝向。交叉换边时按同一帧最终位置处理，避免先遍历的座位抢判。
            // 引用黑方在当帧移动完成后的状态。
            Fighter& black = Fighters[Black];
            // 引用同一时刻的白方状态。
            Fighter& white = Fighters[White];
            // 两人同坐标时没有可计算的左右关系，因此沿用已有朝向。
            if (!(black.X == white.X))
            {
                // 黑方较左就朝右，否则朝左。
                black.Facing = black.X < white.X ? 1 : -1;
                // 白方朝向和黑方相反，使两席相向。
                white.Facing = -black.Facing;
            }
            // 命中模块先收集双方伤害再统一扣血，之后统一加能量和判胜。
            // 从黑方输入字的保留位获取整帧免伤开关。
            const bool noDamage = (first & NoDamageFrameBit) != 0;
            // 统一用移动后的状态判定双方命中，再由伤害模块完成扣血。
            hits = ResolveDuelDamage(Fighters, Config, noDamage);
            // 为受击双方暂存硬直，等命中记录都已收集再打断动作。
            std::array<int32_t, SeatOrder.size()> stun{};
            // 按席位处理每个出招者的命中与能量收益。
            for (const Seat seat : SeatOrder)
            {
                // 取出招者状态以更新命中记录和能量。
                Fighter& fighter = Fighters[seat];
                // 原始伤害大于零代表命中，免伤帧也保留此反馈。
                if (hits[seat] != 0)
                {
                    // 标记本招命中，让后续帧可以按规则取消到技能。
                    fighter.Landed = true;
                    // 给当前连段增加一次确认命中。
                    ++fighter.ComboHits;
                    // 按出招者的规则取硬直帧数，写入对手对应的暂存槽。
                    stun[Opponent(seat)] = Config[ChainOffset(fighter.Action) + 1];
                }
                // 每帧回复固定能量，命中再得一份奖励，最终卡在上限。
                fighter.Energy = std::min(Config[5], fighter.Energy + Config[6] + (hits[seat] ? Config[7] : 0));
            }
            // 双方命中都已取值后才打断动作，同帧对打不会因遍历顺序丢失一个命中。
            // 按受击者处理各自已收集好的硬直。
            for (const Seat seat : SeatOrder)
            {
                // 整帧免伤或招式没有硬直时，保留被击方的动作。
                if (!noDamage && stun[seat] > 0)
                {
                    // 取得要被打断的角色，下面清理其当前动作和连段。
                    Fighter& fighter = Fighters[seat];
                    // 新旧硬直取较长者，避免较弱的一击意外缩短剩余硬直。
                    fighter.Stun = std::max(fighter.Stun, stun[seat]);
                    // 设为空闲，停止被打断招式的后续前冲或命中。
                    fighter.Action = 0;
                    // 清掉被打断招式已推进的时间。
                    fighter.Age = 0;
                    // 清掉旧招的命中标记，免得继承取消资格。
                    fighter.Landed = false;
                    // 连段中断后释放技能使用记录。
                    fighter.UsedSkills = 0;
                    // 命中数归零，下个连段独立计数。
                    fighter.ComboHits = 0;
                }
            }
            // 双方扣血都完成后才检查击倒或时限。
            if (black.Hp == 0 || white.Hp == 0 || ReachedTimeLimit(Config, Frame))
            {
                // 按剩余血量判胜负；同血量为 3（平局），黑胜为 1，白胜为 2。
                Result = black.Hp == white.Hp ? 3 : black.Hp > white.Hp ? 1 : 2;
            }
        }
        // 先写最终世界状态和指纹，再追加本帧的瞬时伤害。
        Produce(snapshot);
        // 命中是这一帧的离散输出。检查点恢复的基线不重新发出旧命中。
        // 第 14 字写黑方打出的伤害。
        snapshot[14] = hits[Black];
        // 第 15 字写白方打出的伤害。
        snapshot[15] = hits[White];
        // 整帧已执行，调用方现在可以消费输出快照。
        return true;
    }

    // 把快照字段按固定次序写出；插值、粒子等表现数据不进入指纹。
    void DuelWorld::Produce(Snapshot& snapshot) const
    {
        // 第 0 字记录已执行帧号，供宿主对齐输入与输出。
        snapshot[0] = Frame;
        // 第 1 字记录胜负，0 表示还在打。
        snapshot[1] = Result;
        // 黑白各填六个连续字，顺序与宿主解析一致。
        for (const Seat seat : SeatOrder)
        {
            // 读取该席的最终状态，生成快照时不修改角色。
            const auto& fighter = Fighters[seat];
            // 跳过全局帧号与胜负，再按席位找六字区的起点。
            const auto offset = 2 + seat * 6;
            // 输出以千分格表示的横向坐标。
            snapshot[offset] = fighter.X.RawValue();
            // 输出当前整数血量。
            snapshot[offset + 1] = fighter.Hp;
            // 输出用于 HUD 的整数能量。
            snapshot[offset + 2] = fighter.Energy;
            // 输出内核实际动作号，包含普攻派生段。
            snapshot[offset + 3] = fighter.Action;
            // 输出动作年龄，帮助表现层对齐当前动作进度。
            snapshot[offset + 4] = fighter.Age;
            // 输出带符号的朝向，供表现层翻转角色。
            snapshot[offset + 5] = fighter.Facing;
        }
        // 按帧号和胜负、黑白席可见字段、配置、开局种子、垂直状态、完整随机状态的顺序对账。
        // 参考 MiniGameCore 的 HashInt32，整数按小端逐字节混入，而不是一次异或整个整数。
        // 从 FNV-1a 的 32 位初值开始，生成这一帧独立的状态指纹。
        uint32_t hash = Fnv1aOffsetBasis;
        // 前 14 字都属于已经写好的状态，瞬时命中走独立的帧输出槽。
        for (int i = 0; i < 14; ++i)
        {
            // 保留字段的 32 位模式，并按小端字节逐个混入。
            hash = Fnv1aWord(hash, static_cast<uint32_t>(snapshot[i]));
        }
        // 按开局协议中的顺序遍历完整规则，规则差异也应反映在指纹里。
        for (auto word : Config)
        {
            // 将一条规则的整数值混入同一个累积指纹。
            hash = Fnv1aWord(hash, static_cast<uint32_t>(word));
        }
        // 混入完整开局种子，让同一规则下的不同种子可区分。
        hash = Fnv1aDoubleWord(hash, InitialSeed);
        // 高度会被 HUD 读取，速度虽不展示，但会改变未来落点，因此同样参与指纹。
        // 第 17 字写黑方高度，单位为千分格。
        snapshot[17] = Fighters[Black].Y.RawValue();
        // 第 18 字写同单位的白方高度。
        snapshot[18] = Fighters[White].Y.RawValue();
        // 按黑、白顺序混入各席的垂直和连段状态。
        for (const Seat seat : SeatOrder)
        {
            // 读出该席状态，供对账与额外 HUD 数据使用。
            const Fighter& fighter = Fighters[seat];
            // 混入决定当前垂直距离的高度。
            hash = Fnv1aWord(hash, static_cast<uint32_t>(fighter.Y.RawValue()));
            // 混入决定下一帧高度的速度。
            hash = Fnv1aWord(hash, static_cast<uint32_t>(fighter.VerticalSpeed.RawValue()));
            // 连招资格与硬直会改变下一帧输入结果，因此纳入同帧指纹。
            // 混入剩余硬直帧数。
            hash = Fnv1aWord(hash, static_cast<uint32_t>(fighter.Stun));
            // 将命中布尔值转成固定的整数 0 或 1。
            hash = Fnv1aWord(hash, fighter.Landed ? 1u : 0u);
            // 混入本连段里已经使用的技能槽。
            hash = Fnv1aWord(hash, static_cast<uint32_t>(fighter.UsedSkills));
            // 连击占低八位，鸦印从第八位起，二者沿用原对账字的位宽。
            const uint32_t comboAndMark = static_cast<uint32_t>(fighter.ComboHits) |
                (static_cast<uint32_t>(fighter.Mark) << 8);
            hash = Fnv1aWord(hash, comboAndMark);
            // 输出下一帧可申请的玩家招式槽掩码。
            snapshot[19 + seat] = ActionOptions(fighter);
            // 输出当前连击数供 HUD 读取。
            snapshot[21 + seat] = fighter.ComboHits;
            // 输出剩余硬直帧数供 HUD 读取。
            snapshot[23 + seat] = fighter.Stun;
            // 同步鸦印并加入对账，确保恢复分支的引爆结果相同。
            snapshot[25 + seat] = fighter.Mark;
        }
        // 随机状态的高低字按固定顺序混入。读取状态不抽样，避免对账改变战斗结果。
        for (const uint64_t word : Random.StateWords())
        {
            // 每个状态字都有 64 位，低 32 位和高 32 位都要混入。
            hash = Fnv1aDoubleWord(hash, word);
        }
        // 快照和联机消息沿用非负 int32。只在输出时截去最高位，不缩短内部混合。
        snapshot[16] = static_cast<int32_t>(hash & 0x7fffffffu);
    }
}
