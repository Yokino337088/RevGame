using System;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using UnityEngine;
namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式服务中的战斗相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessService
    {
        /// <summary>固定步推进现有棋子的持续伤害和行动。己方守在当前格出手，入侵者按各自规则移动，死亡统一延后回收。</summary>
        internal void UpdateUnits(float step)
        {
            for (int i = 0; i < Units.Count; i++)
            {
                EndlessUnit unit = Units[i];
                Piece p = unit.Piece;
                if (!p.IsAlive || unit.Stone)
                {
                    continue;
                }
                if (unit.BurnUntil > Run.seconds && unit.BurnAt <= Run.seconds)
                {
                    int burned = ApplyUnitDamage(unit, unit.BurnDamage);
                    ReportDamage(p.Id, Position(p), burned, p.Side);
                    unit.BurnAt = Run.seconds + 1;
                }
                if (!p.IsAlive)
                {
                    continue;
                }
                if (unit.BossTemplate >= 0)
                {
                    MarchOutsideBoss(unit, step);
                    UpdateBoss(unit);
                    if (unit.Outside)
                    {
                        continue;
                    }
                }
                if (p.Side == GameSide.Player)
                {
                    if (Run.rare[3] && Run.seconds - unit.StationarySince >= V("SteadySeconds"))
                    {
                        unit.SteadyShield = true;
                    }
                    // 近战以当前占格为战斗起点。玩家主动调阵时由 ClickCell 提交新位置。
                    // 剑气与盾击各自沿用独立于普攻的计时。
                    UpdateAura(unit);
                    UpdateShieldBash(unit);
                    // 积压最多算一个模拟步：被锁/没目标/读档后恢复时只补本步内该打的几发，不会一口气补打一大串。
                    unit.AttackAt = Mathf.Max(unit.AttackAt, Run.seconds - step);
                    // 攻速很高时一次出手间隔会比 0.1 秒的模拟步还短（远程 ×12 约 0.03 秒），
                    // 所以一步内按到点次数连续出手，最多 MaxAttacksPerStep 次；不这样做远程攻速会被模拟步“截”到每秒 10 次。
                    // 每枚棋的连发连续执行，期间没有移动、升星或改阵。下一枚棋重新取得自己的候选。
                    OuterVolley volley = default;
                    float interval = 0;
                    for (int shot = 0; shot < MaxAttacksPerStep && unit.AttackAt <= Run.seconds && p.IsAlive && MoveRules.CanAttack(p); shot++)
                    {
                        if (shot == 0)
                        {
                            interval = V("PlayerAttackSeconds") / PlayerAttackSpeed(unit);
                        }
                        if (p.Def.Kind == PieceKind.Assassin)
                        {
                            AssassinThrust(unit);
                        }
                        else
                        {
                            PlayerAttack(unit, ref volley);
                        }
                        // 期限严格按间隔累加，攻速多快、一步就打几发（上限 MaxAttacksPerStep）。
                        unit.AttackAt += interval;
                    }
                }
                else
                {
                    UpdateBreaker(unit);
                    EnemyAct(unit);
                }
            }
        }
        /// <summary>每枚己方棋子每个模拟步最多出手几次（结构预算，防止极端攻速一次结算过多；不是策划数值）。</summary>
        private const int MaxAttacksPerStep = 4;
        /// <summary>
        /// 己方攻速倍率：眼位/狂怒先按 AttackSpeedCap 封顶；远程额外攻速（RangedAttackSpeedBonus，11 = ×12）
        /// 和领主奖励攻速乘在上限之后——上限只管眼位叠加，不吃掉这两条整体加成。
        /// </summary>
        private float PlayerAttackSpeed(EndlessUnit unit)
        {
            Piece p = unit.Piece;
            float speed = Mathf.Min(V("AttackSpeedCap"), p.EyeSpeedMultiplier * (unit.FuryUntil > Run.seconds ? 1 + V("BrokenEyeSpeed") : 1));
            if (p.Def.IsRanged)
            {
                speed *= 1 + V("RangedAttackSpeedBonus");
            }
            return speed * (1 + Run.boonSpeed);
        }
        /// <summary>单枚棋在一个固定步内的外围索敌记录。只在同步连发期间借用服务的普攻候选，绝不跨棋、跨步保存。</summary>
        private struct OuterVolley
        {
            /// <summary>首次从盘内转向外围时才填候选。空名单也能复用。</summary>
            internal bool Ready;
            /// <summary>原外围查询半宽，单位格。穿透仍按这个上限判定。</summary>
            internal float OuterRange;
            /// <summary>本棋主目标的实际格距上限，包含孤棋加成。</summary>
            internal float Range;
            /// <summary>当前最近的外围敌人槽号。-1 表示领主胜出或没有合格目标。</summary>
            internal int Best;
            /// <summary>本次连发开始时的领主引用，命中前仍检查盘内外和存活。</summary>
            internal EndlessUnit Lord;
            /// <summary>法师已查过的炮架方向，每个正交方向占一位。</summary>
            internal int CheckedDirections;
            /// <summary>已查方向中存在炮架的位，与 CheckedDirections 对应。</summary>
            internal int SupportedDirections;
        }

        /// <summary>每发先按实时盘内射界选目标。外围复用本棋的几何候选，击杀后再选，伤害和组合技仍逐发结算。</summary>
        private void PlayerAttack(EndlessUnit unit, ref OuterVolley volley)
        {
            Piece p = unit.Piece;
            MoveRules.GetAttackTargets(Board, p, _targets);
            if (_targets.Count == 0 && !p.Def.IsRanged && Run.mains[5] == 0)
            {
                return;
            }
            Vector2 from = Position(p);
            if (_targets.Count == 0 && !SelectOuterTarget(p, from, ref volley))
            {
                return;
            }
            int route = p.Def.Kind == PieceKind.MageFire ? 1 : p.Def.Kind == PieceKind.Priest ? 2 : p.Def.Kind == PieceKind.MageWater ? 4 : p.Def.IsRanged ? 0 : 5;
            // BoonDamage：领主奖励累计的伤害加成（滚雪球），所有己方主动伤害都乘它。
            float damage = p.Def.Attack * p.AttackScale * p.EyeAttackMultiplier * BoonDamage();
            if (Run.rare[0] && p.ConnectedCells <= p.Size * p.Size)
            {
                damage *= 1 + V("LoneAttackBonus");
            }
            damage *= 1 + Run.mains[route] * V("BlessingDamage") + Run.seals[route] * V("SealDamage");
            if (Run.evolved[route])
            {
                damage *= V("EvolutionDamage");
            }
            if (_targets.Count > 0)
            {
                Piece target = Board.GetPiece(_targets[0]);
                EndlessUnit victim = Find(target.Id);
                float front = victim != null && victim.Role == 2 && FacingGate(victim.Gate, Position(p), Position(target)) ? V("ShieldFrontRatio") : 1;
                HitUnit(victim, damage * front, route);
                Impact(from, Position(target), route, 0, p);
                if (Run.mains[1] > 0 && route == 1)
                {
                    Area(Position(target), Mathf.Min(V("AreaLimit"), 1 + Run.mains[1] * V("BlessingDamage")), damage * V("BurnRatio"), 1, target.Id);
                }
                TryCombo(unit, Position(target), damage);
                return;
            }
            int best = volley.Best;
            if (best < 0)
            {
                // 选中了盘外领主。先保存命中点，再让伤害预算和组合技依次消费本发。
                Vector2 point = volley.Lord.Center;
                HitUnit(volley.Lord, damage, route);
                Impact(from, point, route, 0, p);
                TryCombo(unit, point, damage);
                return;
            }
            Vector2 to = Horde.Positions[best];
            HitHorde(best, damage, route);
            if (Run.doubleShotUntil > Run.seconds)
            {
                HitHorde(best, damage, route);
            }
            Impact(from, to, route, 0, p);
            // 派生链只在主攻击这里展开；Area/Hit不会递归重新调用PlayerAttack，天然没有无限反应链。
            if (route == 0 && Run.mains[0] > 0)
            {
                int remaining = Mathf.Min(N("PierceLimit"), Run.mains[0] + (Run.evolved[0] ? 1 : 0));
                Vector2 ray = (to - from).normalized;
                for (int cursor = 0; cursor < _attackCandidates.Count && remaining > 0; cursor++)
                {
                    int i = _attackCandidates[cursor];
                    // 上一发或它的范围技可能已经击杀该槽，不能让尸体消耗穿透名额或产生弹道。
                    if (i == best || !Horde.IsAlive(i))
                    {
                        continue;
                    }
                    Vector2 at = Horde.Positions[i];
                    Vector2 delta = at - from;
                    if (Vector2.Dot(delta, ray) > 0 && Mathf.Abs(delta.x * ray.y - delta.y * ray.x) < 0.7f && delta.magnitude <= volley.OuterRange)
                    {
                        HitHorde(i, damage, route);
                        Impact(from, at, route, 0, p);
                        remaining--;
                    }
                }
            }
            if (route == 1 && Run.mains[1] > 0)
            {
                Area(to, Mathf.Min(V("AreaLimit"), 1 + Run.mains[1] * V("BlessingDamage")), damage * V("BurnRatio"), route, -1);
            }
            if (Run.mains[3] > 0)
            {
                Chain(to, best, damage * V("BurnRatio"));
            }
            TryCombo(unit, to, damage);
        }
        /// <summary>选择当前仍存活的最近目标。返回 true 时，Best 非负表示杂兵，负值表示盘外领主。</summary>
        private bool SelectOuterTarget(Piece p, Vector2 from, ref OuterVolley volley)
        {
            if (!volley.Ready)
            {
                // 穿透可超过主目标射程，因此保留完整外框。其他伤害分支有独立列表，不会覆盖这份槽序。
                float outer = V("OuterRange");
                volley.OuterRange = outer;
                volley.Range = p.Def.IsRanged ? Mathf.Min(outer, RevGame.Data.Balance.AttackProfile(p.Def.Kind).Range) : 1;
                if (Run.rare[0] && p.ConnectedCells <= p.Size * p.Size)
                {
                    volley.Range = Mathf.Min(outer, volley.Range * (1 + V("LoneRangeBonus")));
                }
                World.Query(from.x - outer, from.y - outer, from.x + outer, from.y + outer, _attackCandidates);
                volley.Lord = BossUnit();
                volley.Ready = true;
            }
            else if (volley.Best >= 0 && Horde.IsAlive(volley.Best))
            {
                // 连发期间只会扣血和施加状态，既没有新敌人也没有更近的位置。
                return true;
            }
            else if (volley.Best < 0)
            {
                if (volley.Lord == null)
                {
                    return false;
                }
                if (volley.Lord.Outside && volley.Lord.Piece.IsAlive)
                {
                    return true;
                }
            }

            volley.Best = -1;
            float nearest = float.MaxValue;
            for (int cursor = 0; cursor < _attackCandidates.Count; cursor++)
            {
                int slot = _attackCandidates[cursor];
                Vector2 delta = Horde.Positions[slot] - from;
                float distance = delta.sqrMagnitude;
                // 候选按槽号递增，严格小于才能替换，同距时保留先到的槽。
                if (distance < nearest && Horde.IsAlive(slot) && OuterInRange(p, delta, ref volley))
                {
                    nearest = distance;
                    volley.Best = slot;
                }
            }
            EndlessUnit lord = volley.Lord;
            if (lord != null && lord.Outside && lord.Piece.IsAlive)
            {
                // 同距仍让杂兵优先。领主在本轮中途被击杀后，下一发会重选剩余杂兵。
                Vector2 delta = lord.Center - from;
                if (delta.sqrMagnitude < nearest && OuterInRange(p, delta, ref volley))
                {
                    volley.Best = -1;
                    return true;
                }
            }
            if (volley.Best < 0)
            {
                // 候选全部失效。本轮剩余发次仍推进时钟，无须再扫描同一批空目标。
                volley.Lord = null;
            }
            return volley.Best >= 0;
        }

        /// <summary>按实际格距、弩手直线宽度和法师炮架判定。法师只在首次遇到某个主方向时沿线检查占格。</summary>
        private bool OuterInRange(Piece p, Vector2 delta, ref OuterVolley volley)
        {
            float x = Mathf.Abs(delta.x), y = Mathf.Abs(delta.y);
            if (Mathf.Max(x, y) > volley.Range || (p.Def.Kind == PieceKind.Crossbow && x > .65f && y > .65f))
            {
                return false;
            }
            if (p.Def.Class != PieceClass.Mage)
            {
                return true;
            }
            // 对角线仍取水平。与棋子中心完全重合时原射线只经过自身，没有炮架。
            int dx = x >= y ? Math.Sign(delta.x) : 0;
            int dy = x >= y ? 0 : Math.Sign(delta.y);
            if (dx == 0 && dy == 0)
            {
                return false;
            }
            int bit = dx > 0 ? 1 : dx < 0 ? 2 : dy > 0 ? 4 : 8;
            if ((volley.CheckedDirections & bit) == 0)
            {
                volley.CheckedDirections |= bit;
                int length = N("OuterRange");
                for (int n = 1; n <= length; n++)
                {
                    var pos = new BoardPos(p.Pos.X + dx * n, p.Pos.Y + dy * n);
                    Piece screen = Board.GetPiece(pos);
                    if (screen != null && screen != p)
                    {
                        volley.SupportedDirections |= bit;
                        break;
                    }
                }
            }
            return (volley.SupportedDirections & bit) != 0;
        }
        // 每次雷链只用固定索引标记，最大8跳；不new集合，不反复命中同一个敌人。
        private readonly int[] _chainHit = new int[8];
        /// <summary>执行连锁，处理本次无尽对局操作。</summary>
        private void Chain(Vector2 origin, int first, float damage)
        {
            // 把首个目标先列入已命中集合，后续跳跃绕过它和之前选中的敌人。
            _chainHit[0] = first;
            int count = 1, limit = Math.Min(_chainHit.Length, Math.Min(N("ChainLimit"), Run.mains[3] + 1));
            while (count < limit)
            {
                int best = -1;
                float nearest = V("AreaLimit") * V("AreaLimit");
                float reach = V("AreaLimit");
                World.Query(origin.x - reach, origin.y - reach, origin.x + reach, origin.y + reach, _chainCandidates);
                for (int cursor = 0; cursor < _chainCandidates.Count; cursor++)
                {
                    int i = _chainCandidates[cursor];
                    if (!Horde[i].active || Horde[i].hp <= 0)
                    {
                        continue;
                    }
                    bool seen = false;
                    for (int n = 0; n < count; n++)
                    {
                        seen |= _chainHit[n] == i;
                    }
                    float distance = (new Vector2(Horde[i].x, Horde[i].y) - origin).sqrMagnitude;
                    if (!seen && distance < nearest)
                    {
                        best = i;
                        nearest = distance;
                    }
                }
                if (best < 0)
                {
                    break;
                }
                Vector2 next = new Vector2(Horde[best].x, Horde[best].y);
                HitHorde(best, damage * (Run.evolved[3] ? V("EvolutionDamage") : 1), 3);
                Impact(origin, next, 3);
                _chainHit[count++] = best;
                origin = next;
            }
        }
        /// <summary>返回无尽对局的命中敌群结果。</summary>
        private void HitHorde(int index, float damage, int route)
        {
            EndlessHorde h = Horde[index];
            if (!h.active || h.hp <= 0)
            {
                return;
            }
            Run.damage[route] += Math.Min(h.hp, damage);
            // 数字显示实际打掉的血：溢出部分不算，和六章“真实扣血”口径一致。
            ReportDamage(h.id, new Vector2(h.x, h.y), Math.Min(h.hp, damage), GameSide.Enemy);
            h.hp -= damage;
            if ((route == 1 && Run.mains[1] > 0) || (route == 0 && Run.seals[1] > 0))
            {
                h.burnUntil = Run.seconds + V("BurnSeconds");
                h.burnDamage = damage * V("BurnRatio");
            }
            if (Run.mains[4] > 0)
            {
                h.slowUntil = Run.seconds + V("FreezeSeconds");
                if (Run.evolved[4])
                {
                    h.frozenUntil = h.slowUntil;
                }
            }
            Horde[index] = h;
        }
        /// <summary>返回无尽对局的命中单位结果。</summary>
        private void HitUnit(EndlessUnit unit, float damage, int route)
        {
            if (unit == null || !unit.Piece.IsAlive)
            {
                return;
            }
            if (unit.BrokenUntil > Run.seconds)
            {
                damage *= V("BossBreakDamage");
            }
            int applied = ApplyUnitDamage(unit, damage);
            Run.damage[route] += applied;
            ReportDamage(unit.Piece.Id, ActorPosition(unit), applied, GameSide.Enemy);
            if (route == 1 && Run.mains[1] > 0)
            {
                unit.BurnUntil = Run.seconds + V("BurnSeconds");
                unit.BurnDamage = damage * V("BurnRatio");
            }
            if (Run.mains[4] > 0)
            {
                unit.SlowUntil = Run.seconds + V("FreezeSeconds");
            }
        }
        /// <summary>先按槽号结算圆内杂兵，再按登记顺序伤害敌方演员。跳过指定主目标，组合技可自行播放特效。</summary>
        private void Area(Vector2 center, float radius, float damage, int route, int excluded, bool emit = true)
        {
            damage *= Run.rare[2] ? 1 + V("PaperAreaBonus") : 1;
            float squared = radius * radius;
            World.Query(center.x - radius, center.y - radius, center.x + radius, center.y + radius, _areaCandidates);
            for (int cursor = 0; cursor < _areaCandidates.Count; cursor++)
            {
                int i = _areaCandidates[cursor];
                EndlessHorde h = Horde[i];
                if (h.active && (new Vector2(h.x, h.y) - center).sqrMagnitude <= squared)
                {
                    HitHorde(i, damage, route);
                }
            }
            for (int i = 0; i < Units.EnemyCount; i++)
            {
                EndlessUnit enemy = Units.EnemyAt(i);
                if (enemy.Piece.Id != excluded && (ActorPosition(enemy) - center).sqrMagnitude <= squared)
                {
                    HitUnit(enemy, damage, route);
                }
            }
            // emit=false：组合技自己指定了更贴切的六章特效外观，这里就不再按路线补画一层。
            if (emit)
            {
                Impact(center, center, route, radius);
            }
        }
        /// <summary>返回无尽对局的敌方行动结果。</summary>
        private void EnemyAct(EndlessUnit unit)
        {
            Piece p = unit.Piece;
            if (unit.BrokenUntil > Run.seconds || (p.IsLocked && unit.BossTemplate < 0))
            {
                return;
            }
            if (unit.AttackAt <= Run.seconds)
            {
                MoveRules.GetAttackTargets(Board, p, _targets);
                if (_targets.Count > 0)
                {
                    Piece target = Board.GetPiece(_targets[0]);
                    HurtPlayer(Find(target.Id), p.Def.Attack * p.AttackScale, unit);
                    Impact(Position(p), Position(target), 6, 0, p);
                }
                else if (PieceAttackRules.Distance(p, new BoardPos(4, 4)) <= 1)
                {
                    // 领主体型大、很快就能走到棋心旁边。如果贴身伤害和普通棋一样，几十秒就磨死棋心，
                    // 玩家根本来不及清献祭潮。所以单独配倍率，让棋心主要被“看得见、躲得开”的技能威胁。
                    bool lord = unit.BossTemplate >= 0;
                    DamageHeart(p.Def.Attack * p.AttackScale * (lord ? V("BossContactHeartScale") : 1), lord ? "第" + unit.BossChapter + "章领主贴身" : "入侵棋接触棋心");
                }
                float slow = unit.SlowUntil > Run.seconds ? 1 - (unit.BossTemplate >= 0 ? V("BossSlowRatio") : V("SlowRatio")) : 1;
                unit.AttackAt = Run.seconds + V("EnemyAttackSeconds") / slow;
            }
            if (unit.MoveAt <= Run.seconds)
            {
                MoveRules.GetMoveTargets(Board, p, _targets);
                BoardPos chosen = p.Pos;
                int distance = Math.Abs(p.Pos.X - 4) + Math.Abs(p.Pos.Y - 4);
                for (int i = 0; i < _targets.Count; i++)
                {
                    BoardPos pos = _targets[i];
                    int candidate = Math.Abs(pos.X - 4) + Math.Abs(pos.Y - 4);
                    if (candidate < distance && Fits(pos, p.Size, p.Side, p))
                    {
                        chosen = pos;
                        distance = candidate;
                    }
                }
                if (!chosen.Equals(p.Pos))
                {
                    Board.Move(p, chosen);
                    RefreshRules();
                }
                unit.MoveAt = Run.seconds + V("EnemyMoveSeconds") / ((unit.Role == 1 ? V("CircuitSpeedCap") : 1) * WaveSpeedScale());
            }
        }
        /// <summary>敌方打玩家棋。kind 决定伤害数字的样式：普攻用受击红字，领主技能用六章同款技能字。</summary>
        private void HurtPlayer(EndlessUnit victim, float damage, EndlessUnit attacker, BattleDamageKind kind = BattleDamageKind.Normal)
        {
            if (victim == null || !victim.Piece.IsAlive)
            {
                return;
            }
            Piece p = victim.Piece;
            if (victim.SteadyShield)
            {
                victim.SteadyShield = false;
                victim.StationarySince = Run.seconds;
                return;
            }
            float defense = p.EyeDefenseMultiplier * p.EyeGuardDefenseMultiplier;
            damage *= Mathf.Max(1 - V("DamageReductionCap"), 1 / defense);
            // 盾战防御区：区内棋子防御 +ShieldDefenseBonus（1 = +100%，伤害减半）。多块区重叠按并集算，不叠加。
            if (InShieldZone(p))
            {
                damage /= 1 + V("ShieldDefenseBonus");
                ReportBlock(p.Id, Position(p));
            }
            int applied = p.TakeDamage(Mathf.CeilToInt(damage));
            ReportDamage(p.Id, Position(p), applied, GameSide.Player, kind);
            if (applied > 0 && Run.mains[5] > 0 && victim.CounterAt <= Run.seconds)
            {
                victim.CounterAt = Run.seconds + V("CounterSeconds");
                float power = p.Def.Attack * (1 + Run.mains[5] * V("BlessingDamage")) * BoonDamage();
                Area(Position(p), Mathf.Min(V("AreaLimit"), 1 + Run.mains[5] * V("BlessingDamage")), power, 5, -1);
            }
        }
        /// <summary>Boss不走六章气零胜利事件。破阵窗口结束再等待重新开气，避免气零每帧重置8秒。</summary>
        private void UpdateBoss(EndlessUnit boss)
        {
            // 首领必须已进盘且被围尽气才进入破防，立即撤销旧预警以免破防期间继续施法。
            if (!boss.Outside && boss.Piece.OpenLiberties == 0 && boss.BrokenUntil == 0)
            {
                boss.BrokenUntil = Run.seconds + V("BossBreakSeconds");
                boss.WarningAt = 0;
            }
            if (boss.BrokenUntil > Run.seconds)
            {
                return;
            }
            if (boss.BrokenUntil > 0 && boss.BrokenUntil <= Run.seconds)
            {
                SpawnHorde();
                boss.BrokenUntil = -1;
                boss.Piece.IgnoreEncirclement = true;
            }
            if (boss.Piece.OpenLiberties > 0 && boss.BrokenUntil < 0)
            {
                boss.BrokenUntil = 0;
                boss.Piece.IgnoreEncirclement = false;
            }
            TickChapterSkill(boss);
        }
        /// <summary>地面预警和真实伤害共用章节几何，避免显示安全的格子仍被技能命中。</summary>
        public bool IsWarned(EndlessUnit boss, int x, int y)
        {
            if (boss == null || boss.WarningAt <= 0 || boss.ChapterSkill < (int)BossSkillKind.CometRails)
            {
                return false;
            }
            var kind = (BossSkillKind)boss.ChapterSkill;
            var def = BossSkillCatalog.Get(kind);
            return BossExpandedGeometry.Contains(kind, boss.SkillA, boss.SkillB, boss.SkillC, def.Radius, boss.SkillStage, new BoardPos(x, y));
        }
        /// <summary>提交外围敌人死亡、连锁与盘内棋子退场。外围仍按槽号结算，每步最多三轮。</summary>
        internal void ResolveDeaths()
        {
            // 主攻击加两代爆炸最多三轮；先耗尽本步死亡链，再允许存档和升级弹窗。
            for (int generation = 0; generation < 3; generation++)
            {
                int slot = Horde.FindNextDefeated(0);
                if (slot < 0)
                {
                    break;
                }
                // 击杀可能写入新的待死亡槽。高位仍归当前轮，已经走过的低位留给下一轮。
                do
                {
                    KillHorde(slot);
                    slot = Horde.FindNextDefeated(slot + 1);
                } while (slot >= 0);
            }
            for (int i = Units.Count - 1; i >= 0; i--)
            {
                EndlessUnit unit = Units[i];
                Piece p = unit.Piece;
                if (p.IsAlive)
                {
                    continue;
                }
                if (p.Side == GameSide.Player && p.IsEyeGarrison && !unit.Revived)
                {
                    unit.Revived = true;
                    p.TryReviveInEye();
                    for (int n = 0; n < Units.Count; n++)
                    {
                        Piece ally = Units[n].Piece;
                        if (ally != p && ally.Side == GameSide.Player && PieceAttackRules.Distance(ally, p) == 1)
                        {
                            ally.Heal(Mathf.CeilToInt(ally.MaxHp * V("EyeReviveHeal")));
                        }
                    }
                    Impact(Position(p), Position(p), 2, 1);
                    continue;
                }
                // 先记死亡再移除：表现层看到棋子消失时，靠这条回执决定播溶解而不是直接收走。
                ReportDeath(p.Id, ActorPosition(unit), false);
                if (!unit.Outside)
                {
                    Board.Remove(p);
                }
                Units.RemoveAt(i);
                if (p.Side == GameSide.Enemy)
                {
                    RewardEnemy(unit.Role, unit.Gate);
                }
            }
        }
        /// <summary>返回无尽对局的击杀敌群结果。</summary>
        private void KillHorde(int index)
        {
            EndlessHorde h = Horde[index];
            if (!h.active)
            {
                return;
            }
            h.active = false;
            Horde[index] = h;
            RewardEnemy(h.kind, h.gate);
            Vector2 pos = new Vector2(h.x, h.y);
            if (h.surge)
            {
                OnSurgeKilled(h, pos);
            }
            // 杂兵死亡改为六章同款溶解（见 EndlessArena.CombatFx），不再画一圈自制光环。
            ReportDeath(h.id, pos, true);
            // 二代伤害写入待死亡目标，但不再赋予灼烧标志，避免递归爆炸。
            if (h.burnUntil > Run.seconds && Run.evolved[1] && h.chainGeneration < 2)
            {
                if (Run.breakthroughs.Contains(1) && h.chainGeneration == 0)
                {
                    int cell = Mathf.Clamp(Mathf.RoundToInt(h.y), 0, 8) * 9 + Mathf.Clamp(Mathf.RoundToInt(h.x), 0, 8);
                    Run.burnZoneUntil[cell] = Run.seconds + V("BurnSeconds");
                    Run.burnZoneDamage[cell] = h.burnDamage;
                }
                float damage = h.burnDamage * V("ExplosionSecondRatio");
                int chain = 0;
                for (int i = 0; i < Horde.Length; i++)
                {
                    EndlessHorde other = Horde[i];
                    if (other.active && other.hp > 0 && (new Vector2(other.x, other.y) - pos).sqrMagnitude <= V("AreaLimit"))
                    {
                        other.hp -= damage;
                        other.chainGeneration = Math.Max(other.chainGeneration, h.chainGeneration + 1);
                        Horde[i] = other;
                        chain++;
                    }
                }
                Run.maximumChain = Math.Max(Run.maximumChain, chain);
                Impact(pos, pos, 1, 1.5f);
            }
        }
        /// <summary>更新眼位。</summary>
        internal void UpdateEyes(float step)
        {
            Run.healRemainder += step;
            if (Run.healRemainder >= 1)
            {
                Run.healRemainder -= 1;
                for (int i = 0; i < Units.Count; i++)
                {
                    Piece p = Units[i].Piece;
                    if (p.Side == GameSide.Player && p.HasEyeGuardAura)
                    {
                        p.Heal(Mathf.CeilToInt(p.MaxHp * Mathf.Min(V("HealRatioCap"), V("EyeHealRatio"))));
                    }
                }
            }
            if (Run.nextPulse <= Run.seconds && Run.mains[2] > 0)
            {
                for (int i = 0; i < Units.Count; i++)
                {
                    Piece p = Units[i].Piece;
                    if (p.Side == GameSide.Player && p.IsEyeGarrison)
                    {
                        Area(Position(p), V("AreaLimit"), p.Def.Attack * (1 + Run.mains[2] * V("BlessingDamage")) * BoonDamage(), 2, -1);
                        if (Run.evolved[2])
                        {
                            PercentPulse(Position(p), V("AreaLimit"), V("PulseRatio"), 2);
                        }
                    }
                }
                Run.nextPulse = Run.seconds + V("PulseSeconds");
            }
            if (Run.evolved[2] && Run.nextBomb <= Run.seconds)
            {
                PercentPulse(new Vector2(4, 4), 20, V("BombRatio"), 2);
                Run.nextBomb = Run.seconds + V("BombSeconds");
            }
            if (Run.nextSummon > Run.seconds)
            {
                return;
            }
            Run.nextSummon = Run.seconds + V("SummonSeconds");
            int summons = 0;
            for (int i = 0; i < Units.Count; i++)
            {
                if (Units[i].Summoned)
                {
                    summons++;
                }
            }
            if (summons >= N("SummonLimit"))
            {
                return;
            }
            for (int y = 0; y < 9; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    var pos = new BoardPos(x, y);
                    var cell = Board.GetCell(pos);
                    if (cell.IsEmpty && cell.EyeSide == GameSide.Player && Fits(pos, 1, GameSide.Player))
                    {
                        AddPlayer(PieceKind.Crossbow, x, y, false, true);
                        RefreshRules();
                        return;
                    }
                }
            }
        }
        /// <summary>返回无尽对局的位置结果。</summary>
        public static Vector2 Position(Piece p)
        {
            return new Vector2(p.Pos.X + (p.Size - 1) * 0.5f, p.Pos.Y + (p.Size - 1) * 0.5f);
        }
    }
}
