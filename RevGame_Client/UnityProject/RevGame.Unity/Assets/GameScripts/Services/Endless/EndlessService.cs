using RevGame.Patches;
using System;
using System.Collections.Generic;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;
using UnityEngine;
namespace RevGame.Endless
{
    /// <summary>
    /// 无尽棋局的事实所有者。六章BattleService不会参与此局，永久攻血与章节进度不会带入。
    /// 名单、外围缓冲、伤害结算和随机源都归本实例；UI/GM使用相同公开动作。
    /// </summary>
    public sealed partial class EndlessService : IDisposable
    {
        /// <summary>本机无尽震屏偏好。缺少该键时保持原有的开启效果。</summary>
        private const string ScreenShakePreferenceKey = "RevGame.Settings.Endless.v1.ScreenShake";

        /// <summary>借用启动宿主的偏好模型，避免暂停按钮、GM 与设置页分别写入不同的值。</summary>
        private RevVisualSettings _visuals;

        /// <summary>新局或续玩读取统一的震屏偏好，独立运行且未装配时兼容旧设备键。</summary>
        private bool SavedScreenShake => _visuals != null ? _visuals.Choice.Enabled(RevVisualMute.Shake) :
            PlayerPrefs.GetInt(ScreenShakePreferenceKey, 1) == 1;

        /// <summary>首局可能先于画面交接创建，绑定时补齐正式局。隔离局保留自己的表现状态。</summary>
        public void BindVisualSettings(RevVisualSettings settings)
        {
            _visuals = settings;
            if (!Isolated && Run != null)
            {
                Run.shake = SavedScreenShake;
            }
        }

        /// <summary>保存棋盘，供无尽对局读取。</summary>
        public readonly BoardModel Board = new BoardModel(9, new BoardPos(4, 4));
        /// <summary>本局轻量ECS世界，出生后持有组件与索引，退出即清空；六章不会创建它。</summary>
        public EndlessEcsWorld World
        {
            get;
            private set;
        }
        = new EndlessEcsWorld(0);
        /// <summary>敌潮组件池唯一真源；保存时才导出快照，不从Run.horde驱动热循环。</summary>
        public EndlessHordeComponents Horde => World.Horde;
        /// <summary>盘内演员和盘外领主的实体组件索引，随World一起释放。</summary>
        public EndlessActorComponents Units => World.Actors;
        /// <summary>按用途拥有独立候选缓冲，范围攻击嵌套不覆盖普攻/雷链正在遍历的名单。</summary>
        private readonly List<int> _attackCandidates = new List<int>(256), _areaCandidates = new List<int>(256);
        /// <summary>收集无尽对局当前使用的连锁候选条目；收集无尽对局当前使用的光环候选条目。</summary>
        private readonly List<int> _chainCandidates = new List<int>(256), _auraCandidates = new List<int>(256);
        /// <summary>收集无尽对局当前使用的射线候选条目。</summary>
        private readonly List<int> _rayCandidates = new List<int>(256);
        /// <summary>收集无尽对局当前使用的连击候选条目；收集无尽对局当前使用的减速候选条目。</summary>
        private readonly List<int> _comboCandidates = new List<int>(1024), _slowCandidates = new List<int>(1024);
        /// <summary>移动遍历快照只保存槽号；死亡回调会重建活跃索引，不能让它改变正在推进的名单。</summary>
        private int[] _marchSlots = new int[0];
        /// <summary>保存冲击的一组值，由无尽对局按索引使用。</summary>
        public readonly EndlessImpact[] Impacts = new EndlessImpact[512];
        /// <summary>伤害数字回执，表现层按 DamageSerial 读取新增部分；容量只影响显示，不影响结算。</summary>
        public readonly EndlessDamageReceipt[] DamageReceipts = new EndlessDamageReceipt[512];
        /// <summary>死亡回执，表现层据此播放六章同款溶解；同上，只是显示用的有界缓冲。</summary>
        public readonly EndlessDeathReceipt[] DeathReceipts = new EndlessDeathReceipt[128];
        // 81格棋盘和512条短效收据是布局/表现结构容量，伤害不依赖表现缓冲容量。
        private readonly List<BoardPos> _targets = new List<BoardPos>(81);
        /// <summary>把已消耗存为去重集合，供无尽对局检查是否已经包含该项。</summary>
        private readonly HashSet<Piece> _consumed = new HashSet<Piece>();
        /// <summary>保存规则版本，供无尽对局读取；保存冲击序号，供无尽对局读取。</summary>
        private int _ruleVersion = -1, _impactSerial;
        /// <summary>跟踪无尽对局的存档时刻步骤结束是否成立。</summary>
        private bool _saveAtStepEnd;
        /// <summary>最新一条伤害回执的序号；表现层记住自己读到哪，只处理比它新的。</summary>
        public int DamageSerial
        {
            get;
            private set;
        }
        /// <summary>最新一条攻击/范围回执（Impacts）的序号，用法同 DamageSerial。</summary>
        public int ImpactSerial => _impactSerial;
        /// <summary>最新一条死亡回执的序号。</summary>
        public int DeathSerial
        {
            get;
            private set;
        }
        /// <summary>读取当前运行，由所属对象在状态变化时更新。</summary>
        public EndlessRun Run
        {
            get;
            private set;
        }
        /// <summary>最近一次被拒绝的操作原因。新局、读档或退场时清除。</summary>
        public string LastError { get; private set; } = string.Empty;
        /// <summary>每次拒绝均递增，包括连续相同的原因。HUD 据此续期显示。</summary>
        public int RejectionSerial { get; private set; }
        /// <summary>跟踪无尽对局的隔离是否成立。</summary>
        public bool Isolated
        {
            get;
            private set;
        }
        /// <summary>读取当前模拟步数量，由所属对象在状态变化时更新。</summary>
        public long TickCount
        {
            get;
            private set;
        }
        /// <summary>模拟步毫，单位为秒。</summary>
        public double TickMilliseconds
        {
            get;
            private set;
        }
        /// <summary>上限模拟步毫，单位为秒。</summary>
        public double MaxTickMilliseconds
        {
            get;
            private set;
        }
        /// <summary>把 V 操作交给 EndlessConfig.Value，复用无尽对局的原有处理。</summary>
        private static float V(string key)
        {
            return EndlessConfig.Value(key);
        }
        /// <summary>把 N 操作交给 EndlessConfig.Count，复用无尽对局的原有处理。</summary>
        private static int N(string key)
        {
            return EndlessConfig.Count(key);
        }
        /// <summary>记录一次独立拒绝，调用方仍得到 false，重复文案也会刷新提示。</summary>
        private bool Reject(string reason)
        {
            LastError = reason;
            RejectionSerial++;
            return false;
        }

        /// <summary>开局手牌与入口预览共用同一顺序。调用方使用已验证的棋阵编号 0～2。</summary>
        public static (PieceKind Primary, PieceKind Guard, PieceKind Ranged) OpeningHand(int formation)
        {
            PieceKind primary = formation == 0 ? PieceKind.Crossbow : formation == 1 ? PieceKind.MageFire : PieceKind.Priest;
            // 只允许重新排列已经选好的三张牌。入口预览与新局开始共用这次低频判断，续局不重新发牌。
            return GameRulesPatch.OpeningOrder(formation) switch
            {
                1 => (primary, PieceKind.Archer, PieceKind.Shield),
                2 => (PieceKind.Shield, primary, PieceKind.Archer),
                3 => (PieceKind.Shield, PieceKind.Archer, primary),
                4 => (PieceKind.Archer, primary, PieceKind.Shield),
                5 => (PieceKind.Archer, PieceKind.Shield, primary),
                _ => (primary, PieceKind.Shield, PieceKind.Archer)
            };
        }

        /// <summary>
        /// 新局使用标准图鉴和自己的随机状态，seed=0 同样可用。隔离新局从默认震屏效果开始。
        /// 有过场的调用方延迟首存，准备后的新局由 CommitFirstSave 提交。
        /// </summary>
        public void Begin(int formation, int difficulty, int seed, bool isolated = false, bool deferFirstSave = false)
        {
            if (formation < 0 || formation > 2 || difficulty < 0 || difficulty > 2)
            {
                throw new ArgumentOutOfRangeException("无尽棋阵或难度不合法");
            }
            Clear();
            Isolated = isolated;
            _awaitingFirstSave = deferFirstSave;
            World = new EndlessEcsWorld(N("HordeLimit"));
            Run = new EndlessRun
            {
                formation = formation, difficulty = difficulty, seed = seed, random = unchecked((uint)seed) | 1u,
                runId = Guid.NewGuid().ToString("N"), heart = V("HeartHp"), phase = EndlessPhase.Formation,
                formationLeft = V("PreparationSeconds"), rerolls = N("Rerolls"), banishes = N("Banishes"),
                nextMinute = V("MinuteSeconds"), nextBoss = V("BossInterval"), nextElite = V("EliteInterval"),
                nextEvent = V("EventSeconds"), nextSave = V("SaveSeconds"), horde = null,
                shake = isolated || SavedScreenShake
            };
            // 开局棋阵来自 Excel EndlessFormation：每个棋阵 8 枚左右，开局就能凑出组合技、近战带剑气守门，满屏开火。
            foreach (EndlessFormation row in RevDataTableManager.Get<EndlessFormationTable>().All)
            {
                if (row.Formation == formation)
                {
                    AddPlayer(EndlessConfig.FormationKind(row), row.X, row.Y, row.Stone != 0);
                }
            }
            var openingHand = OpeningHand(formation);
            Run.hand.Add((int)openingHand.Primary);
            Run.hand.Add((int)openingHand.Guard);
            Run.hand.Add((int)openingHand.Ranged);
            // 起手路线从一级开始，避免法师/驻眼棋要先等随机抽中本职形态才具备清潮能力。
            Run.mains[formation] = 1;
            Run.minuteHeart = Run.heart;
            RefreshRules();
            if (!deferFirstSave)
            {
                Save();
            }
        }
        /// <summary>唯一随机入口。存档保存random而不只是seed，恢复后同一选择不能重抽。</summary>
        private int Next(int maximum)
        {
            uint x = Run.random;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            Run.random = x;
            return (int)(x % (uint)maximum);
        }
        /// <summary>添加我方。</summary>
        private EndlessUnit AddPlayer(PieceKind kind, int x, int y, bool stone, bool summoned = false)
        {
            var piece = new Piece(Run.nextId++, PieceCatalog.Get(kind, StarTier.One), GameSide.Player, size: 1);
            // 纸甲祝福与领主“不灭圣体”都改生命上限；新上场的棋子也要吃到，否则滚雪球只对老棋子生效。
            piece.SetRoundHealthScale(PlayerHealthScale());
            if (!Fits(new BoardPos(x, y), piece.Size, GameSide.Player) || !Board.Place(piece, new BoardPos(x, y)))
            {
                throw new InvalidOperationException("无尽初始棋阵占格冲突");
            }
            var unit = new EndlessUnit
            {
                Piece = piece, Stone = stone, Summoned = summoned
            };
            Units.Add(unit);
            return unit;
        }
        /// <summary>棋心是中立目标，不构成炮架/连气。全部放置和移动先拒绝覆盖中央格。</summary>
        private bool Fits(BoardPos position, int size, GameSide side, Piece ignore = null, HashSet<Piece> consumed = null)
        {
            if (position.X <= 4 && position.Y <= 4 && position.X + size > 4 && position.Y + size > 4)
            {
                return false;
            }
            return Board.CanFit(position, size, side, ignore, consumed);
        }
        /// <summary>返回无尽对局的我方数量结果。</summary>
        public int PlayerCount(bool includeSummons = false)
        {
            int count = 0;
            for (int i = 0; i < Units.Count; i++)
            {
                EndlessUnit u = Units[i];
                if (u.Piece.Side == GameSide.Player && !u.Stone && (includeSummons || !u.Summoned))
                {
                    count++;
                }
            }
            return count;
        }
        /// <summary>返回无尽对局的已占用结果。</summary>
        public int Occupied(GameSide side)
        {
            int cells = side == GameSide.Player ? 1 : 0;
            for (int i = 0; i < Units.Count; i++)
            {
                Piece p = Units[i].Piece;
                if (p.Side == side && !Units[i].Outside)
                {
                    cells += p.Size * p.Size;
                }
            }
            return cells;
        }
        /// <summary>沿用已有活跃名单。待结算死亡仍计入，和逐槽读取 active 一致。</summary>
        public int HordeCount()
        {
            return Horde.ActiveCount;
        }
        /// <summary>启动波次。</summary>
        public bool StartWave()
        {
            if (Run.phase != EndlessPhase.Formation && Run.phase != EndlessPhase.Preparation)
            {
                return Reject("当前不在布阵或整备阶段");
            }
            Run.phase = EndlessPhase.Fighting;
            Run.selectedCard = Run.selectedUnit = -1;
            return true;
        }
        /// <summary>返回无尽对局的暂停结果。</summary>
        public bool Pause()
        {
            if (Run.phase == EndlessPhase.Paused)
            {
                Run.phase = Run.previousPhase;
                return true;
            }
            if (Run.phase == EndlessPhase.Result)
            {
                return Reject("本局已结算");
            }
            Run.previousPhase = Run.phase;
            Run.phase = EndlessPhase.Paused;
            return true;
        }

        /// <summary>在暂停页更新震屏偏好并立即供表现读取。隔离局只提交本局状态，方便验证开关而不改玩家设置。</summary>
        public bool SetScreenShake(bool enabled)
        {
            if (Run?.phase != EndlessPhase.Paused)
            {
                return Reject("请在无尽暂停界面修改屏幕抖动");
            }
            if (Run.shake == enabled)
            {
                return true;
            }
            if (!Isolated)
            {
                try
                {
                    if (_visuals != null)
                    {
                        _visuals.Set(_visuals.Choice.WithEnabled(RevVisualMute.Shake, enabled));
                        _visuals.Flush();
                    }
                    else
                    {
                        PlayerPrefs.SetInt(ScreenShakePreferenceKey, enabled ? 1 : 0);
                        PlayerPrefs.Save();
                    }
                }
                catch (PlayerPrefsException error)
                {
                    return Reject("屏幕抖动设置未保存：" + error.Message);
                }
            }
            Run.shake = enabled;
            return true;
        }

        /// <summary>返回无尽对局的重新布阵结果。</summary>
        public bool Rearrange()
        {
            if (Run.phase != EndlessPhase.Fighting || Run.slowMinute == (int)(Run.seconds / V("MinuteSeconds")))
            {
                return Reject("本分钟改阵已用，或当前不在战斗");
            }
            Run.slowMinute = (int)(Run.seconds / V("MinuteSeconds"));
            Run.slowLeft = V("SlowSeconds");
            Run.slowMoves = N("SlowMoves");
            return true;
        }
        /// <summary>布阵、整备与战斗允许选牌和操作棋盘。服务与 HUD 共用，弹窗阶段暂停操作指引。</summary>
        public bool CanArrange()
        {
            return Run != null && (Run.phase == EndlessPhase.Formation || Run.phase == EndlessPhase.Preparation || Run.phase == EndlessPhase.Fighting);
        }
        /// <summary>选择手牌。</summary>
        public bool SelectCard(int index)
        {
            if (!CanArrange() || index < 0 || index >= Run.hand.Count)
            {
                return Reject("现在不能部署这张牌");
            }
            Run.selectedCard = index;
            Run.selectedUnit = -1;
            return true;
        }
        /// <summary>处理落子、点选、升星和玩家主动换格。换格成功后更新占格与静守状态，再通知互动观察者。</summary>
        public bool ClickCell(int x, int y)
        {
            var pos = new BoardPos(x, y);
            if (!pos.IsInside(9))
            {
                return Reject("落点超出棋盘");
            }
            if (!CanArrange())
            {
                return Reject("暂停中不能操作棋盘");
            }
            if (Run.selectedCard >= 0)
            {
                Piece mergeTarget = Board.GetPiece(pos);
                if (mergeTarget == null)
                {
                    return Deploy(Run.selectedCard, pos);
                }
                if (Run.selectedCard < Run.hand.Count && CanMergeCardInto(mergeTarget, (PieceKind)Run.hand[Run.selectedCard]))
                {
                    return MergeWithCard(mergeTarget);
                }
                // 选着手牌却点了一枚不能合星的棋子：玩家的意图是“改去操作这枚棋子”。
                // 以前这里直接走合星并失败，选牌状态没清掉，棋子既选不中也显示不出移动范围。
                // 现在放下手牌，落到下面的“选中己方棋子”分支；点到敌人/棋心则保持选牌并给出原因。
                if (mergeTarget.Side != GameSide.Player)
                {
                    return Reject("这里不能部署，点空位落子或点同名未满星棋子升星");
                }
                Run.selectedCard = -1;
            }
            Piece at = Board.GetPiece(pos);
            if (at != null && at.Side == GameSide.Player)
            {
                Run.selectedUnit = at.Id;
                return true;
            }
            EndlessUnit unit = Find(Run.selectedUnit);
            if (unit == null || !Fits(pos, unit.Piece.Size, GameSide.Player, unit.Piece))
            {
                return Reject("先选择己方棋，再点击空位；棋心不可覆盖");
            }
            RememberEyes();
            if (!Board.Move(unit.Piece, pos))
            {
                return Reject("落点非法或棋子处于锁定状态");
            }
            // 主动换格会中断静守。先刷新新位置的气眼，再按实战时钟重新开始计时。
            Run.selectedUnit = -1;
            RefreshRules();
            unit.StationarySince = Run.seconds;
            unit.SteadyShield = false;
            ApplyBrokenEyeBonus();
            RevEvent.DispatchEvent(Events.EndlessPlayerBoardAction, this);
            return true;
        }
        /// <summary>先验证空格，优先升星同名主力。新部署提交占格与手牌后通知互动观察者。</summary>
        private bool Deploy(int index, BoardPos pos)
        {
            if (index < 0 || index >= Run.hand.Count)
            {
                return Reject("棋盘放满了，把牌放到同名棋子上可以升星");
            }
            if (!Fits(pos, 1, GameSide.Player))
            {
                return Reject("此格不可部署");
            }
            // 坐标与牌号校验通过后先看同名升星机会，成功升星与直接部署由各自入口消耗一张牌。
            PieceKind kind = (PieceKind)Run.hand[index];
            EndlessUnit upgrade = RandomCardTarget(kind);
            if (upgrade != null)
            {
                return UpgradeWithCard(index, upgrade);
            }
            EndlessUnit placed = AddPlayer(kind, pos.X, pos.Y, false);
            // 新棋入盘后才扣除对应手牌，再刷新气眼并发出棋盘操作回执。
            Run.hand.RemoveAt(index);
            Run.selectedCard = -1;
            CardPlaySerial++;
            LastCardAction = "Deploy";
            LastCardTarget = placed.Piece.Id;
            RefreshRules();
            RevEvent.DispatchEvent(Events.EndlessPlayerBoardAction, this);
            return true;
        }
        /// <summary>Id来自本局实体注册表，死亡/升星移除时同步失效，不扫描整个演员名单。</summary>
        public EndlessUnit Find(int id)
        {
            return Units.Find(id);
        }
        /// <summary>刷新规则。</summary>
        private void RefreshRules()
        {
            // 气眼由占格决定，只在盘面版本变化时刷新，普通扣血可以复用上次结果。
            if (_ruleVersion == Board.TopologyVersion)
            {
                return;
            }
            GoRules.Evaluate(Board);
            _ruleVersion = Board.TopologyVersion;
        }
        /// <summary>把冲击操作交给 ImpactFx，复用无尽对局的原有处理。</summary>
        private void Impact(Vector2 from, Vector2 to, int route, float radius = 0, Piece source = null)
        {
            ImpactFx(from, to, route, radius, source == null ? 0 : source.Id, source == null ? PieceKind.Swordman : source.Def.Kind, source != null, 0);
        }
        /// <summary>完整版回执：可以单独指定外观棋种（组合技的弹道/范围没有出手棋子）和组合技编号。</summary>
        private void ImpactFx(Vector2 from, Vector2 to, int route, float radius, int sourceId, PieceKind kind, bool hasKind, int combo)
        {
            int serial = ++_impactSerial;
            Impacts[serial % Impacts.Length] = new EndlessImpact
            {
                serial = serial, from = from, to = to, route = route, time = Run.seconds, radius = radius,
                sourceId = sourceId, sourceKind = kind, hasKind = hasKind, combo = combo
            };
        }
        /// <summary>
        /// 记一条伤害数字。调用方必须已经把血扣完，这里只抄结果；0 伤害（被挡、溢出）不显示。
        /// </summary>
        private void ReportDamage(int target, Vector2 position, float damage, GameSide side, BattleDamageKind kind = BattleDamageKind.Normal)
        {
            int shown = Mathf.CeilToInt(damage);
            if (shown <= 0)
            {
                return;
            }
            int serial = ++DamageSerial;
            DamageReceipts[serial % DamageReceipts.Length] = new EndlessDamageReceipt
            {
                serial = serial, target = target, damage = shown, position = position, side = side, kind = kind
            };
            RevEvent.DispatchEvent<YayaCombatFact>(Events.YayaCombatObserved, new YayaCombatFact(2, side, shown));
        }
        /// <summary>记一条死亡。只在真正死亡处调用；三合一吃掉、进盘转身份都不算死亡。</summary>
        private void ReportDeath(int id, Vector2 position, bool horde)
        {
            // 仍在Units移除前取得身份；外围敌潮必为敌方，三合一和主动拆子不会走此出口。
            GameSide side = horde ? GameSide.Enemy : Units.Find(id).Piece.Side;
            RevEvent.DispatchEvent<YayaCombatFact>(Events.YayaCombatObserved, new YayaCombatFact(2, side, 0, side == GameSide.Enemy ? 1 : 0, side == GameSide.Player ? 1 : 0));
            int serial = ++DeathSerial;
            DeathReceipts[serial % DeathReceipts.Length] = new EndlessDeathReceipt
            {
                serial = serial, id = id, position = position, horde = horde
            };
        }
        /// <summary>
        /// 外围敌人的出生槽：左右两侧交替，九行按步长 4 轮转（0,4,8,3,7,2,6,1,5…）。
        /// 这样连续刷出的敌人在两侧九条横线上均匀铺开，不会扎堆在中间几行；
        /// 步长 4 与 9 互质，每 18 只正好把两侧 18 个出生口各用一次。
        /// 这是棋盘结构（9 行、左右两侧），不是策划数值，所以不进表。
        /// </summary>
        private void NextLane(out int gate, out int row)
        {
            int slot = Run.laneCursor++;
            gate = slot & 1;
            row = (slot >> 1) * 4 % 9;
        }
        /// <summary>
        /// 绿色落子提示用：当前选中的手牌或棋子能不能落到这一格。
        /// 和 ClickCell 走同一套判断（占格、棋心、人口/占地上限、同名升星），保证“亮的格子点下去一定成功”。
        /// 只读查询，不改任何状态。
        /// </summary>
        public bool CanPlaceAt(int x, int y)
        {
            if (Run == null || !CanArrange())
            {
                return false;
            }
            var pos = new BoardPos(x, y);
            if (Run.selectedCard >= 0 && Run.selectedCard < Run.hand.Count)
            {
                Piece at = Board.GetPiece(pos);
                if (at != null)
                {
                    // 点同名一星棋子可以升星（规则见 MergeWithCard：还需要场上另一枚同名一星），六章同样把这类格子点亮。
                    return CanMergeCardInto(at, (PieceKind)Run.hand[Run.selectedCard]);
                }
                return Fits(pos, 1, GameSide.Player);
            }
            EndlessUnit unit = Find(Run.selectedUnit);
            if (unit == null)
            {
                return false;
            }
            // 选中棋子自己脚下也点亮，和六章“已选中的棋子格子高亮”一致。
            return unit.Piece.Pos.Equals(pos) || Fits(pos, unit.Piece.Size, GameSide.Player, unit.Piece);
        }
        /// <summary>一张同名手牌可升级一个未满星主力；不再要求第二个场上伙伴，不消费其它棋子。</summary>
        private bool CanMergeCardInto(Piece target, PieceKind card)
        {
            EndlessUnit actor = target == null ? null : Find(target.Id);
            return actor != null && !actor.Stone && !actor.Summoned && target.IsAlive && target.Side == GameSide.Player && target.Def.Kind == card && target.Def.Star < StarTier.Three;
        }
        /// <summary>添加积分。</summary>
        private void AddScore(long value)
        {
            if (!Run.scoreStopped && value > 0)
            {
                Run.score = value > long.MaxValue - Run.score ? long.MaxValue : Run.score + value;
            }
        }
        /// <summary>离场先收齐已提交的磁盘任务，再释放当前棋局和所有战斗数据。</summary>
        public void Dispose()
        {
            _visuals = null;
            Clear();
        }
        /// <summary>新局、读档和离场先结清此前检查点及隔离试验，再重置棋盘、回执与缓存。</summary>
        private void Clear()
        {
            ResetRunCheckpointState();
            LastError = string.Empty;
            Units.Clear();
            World?.Horde.Clear();
            Board.Reset();
            ClearMarchBlockers();
            _ruleVersion = -1;
            _impactSerial = 0;
            Array.Clear(Impacts, 0, Impacts.Length);
            DamageSerial = DeathSerial = 0;
            ComboCasts = 0;
            CardPlaySerial = 0;
            LastCardAction = "";
            LastCardTarget = 0;
            Banner = MajorBanner = MajorBannerColor = "";
            BlockSerial = 0;
            _shieldCount = -1;
            System.Array.Clear(ShieldZone, 0, ShieldZone.Length);
            ShieldZoneVersion++;
            Array.Clear(DamageReceipts, 0, DamageReceipts.Length);
            Array.Clear(DeathReceipts, 0, DeathReceipts.Length);
            _rankSource = null;
#if UNITY_5_3_OR_NEWER
            _offeredRun = null;
            _blockerDraft.Clear();
            _blockerDraft.Cost.Reset();
            MarchCost.Reset();
            CoverageCost.Reset();
            _rayDraft.Cost.Reset();
            _rayDraft.Version = -1;
#endif
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ReusedMarchSlots = ImmediateMarchSlots = 0;
            InvalidMarchSlots = 0;
#endif
            TickCount = 0;
            TickMilliseconds = MaxTickMilliseconds = 0;
            _saveAtStepEnd = false;
            _preserveRunBackup = false;
            _awaitingFirstSave = false;
            RunSavePending = RecordSavePending = false;
            _targets.Clear();
            _consumed.Clear();
            _partnerCounts.Clear();
            _partnerStamp = default;
            Run = null;
            World = new EndlessEcsWorld(0);
        }
    }
}
