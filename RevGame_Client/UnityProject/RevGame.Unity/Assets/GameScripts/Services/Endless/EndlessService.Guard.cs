// ============================================================
// EndlessService.Guard.cs —— 盾战防御区与刺客直线突刺（新手先读这段）
//
// 【盾战防御区】每个己方盾战以自身为中心铺一块 ShieldZoneSize×ShieldZoneSize 的区域（4×4 无法以单格为正中心，
//   约定为 x-1…x+2、y-1…y+2：二星 2×2 盾战正好居中，一星偏右上半格）。多块区按“并集”合并，
//   区内棋子受伤时防御 +ShieldDefenseBonus（1 = +100%，伤害减半），重叠也只算一次。
//   每次真的减免了伤害就写一条“格挡回执”，表现层让那枚棋子的护盾泡泡波动一下。
// 【刺客突刺】刺客不再用普攻射界：每次出手在上下左右四个方向里挑敌人最多的一条线，
//   对 AssassinRange 格内这条线上所有敌人造成贯穿伤害，并写一条突刺回执给表现层画尖刺冲击。
// 数值来自 Excel EndlessRule。防御区和突刺均以棋子当前站位为起点。
// ============================================================
using RevGame.Core;
using RevGame.Pieces;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式服务中的守护相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessService
    {
        /// <summary>刺客突刺回执的路线号（7 剑气、9 组合技已占用）。</summary>
        public const int ThrustRoute = 8;

        /// <summary>盾战防御区的并集，下标 = y * 9 + x。每个模拟步重算，表现层读它画区域。</summary>
        public readonly bool[] ShieldZone = new bool[81];
        /// <summary>防御区形状变化时 +1，表现层只在版本变化时重新上传 81 格遮罩。</summary>
        public int ShieldZoneVersion
        {
            get;
            private set;
        }
        /// <summary>格挡回执（防御区减免了一次伤害），表现层据此让护盾泡泡波动；环形缓冲只影响画面。</summary>
        public readonly EndlessBlockReceipt[] BlockReceipts = new EndlessBlockReceipt[64];
        /// <summary>读取当前阻挡序号，由所属对象在状态变化时更新。</summary>
        public int BlockSerial
        {
            get;
            private set;
        }
        /// <summary>保存区域计算草稿的一组值，由无尽对局按索引使用。</summary>
        private readonly bool[] _zoneScratch = new bool[81];

        /// <summary>盾战防御区的左下角与边长（格）。4×4 时为 x-1…x+2，见文件头说明。</summary>
        public static void ShieldZoneRect(Piece p, out int x0, out int y0, out int size)
        {
            size = N("ShieldZoneSize");
            int offset = (size - p.Size) / 2;
            x0 = p.Pos.X - offset;
            y0 = p.Pos.Y - offset;
        }
        /// <summary>按枚举顺序保存所有实际盾区的左下格与尺寸，不用哈希近似判断。</summary>
        private readonly (int x, int y, int size)[] _shieldRects = new (int, int, int)[81];
        /// <summary>负数要求首次或重开后完整重建。</summary>
        private int _shieldCount = -1;

        /// <summary>重算防御区并集；形状有变化才递增版本。盾战石子（守眼骨架）不提供防御区。</summary>
        private void RefreshShieldZones()
        {
            // 用现场存活的护盾棋子重算覆盖区，已离场或失效的棋子不会保留上一轮的屏障。
            int count = 0;
            bool dirty = false;
            for (int i = 0; i < Units.Count; i++)
            {
                EndlessUnit u = Units[i];
                Piece p = u.Piece;
                if (u.Stone || p.Side != GameSide.Player || !p.IsAlive || p.Def.Kind != PieceKind.Shield)
                {
                    continue;
                }
                ShieldZoneRect(p, out int x, out int y, out int side);
                var old = _shieldRects[count];
                dirty |= old.x != x || old.y != y || old.size != side;
                _shieldRects[count++] = (x, y, side);
            }
            if (!dirty && count == _shieldCount)
            {
                return;
            }
            _shieldCount = count;
            System.Array.Clear(_zoneScratch, 0, _zoneScratch.Length);
            for (int i = 0; i < count; i++)
            {
                var (x0, y0, size) = _shieldRects[i];
                for (int y = Mathf.Max(0, y0); y < Mathf.Min(9, y0 + size); y++)
                {
                    for (int x = Mathf.Max(0, x0); x < Mathf.Min(9, x0 + size); x++)
                    {
                        _zoneScratch[y * 9 + x] = true;
                    }
                }
            }
            bool changed = false;
            for (int i = 0; i < 81; i++)
            {
                if (ShieldZone[i] != _zoneScratch[i])
                {
                    ShieldZone[i] = _zoneScratch[i];
                    changed = true;
                }
            }
            if (changed)
            {
                ShieldZoneVersion++;
            }
        }
        /// <summary>棋子身体任意一格在防御区内就算受保护（大体型棋子只要沾边就享受加成）。</summary>
        public bool InShieldZone(Piece p)
        {
            if (p.Side != GameSide.Player)
            {
                return false;
            }
            for (int y = p.Pos.Y; y < p.Pos.Y + p.Size; y++)
            {
                for (int x = p.Pos.X; x < p.Pos.X + p.Size; x++)
                {
                    if (x >= 0 && x < 9 && y >= 0 && y < 9 && ShieldZone[y * 9 + x])
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        /// <summary>执行报告阻挡，处理本次无尽对局操作。</summary>
        private void ReportBlock(int id, Vector2 position)
        {
            int serial = ++BlockSerial;
            BlockReceipts[serial % BlockReceipts.Length] = new EndlessBlockReceipt { serial = serial, id = id, position = position };
        }

        /// <summary>四个突刺方向：右、左、上、下。</summary>
        private static readonly Vector2[] ThrustDirections =
        {
            Vector2.right, Vector2.left, Vector2.up, Vector2.down
        };
        /// <summary>
        /// 刺客出手：数一数四个方向的直线上各有几个敌人，挑最多的一条（并列取先数到的），
        /// 对线上 AssassinRange 格内的全部敌人造成一次伤害（贯穿，不衰减）。一个敌人都没有就不出手，攻击计时照常重置。
        /// </summary>
        private void AssassinThrust(EndlessUnit unit)
        {
            Piece p = unit.Piece;
            Vector2 from = Position(p);
            float length = V("AssassinRange") + (p.Size - 1) * .5f;
            int bestDirection = -1, bestCount = 0;
            for (int d = 0; d < ThrustDirections.Length; d++)
            {
                int count = CountOnRay(p, from, d, length);
                if (count > bestCount)
                {
                    bestCount = count;
                    bestDirection = d;
                }
            }
            if (bestDirection < 0)
            {
                return;
            }
            Vector2 ray = ThrustDirections[bestDirection];
            float damage = p.Def.Attack * p.AttackScale * p.EyeAttackMultiplier * (1 + Run.mains[5] * V("BlessingDamage") + Run.seals[5] * V("SealDamage")) * BoonDamage();
            if (Run.evolved[5])
            {
                damage *= V("EvolutionDamage");
            }
            Vector2 first = from + ray * length;
            float nearest = float.MaxValue;
            QueryRay(from, ray, length, _rayCandidates);
            for (int cursor = 0; cursor < _rayCandidates.Count; cursor++)
            {
                int i = _rayCandidates[cursor];
                EndlessHorde h = Horde[i];
                if (h.active && h.hp > 0 && OnRay(from, ray, new Vector2(h.x, h.y), length, out float along))
                {
                    HitHorde(i, damage, 5);
                    if (along < nearest)
                    {
                        nearest = along;
                        first = new Vector2(h.x, h.y);
                    }
                }
            }
            for (int i = 0; i < Units.EnemyCount; i++)
            {
                EndlessUnit enemy = Units.EnemyAt(i);
                Piece e = enemy.Piece;
                if (e.IsAlive && OnRay(from, ray, ActorPosition(enemy), length + (e.Size - 1) * .5f, out float along))
                {
                    HitUnit(enemy, damage, 5);
                    if (along < nearest)
                    {
                        nearest = along;
                        first = ActorPosition(enemy);
                    }
                }
            }
            // 突刺回执画满整条线（看得出攻击长度），起点是刺客、终点是线尾。
            ImpactFx(from, from + ray * length, ThrustRoute, 0, p.Id, PieceKind.Assassin, true, 0);
            TryCombo(unit, first, damage);
        }
#if UNITY_5_3_OR_NEWER
        /// <summary>只在冷却期间预备静态矩形，每块查看一个单位，不持有移动目标。</summary>
        private sealed class RayDraft : Revolution.IRevFrameWork
        {
            /// <summary>本局数据由服务拥有。</summary>
            internal EndlessService Owner;
            /// <summary>下一名待检查的演员。</summary>
            internal int Cursor;
            /// <summary>四个方向依次轮换。</summary>
            internal int Direction;
            /// <summary>位置变化后重新分派；更细的职业与升星变化由出手入口复核。</summary>
            internal int Version = -1;
            /// <summary>职业或星级更换时重新预备矩形。</summary>
            internal int Roster = -1;
            /// <summary>几何准备独占的历史成本。</summary>
            internal readonly Revolution.RevSliceCost Cost = new Revolution.RevSliceCost();

            /// <summary>名单缩短时从头重启，实际出手仍按实时起点和长度复核。</summary>
            public bool Step()
            {
                if (Cursor >= Owner.Units.Count)
                {
                    Cursor = 0;
                    Direction++;
                    return true;
                }
                var actor = Owner.Units[Cursor++];
                Piece p = actor.Piece;
                if (!actor.Stone && p.IsAlive && p.Side == GameSide.Player && p.Def.Kind == PieceKind.Assassin &&
                    (Owner.Run.phase == EndlessPhase.Formation || actor.AttackAt > Owner.Run.seconds) && p.Pos.IsInside(9))
                {
                    Owner.RayBounds(p, Position(p), Direction, V("AssassinRange") + (p.Size - 1) * .5f);
                }
                return false;
            }
        }

        /// <summary>本次阵型的四向准备，全部方向检查完后交给实时回退。</summary>
        private readonly RayDraft _rayDraft = new RayDraft();
#endif

        /// <summary>每个起点最多四条方向，缓存几何，不缓存随敌潮移动和死亡变化的候选。</summary>
        private readonly RayBox[] _rayBoxes = new RayBox[81 * 4];

        /// <summary>同一发射格换星级时，起点和长度也要重新比对。</summary>
        private struct RayBox
        {
            /// <summary>发射中心，使用精确分量比较。</summary>
            internal Vector2 Origin;
            /// <summary>射线长度。</summary>
            internal float Length;
            /// <summary>已经写入有效几何。</summary>
            internal bool Ready;
            /// <summary>和原查询同样的覆盖左下界。</summary>
            internal Vector2 Min;
            /// <summary>和原查询同样的覆盖右上界。</summary>
            internal Vector2 Max;
        }

        /// <summary>冷却时和正式选向共用同一份矩形定义，起点在盘内且来自驻场棋。</summary>
        private ref RayBox RayBounds(Piece p, Vector2 from, int direction, float length)
        {
            ref RayBox box = ref _rayBoxes[p.Pos.ToIndex(9) * 4 + direction];
            if (!box.Ready || box.Origin.x != from.x || box.Origin.y != from.y || box.Length != length)
            {
                box.Origin = from;
                box.Length = length;
                Vector2 end = from + ThrustDirections[direction] * length;
                box.Min = Vector2.Min(from, end) - Vector2.one * .7f;
                box.Max = Vector2.Max(from, end) + Vector2.one * .7f;
                box.Ready = true;
            }
            return ref box;
        }

        /// <summary>按突刺结算同样的射线和体型补偿，统计当前方向能打中的活敌数，供刺客选向。</summary>
        private int CountOnRay(Piece actor, Vector2 from, int direction, float length)
        {
            Vector2 ray = ThrustDirections[direction];
            int count = 0;
            // 计数不需要槽序；只有胜出方向在实际逐击提交前仍按原槽序排序。
            if (actor.Pos.IsInside(9))
            {
                ref RayBox box = ref RayBounds(actor, from, direction, length);
                World.Collect(box.Min.x, box.Min.y, box.Max.x, box.Max.y, _rayCandidates);
            }
            else
            {
                QueryRay(from, ray, length, _rayCandidates, nearestOnly: true);
            }
            for (int cursor = 0; cursor < _rayCandidates.Count; cursor++)
            {
                int i = _rayCandidates[cursor];
                if (Horde.IsAlive(i) && OnRay(from, ray, Horde.Positions[i], length, out _))
                {
                    count++;
                }
            }
            for (int i = 0; i < Units.EnemyCount; i++)
            {
                EndlessUnit enemy = Units.EnemyAt(i);
                Piece e = enemy.Piece;
                if (e.IsAlive && OnRay(from, ray, ActorPosition(enemy), length + (e.Size - 1) * .5f, out _))
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>按当前棋格中心统计驻守范围。棋盘分左右两侧，每侧按 0～2、3～5、6～8 行分为三段。</summary>
        public static int ZoneOf(Vector2 position)
        {
            int side = position.x < 4 ? 0 : 1;
            int band = position.y < 2.5f ? 0 : position.y < 5.5f ? 1 : 2;
            return side * 3 + band;
        }
    }
}
