#include "DuelDamage.h"
#include <algorithm>

namespace RevGameCore
{
    namespace
    {
        // 用移动阶段结束后的定点距离与招式年龄读取候选伤害，不修改任何座位。
        int32_t EvaluateHit(Seat seat, const Fighter& attacker, const Fighter& defender, const Settings& config)
        {
            // 空闲角色没有活动招式，立即退出以避免用动作 0 查配置。
            if (attacker.Action == 0)
            {
                // 返回零候选伤害，伤害阶段不会把这一席标记为打中。
                return 0;
            }
            // 取该动作的基础规则区，后面用到命中年龄和伤害值。
            const int offset = AttackOffset(attacker.Action);
            // 将横向差值投到攻击者朝向，负数表示对手在背后。高度使用绝对差，恰好在边界也算命中。
            const auto distance = (defender.X - attacker.X) * FixedPoint::FromInt(attacker.Facing);
            // 只在配置的命中年龄判断。目标可以位于正前方，或与出招者横坐标相同。
            if (attacker.Age == config[offset + 2] && FixedPoint{} <= distance &&
                // 用攻击者所属席位的横向距离上限，允许恰好在边界。
                distance <= FixedPoint::FromRaw(config[HitRangeOffset(seat, attacker.Action)]) &&
                // 高度差也必须在全局允许范围内，以免地面招式打中太高的对手。
                (attacker.Y - defender.Y).Abs() <= FixedPoint::FromRaw(config[26]))
            {
                // 所有条件都满足才返回配置的整数伤害，供稍后统一提交。
                return config[offset];
            }
            // 其他帧或距离不符统一视为未命中。
            return 0;
        }
    }

    // 接收双方都已完成位移的状态，先计算双方命中，再统一扣血。
    DuelHits ResolveDuelDamage(DuelFighters& fighters, const Settings& config, bool noDamage)
    {
        // 给黑、白两席分别预留一个伤害值，初始都为 0。
        DuelHits hits{};
        // 以出招者为下标计算候选，不在这个循环里改动两席血量。
        for (const Seat seat : SeatOrder)
        {
            // 每次取同一时刻的攻击者和对手，结果记到攻击者的槽。
            hits[seat] = EvaluateHit(seat, fighters[seat], fighters[Opponent(seat)], config);
        }
        // 先收集再提交，黑方先遍历不会使同帧被击倒的白方失去已经命中的攻击。
        if (!noDamage)
        {
            // 确认双方候选后才按受击者的席位逐一提交。
            for (const Seat seat : SeatOrder)
            {
                // 取当前要扣血的防守方。
                Fighter& target = fighters[seat];
                // 双方候选已固定，印记只写入受击者。空挥与免伤都不能施印或引爆。
                const Seat source = Opponent(seat);
                if (hits[source] > 0)
                {
                    const int action = fighters[source].Action;
                    if (action == 2)
                    {
                        target.Mark = RavenMarkFrames;
                    }
                    else if (action == 4 && target.Mark > 0)
                    {
                        target.Mark = 0;
                        hits[source] += RavenBonus;
                    }
                }
                // 扣掉对手的命中值，血量最低到零。
                target.Hp = std::max(0, target.Hp - hits[Opponent(seat)]);
            }
        }
        // 即使免伤跳过扣血，也返回计算出的命中供连段和表现读取。
        return hits;
    }
}
