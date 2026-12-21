// ============================================================
// EndlessArena.CombatFx.cs —— 无尽战斗反馈，全部复用六章的资源（新手先读这段）
//
// 【职责】
// EndlessService 只算伤害，并把“谁打了谁、打掉多少血、谁死了”写进三个环形回执缓冲：
//   Impacts（攻击/范围）、DamageReceipts（伤害数字）、DeathReceipts（死亡）。
// 这个文件每帧读取新回执，用六章同一套池对象播出来：
//   - 弹道 / 近战斩击 / 火水圣光范围 / 伤害数字 / 攻击口号 → BattleEffectView（Effects/Combat/BattleEffect）；
//   - 出生燃烧 / 升星雷暴 / 死亡溶解 → PieceView 自带的 ArcanePiece Shader 效果；
//   - 文案、字号、颜色 → BattleText 表（Excel），和六章完全一致。
// 通用反馈复用六章资源；无尽专属升级高亮与刺客剑气使用共享Shader批量网格，不复制通用池或结算规则。
//
// 【为什么要预算】
// 无尽一屏可能有上百只敌人，每次命中都播特效会把手机拖垮。这里沿用六章 BoardView 的上限：
// 弹道 35、近战 16、文字 20（口号最多 7）、每帧最多新出 8 个数字。超出时只是少画一个，
// 伤害早已在服务里结算完毕，少画不会少扣血，也不会重复扣血。
//
// 【尺寸为什么能对上】
// BattleEffectView 按六章格宽 Consts.CellSize（1.15）设计尺寸，无尽棋盘每格 1。
// 所以特效统一挂在一个缩放为 1/1.15 的子节点 _fxRoot 下：位置仍写世界坐标，尺寸自动缩到无尽格子大小。
//
// 【生命周期】
// 所有异步取池都带 _fxGeneration 版本号；退出无尽时版本号 +1，迟到的回调发现版本不对就把对象还回池。
// ============================================================
using System.Collections.Generic;
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式场地中的战斗特效相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessArena : IRevFrameWork
    {
        // 以下是渲染预算，不是战斗数值，所以不进表。无尽要“满屏弹幕”，在六章（弹道35/近战16/文字20）基础上适度放宽；
        // 仍然有上限并且全部走对象池，超出只少画、不少算伤害。改动后需重新测帧时间（见 EndlessArena.Metrics）。
        /// <summary>满画质和关键棋心弹道共用的活动上限，按同一套对象池核算。</summary>
        private const int MaxProjectiles = 48;
        /// <summary>上限近战效果的统一取值，在无尽场地表现内复用。</summary>
        private const int MaxMeleeEffects = 24;
        /// <summary>同时播放的范围特效（火环/圣光/水波/重剑）上限。</summary>
        private const int MaxPatterns = 16;
        /// <summary>上限飘动文字的统一取值，在无尽场地表现内复用。</summary>
        private const int MaxFloatingTexts = 24;
        /// <summary>上限攻击文字的统一取值，在无尽场地表现内复用。</summary>
        private const int MaxAttackTexts = 7;
        /// <summary>每帧最多新出几个伤害数字；齐射时分几帧出完，不会一帧爆几十个字。</summary>
        private const int MaxTextsPerFrame = 8;
        /// <summary>待显示数字的上限（81 = 盘内格数，外加外围同目标会合并），满了就丢掉新的，不无限排队。</summary>
        private const int MaxPendingTexts = 81;
        /// <summary>同时溶解的尸体上限（含盘内棋子和外围杂兵）。</summary>
        private const int MaxCorpses = 24;
        /// <summary>同时播放出生燃烧的外围杂兵上限。</summary>
        private const int MaxHordeBirths = 16;
        /// <summary>杂兵出生燃烧跟随时长，略长于 PieceView 的 1.35 秒燃烧动画，让火完整烧完再换回批量网格。</summary>
        private const float HordeBirthSeconds = 1.4f;
        /// <summary>同一棋子两次口号的最短间隔、全场口号的最短间隔、待显示数字的过期时间（秒，纯表现节奏）。</summary>
        private const float AttackTextCooldown = .65f, AttackTextInterval = .12f, PendingTextLife = 1.2f;

        /// <summary>BattleEffectView 的五种用法；下标用于 _pendingFx / _activeFx。</summary>
        private enum FxKind
        {
            /// <summary>表示特效种类的弹道取值。</summary>
            Projectile,
            // 表示特效种类的近战取值。
            Melee,
            // 表示特效种类的形态取值。
            Pattern,
            // 表示特效种类的伤害取值。
            Damage,
            // 表示特效种类的攻击取值。
            Attack
        }
        /// <summary>一次特效请求的值类型快照；异步加载期间不持有任何棋子对象。</summary>
        private struct FxRequest
        {
            /// <summary>记录特效请求采用的分类，供后续分支选择。</summary>
            public FxKind Kind;
            /// <summary>保存起点，供无尽场地表现读取；保存终点，供无尽场地表现读取。</summary>
            public Vector3 From, To;
            /// <summary>保存棋子，供无尽场地表现读取。</summary>
            public PieceKind Piece;
            /// <summary>保存阵营，供无尽场地表现读取。</summary>
            public GameSide Side;
            /// <summary>保存半径，供无尽场地表现读取；保存伤害，供无尽场地表现读取。</summary>
            public int Radius, Damage;
            /// <summary>保存伤害类型，供无尽场地表现读取。</summary>
            public BattleDamageKind DamageKind;
            /// <summary>负责显示的文字控件。</summary>
            public BattleText Text;
        }
        /// <summary>同目标同类伤害在同一小段时间内合并成一个数字（与六章一致），只存快照值。</summary>
        private struct PendingText
        {
            /// <summary>保存键，供无尽场地表现读取。</summary>
            public long Key;
            /// <summary>保存伤害，供无尽场地表现读取。</summary>
            public int Damage;
            /// <summary>保存位置，供无尽场地表现读取。</summary>
            public Vector3 Position;
            /// <summary>保存阵营，供无尽场地表现读取。</summary>
            public GameSide Side;
            /// <summary>记录待处理文字采用的分类，供后续分支选择。</summary>
            public BattleDamageKind Kind;
            /// <summary>无尽场地表现用来判定已创建时刻的时间点。</summary>
            public float CreatedAt;
        }

        /// <summary>特效挂点，缩放 1/1.15，见文件头说明。随竞技场一起复用，只创建一次。</summary>
        private Transform _fxRoot;
        /// <summary>本局已从 RevPool 借到的待用槽，至多占用预热额度；离场统一交还。</summary>
        private readonly BattleEffectView[] _standby = new BattleEffectView[MaxProjectiles];
        /// <summary>待用栈的有效前缀，已播放的对象只属于活动集合。</summary>
        private int _standbyCount;
        /// <summary>缓存完成回调，避免每发临时生成一个委托。</summary>
        private System.Func<BattleEffectView, bool> _keepEffect;
        /// <summary>按同一轮命中回执、精确飞行时长共享进度；不绑定伤害逻辑。</summary>
        private readonly BattleEffectView.FlightSet _flights = new BattleEffectView.FlightSet();
        /// <summary>只有同步消费本批命中时才能合并飞行动画。冷资源到达仍单发播放。</summary>
        private bool _readingVolley;
        /// <summary>只在编辑器隔离对照中切换。恢复正式路径时不重播或补发正在飞行的箭。</summary>
        private bool _referenceFx;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本局避免再次向共享池取用的次数。</summary>
        private int _standbyHits;
        /// <summary>同一轮读到的全部效果启动耗时，含同步交付，排除异步等待。</summary>
        private long _launchTicks;
        /// <summary>实际装配的反馈请求数。用作比较平均耗时的分母。</summary>
        private int _launchCount;
#endif

        /// <summary>只持有本场地的补充任务，独立于首击准备与真实反馈。退场不跨租期执行。</summary>
        private BurstRefill _refill;

        /// <summary>只在实际借用出现缺口后补充少量隐藏对象，不读取或改写战斗事件。</summary>
        private sealed class BurstRefill : IRevFrameWork
        {
            /// <summary>场地独占任务，调度器只暂存当帧引用。</summary>
            private readonly EndlessArena _owner;
            /// <summary>缓存检查方法，申报时不捕获场地闭包。</summary>
            private readonly System.Func<bool> _valid;
            /// <summary>取用与隐藏合成一个不可分步骤，独立估算耗时。</summary>
            private readonly RevSliceCost _cost = new RevSliceCost();
            /// <summary>报名时的特效生命周期。</summary>
            private int _generation;
            /// <summary>仅记最近八帧以内的缺口，最多四份。</summary>
            internal readonly RevBurstReserve Demand = new RevBurstReserve();
            /// <summary>本局真正放入备用池的额外对象数。</summary>
            internal int Filled;

            /// <summary>每次进入场地创建一次，离场释放。</summary>
            internal BurstRefill(EndlessArena owner)
            {
                _owner = owner;
                _valid = Valid;
            }

            /// <summary>只使用原有容量，已播放和正在异步借用的数量也占预算。</summary>
            private int Missing(EndlessRun run)
            {
                int limit = Mathf.Min(_owner._warmEffectCount, OrdinaryProjectileCapacity(run.lowEffects));
                for (int i = 0; i < _owner._activeFx.Length; i++)
                {
                    limit -= _owner._activeFx[i].Count + _owner._pendingFx[i];
                }
                return Demand.Demand(Time.frameCount, _owner._standbyCount, limit);
            }

            /// <summary>本帧仍在发射时不抢占创建时间，首击交接完成后才允许低优先级补充。</summary>
            internal void Offer(EndlessRun run)
            {
                if (Demand.Remaining == 0)
                {
                    return;
                }
                if (_owner._referenceFx || run.phase != EndlessPhase.Fighting || _owner._firstTarget > 0)
                {
                    Demand.Reset();
                    return;
                }
                int left = Missing(run);
                if (left > 0)
                {
                    _generation = _owner._fxGeneration;
                    RevFrameScheduler.Shared.Offer(Time.frameCount, this, _cost, RevFramePriority.Speculative, 8, left, 1, .18, _valid);
                }
            }

            /// <summary>派发时再次确认场地、阶段、画质上限与当前备用量。暂停后不延续预测。</summary>
            private bool Valid()
            {
                var run = RevServices.Get<EndlessService>()?.Run;
                if (_owner == null || !_owner._active || !_owner._fxBegun || !_owner.isActiveAndEnabled ||
                    _owner._fxGeneration != _generation || _owner._referenceFx || run?.phase != EndlessPhase.Fighting ||
                    RevServices.Get<RevGame.Flow.GameFlow>()?.IsGameplayBlocked != false || RevUI.Get<EndlessHudPanel>()?.LandscapeBusy == true)
                {
                    Demand.Reset();
                    return false;
                }
                return Missing(run) > 0;
            }

            /// <summary>只借已加载资源。接管失败当场归还，准备失败不触发加载，不补播旧攻击。</summary>
            public bool Step()
            {
                if (GamePoolRequests.TryGetReady<BattleEffectView>(out var item, _owner._fxRoot) && item != null)
                {
                    if (_owner.KeepEffect(item))
                    {
                        Filled++;
                        return true;
                    }
                    RevPool.Return(item, 0);
                }
                Demand.Reset();
                return true;
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本局死亡、攻击与受击在原消费点前的最大序号差。</summary>
        private int _deathPeak;
        /// <summary>攻击环在读取前观察到的最大批量。</summary>
        private int _impactPeak;
        /// <summary>受击环在读取前观察到的最大批量，包含静音消费。</summary>
        private int _damagePeak;
        /// <summary>最近完成三类回执读取的显示帧，负数表示本局尚未消费。</summary>
        private int _feedbackFrame;
        /// <summary>本局超过环容量的序号数，含主动静音之前的输入。</summary>
        private long _ringOverwritten;
        /// <summary>原文字合并表在挑选显示项之前的最大长度。</summary>
        private int _textPeak;

        /// <summary>只读观察环中本批新消息，不移动消费位置。序号回退视为换局。</summary>
        private void ObserveRing(int latest, int read, int capacity, ref int peak)
        {
            int incoming = Mathf.Max(0, latest - read);
            peak = Mathf.Max(peak, incoming);
            _ringOverwritten += Mathf.Max(0, incoming - capacity);
        }
#endif

        /// <summary>同一场景内接回已播完的原实例，保留父级和资源租约。容量不足时照常交回 RevPool。</summary>
        private bool KeepEffect(BattleEffectView effect)
        {
            if (!_active || !_fxBegun || _referenceFx || _standbyCount >= _warmEffectCount ||
                effect == null || !effect.gameObject.activeSelf)
            {
                return false;
            }
            effect.HideStandby();
            _standby[_standbyCount++] = effect;
#if UNITY_EDITOR
            _heldForCheck++;
#endif
            return true;
        }

        /// <summary>先摘下槽位再复用。被外部销毁的对象不能挡住正常取池路径。</summary>
        private BattleEffectView TakeStandby()
        {
            while (_standbyCount > 0)
            {
                var item = _standby[--_standbyCount];
                _standby[_standbyCount] = null;
#if UNITY_EDITOR
                _heldForCheck--;
#endif
                if (item != null)
                {
                    return item;
                }
            }
            return null;
        }

        /// <summary>域关闭和开始原路径对照前，成对归还本局持有的所有备用对象。</summary>
        private void ReleaseStandby()
        {
            while (_standbyCount > 0)
            {
                var item = TakeStandby();
                if (item != null)
                {
                    RevPool.Return(item, 0);
                }
            }
        }

#if UNITY_EDITOR
        /// <summary>所有存活竞技场当前占用的备用槽，返回大厅后必须为零。</summary>
        private static int _heldForCheck;
        /// <summary>供隔离测试确认离场后已归还本局借用。</summary>
        internal static int HeldForCheck => _heldForCheck;

        /// <summary>只在独立性能场景切换借用和时钟策略，其他预算、素材、伤害与排序不变。</summary>
        internal void SetVolleyReference(bool reference)
        {
            _referenceFx = reference;
            if (reference)
            {
                _refill?.Demand.Reset();
                ReleaseStandby();
            }
        }

        /// <summary>精确逻辑步终点的累计次数，避免窗口外截图时间不同导致多统计若干发。</summary>
        internal string VolleyReceipt()
        {
            return System.FormattableString.Invariant($"齐射|申请={_launchCount}|耗时微秒={_launchTicks * 1000000d / System.Diagnostics.Stopwatch.Frequency:F2}|复用={_standbyHits}|合并={_flights.Shared}|弹道={_fxShown[0]}|近战={_fxShown[1]}|范围={_fxShown[2]}|伤害字={_fxShown[3]}|口号={_fxShown[4]}");
        }
#endif

        /// <summary>整备期间同时借出多个实例，避免反复预热同一个对象。退出和提前开战时全部归还。</summary>
        private readonly Component[] _warmFeedback = new Component[MaxProjectiles + MaxCorpses + MaxHordeBirths];
        /// <summary>先准备弹道，余下的槽位给敌人出生和溶解共用的棋子视图。</summary>
        private int _warmEffectCount;
        /// <summary>目标数为零表示停止借用，剩余实例按帧归还。</summary>
        private int _warmTarget;
        /// <summary>当前由预热流程暂借的数量，不计入真实战斗表现。</summary>
        private int _warmHeld;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本局实际同时借到的最大数量，便于区分完整预热和提前开战。</summary>
        private int _warmPeak;
        /// <summary>最重一批预热的墙钟毫秒数，包含借出或归还。</summary>
        private double _warmMaxMs;
#endif

        /// <summary>只安排入场后的第一次整备。沿用机型和低特效额度，不扩大共享池容量。</summary>
        internal void ScheduleFeedbackWarmup(EndlessRun run)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
#if UNITY_EDITOR
            OpeningTrace.Mark(1);
#endif
            _warmPeak = 0;
            _warmMaxMs = 0;
#endif
            _openingBudget.Reset();
            _fighting = _recipeTurn = false;
            _recipe = _atStart = _notReady = _firstTarget = 0;
            _warmTarget = 0;
            if (run == null || run.phase != EndlessPhase.Formation)
            {
                return;
            }
            int budget = OrdinaryProjectileCapacity(run.lowEffects);
            _warmEffectCount = Mathf.Min(budget, RevPool.MaxIdlePerPool);
            // 标准首批最多补到实测三十二个，不提高机型本身的表现上限。
            _firstTarget = Mathf.Min(_warmEffectCount, 32);
            // 出生和溶解可能同帧交叠。240 敌首波实测最多额外借用 36 份，低档按弹道比例缩减。
            int pieces = Mathf.Min(36, MaxHordeBirths + MaxCorpses) * budget / MaxProjectiles;
            _warmTarget = _warmEffectCount + Mathf.Min(pieces, RevPool.MaxIdlePerPool);
        }

        /// <summary>入场一次的预算记录。战斗可以立即开始，不等待后台准备。</summary>
        private readonly RevDeadlineSlice _openingBudget = new RevDeadlineSlice();
        /// <summary>试播时钟独立于真实回执，准备结束后清空所有成员。</summary>
        private readonly BattleEffectView.FlightSet _previewFlights = new BattleEffectView.FlightSet();
        /// <summary>下一个待处理的显示配方。</summary>
        private int _recipe;
        /// <summary>已经离开布阵，之后只补首批刚需，不继续占用额外棋子。</summary>
        private bool _fighting;
        /// <summary>首次交火前最多补到这里，始终受原有效容量限制。</summary>
        private int _firstTarget;
        /// <summary>离开整备时实际备好的表现对象数。</summary>
        private int _atStart;
        /// <summary>首轮补齐截止时间，使用本局逻辑秒；真实命中提前到达时立即结束。</summary>
        private float _deadline;
        /// <summary>取池失败只暂停本次尝试，记录失败次数供退出后排查。</summary>
        private int _notReady;
        /// <summary>下一次是否轮到准备一条配方，数量储备不被单个不可用资源饿死。</summary>
        private bool _recipeTurn;

        /// <summary>超过首批刚需的备用量排在战斗准备之后，单独预测取池成本。</summary>
        private readonly RevSliceCost _reserveCost = new RevSliceCost();
        /// <summary>缓存本场地的有效性检查，避免逐帧捕获局面。</summary>
        private System.Func<bool> _reserveValid;
        /// <summary>备用任务只认申报时的特效租期。</summary>
        private int _reserveGeneration;

        /// <summary>战斗已经开始、退场、换景或测试限额生效时，停止额外取用，不推迟正式接管。</summary>
        private bool CanPrepareReserve()
        {
            return this != null && _active && isActiveAndEnabled && _fxBegun && _reserveGeneration == _fxGeneration &&
                !_fighting && _warmTarget > _warmHeld && RevServices.Get<EndlessService>()?.Run?.phase == EndlessPhase.Formation &&
                RevServices.Get<RevGame.Flow.GameFlow>()?.IsGameplayBlocked == false && RevUI.Get<EndlessHudPanel>()?.LandscapeBusy != true;
        }

        /// <summary>离开布阵后，在首次回执到来前继续填缺口。每个动作都受原有全局预算约束。</summary>
        private void WarmFeedbackSlice(EndlessService service)
        {
            var run = service.Run;
            bool arranging = run.phase == EndlessPhase.Formation;
            if (arranging)
            {
                // 整备期只执行原有取还对象。不在布阵时启动动画、写字形或准备脚本入口。
                if (_warmTarget == 0 && _warmHeld == 0)
                {
                    return;
                }
#if UNITY_EDITOR
                if (_warmTarget > 0 && OpeningTrace.Limit >= 0 && _warmHeld >= OpeningTrace.Limit)
                {
                    return;
                }
#endif
                if (_warmTarget > 0 && _warmHeld >= _firstTarget)
                {
                    // 不改变原有池上限。首批之外的对象可以少借，退出和开战仍在原位置归还。
                    _reserveValid ??= CanPrepareReserve;
                    _reserveGeneration = _fxGeneration;
                    RevFrameScheduler.Shared.Offer(Time.frameCount, this, _reserveCost, RevFramePriority.Speculative, 8,
                        _warmTarget - _warmHeld, 4, .5, _reserveValid);
                }
                else
                {
                    _openingBudget.Pump(Time.frameCount, this, _warmTarget > 0 ? _warmTarget - _warmHeld : _warmHeld, 1, 4, 1);
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                _warmPeak = Mathf.Max(_warmPeak, _warmHeld + _standbyCount);
                _warmMaxMs = _openingBudget.PeakMs;
#endif
                return;
            }
            if (!_fighting)
            {
                _fighting = true;
                _atStart = _standbyCount + Mathf.Min(_warmHeld, _warmEffectCount);
                // 已到位的对象按原所有权交接。暂停和退场不会在过期的局面补工作。
                ReturnWarmFeedback();
                _deadline = run.seconds + 3f;
                if (!_referenceFx && _standbyCount < _firstTarget)
                {
                    _warmTarget = _firstTarget;
                }
            }
            if (run.phase != EndlessPhase.Fighting || run.seconds >= _deadline ||
                service.ImpactSerial != _impactRead || service.DamageSerial != _damageRead || _referenceFx)
            {
                _warmTarget = 0;
                _firstTarget = 0;
                return;
            }
            int left = _firstTarget - _standbyCount;
            int recipes = BattleEffectView.OpeningSteps - _recipe;
#if UNITY_EDITOR
            recipes += OpeningEditorMethods.HordeLeft;
#endif
            if (left <= 0 && recipes <= 0)
            {
                _firstTarget = _warmTarget = 0;
                return;
            }
            // 用逻辑时间估计剩余的保守机会数。紧急时仍受共享余量约束。
            int frames = Mathf.Clamp(Mathf.CeilToInt((_deadline - run.seconds) * 5f), 1, 12);
            try
            {
                _openingBudget.Pump(Time.frameCount, this, Mathf.Max(0, left) + recipes, frames, 4, .55);
            }
            catch (System.Exception error)
            {
                _firstTarget = 0;
                ReturnWarmFeedback();
                RevLog.Warn("首轮准备已停止 " + error.Message, "RevGame");
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _warmPeak = Mathf.Max(_warmPeak, _warmHeld + _standbyCount);
            _warmMaxMs = _openingBudget.PeakMs;
#if UNITY_EDITOR
            OpeningTrace.Work(_recipe, _openingBudget.PeakMs, _openingBudget.TotalMs, _openingBudget.MissedFrames);
#endif
#endif
        }

        /// <summary>每次只准备一个实例或一种真实显示路径。已出手的特效永远不参加试播。</summary>
        bool IRevFrameWork.Step()
        {
#if UNITY_EDITOR
            if (_fighting && _standbyCount >= _firstTarget && OpeningEditorMethods.Next(true))
            {
                return true;
            }
#endif
            _recipeTurn = _fighting && !_recipeTurn;
            if (_fighting && _recipe < BattleEffectView.OpeningSteps && (_recipeTurn || _standbyCount >= _firstTarget))
            {
                var preview = _standbyCount > 0 ? _standby[_standbyCount - 1] : null;
                if (preview != null)
                {
                    if (preview.PrepareOpening(_recipe, PieceKind.Archer, null, _previewFlights))
                    {
                        _recipe++;
                    }
                    return true;
                }
            }
            if (_fighting)
            {
                if (_standbyCount >= _firstTarget)
                {
                    return true;
                }
                if (GamePoolRequests.TryGetReady<BattleEffectView>(out var extra, _fxRoot) && extra != null)
                {
                    if (!KeepEffect(extra))
                    {
                        RevPool.Return(extra, 0);
                        return true;
                    }
                    return false;
                }
                _notReady++;
                return true;
            }
            if (_warmTarget == 0)
            {
                if (_warmHeld > 0)
                {
                    ReturnOneWarmFeedback();
                }
                return _warmHeld == 0;
            }
#if UNITY_EDITOR
            if (OpeningTrace.Limit >= 0 && _warmHeld >= OpeningTrace.Limit)
            {
                return true;
            }
#endif
            Component item;
            if (_warmHeld < _warmEffectCount)
            {
                GamePoolRequests.TryGetReady<BattleEffectView>(out var effect, _fxRoot);
                item = effect;
            }
            else
            {
                GamePoolRequests.TryGetReady<PieceView>(out var piece, transform);
                item = piece;
            }
            if (item == null)
            {
                _notReady++;
                return true;
            }
            _warmFeedback[_warmHeld++] = item;
            if (item is BattleEffectView view && !_referenceFx)
            {
                // 预热时就隐藏所有绘制层，开战后无需再激活整棵对象树。
                view.HideStandby();
            }
            else
            {
                item.gameObject.SetActive(false);
            }
            if (_warmHeld >= _warmTarget)
            {
                _warmTarget = 0;
                return true;
            }
            return false;
        }

        /// <summary>先清暂借槽位再通知对象池，避免回收回调重复处理同一实例。</summary>
        private void ReturnOneWarmFeedback()
        {
            Component effect = _warmFeedback[--_warmHeld];
            _warmFeedback[_warmHeld] = null;
            if (effect is BattleEffectView view && KeepEffect(view))
            {
                return;
            }
            if (effect != null)
            {
                RevPool.Return(effect, 0);
            }
        }

        /// <summary>取消未完成的整备，清理时不依赖后续 Update。</summary>
        private void ReturnWarmFeedback()
        {
            _warmTarget = 0;
            while (_warmHeld > 0)
            {
                ReturnOneWarmFeedback();
            }
        }

        /// <summary>异步回调版本号：退出时 +1，旧回调只能还池。</summary>
        private int _fxGeneration;
        /// <summary>本次租用是否已经对齐过回执序号；回池时清零，下次进入重新对齐。</summary>
        private bool _fxBegun;
        /// <summary>三种回执各自读到的序号。</summary>
        private int _impactRead, _damageRead, _deathRead;
        /// <summary>正在播放的特效，按用途分组计数；退出时全部还池。</summary>
        private readonly HashSet<BattleEffectView>[] _activeFx =
        {
            new HashSet<BattleEffectView>(), new HashSet<BattleEffectView>(), new HashSet<BattleEffectView>(),
            new HashSet<BattleEffectView>(), new HashSet<BattleEffectView>()
        };
        /// <summary>已申请但池对象还没到手的数量；异步未完成也要占预算，否则加载完的那帧会突然冒出一大批。</summary>
        private readonly int[] _pendingFx = new int[5];
        /// <summary>范围特效需要每帧推进关键帧（六章由 BoardView 推进，这里由竞技场推进）。</summary>
        private readonly List<BattleEffectView> _patterns = new List<BattleEffectView>(MaxPatterns);
        /// <summary>保存待处理文字的键值映射，供无尽场地表现按键重复查询。</summary>
        private readonly Dictionary<long, PendingText> _pendingTexts = new Dictionary<long, PendingText>(MaxPendingTexts);
        /// <summary>收集无尽场地表现当前使用的已到期文字条目。</summary>
        private readonly List<long> _expiredTexts = new List<long>(MaxPendingTexts);
        /// <summary>本帧选出的最老 8 条数字，固定数组，不每帧 new。</summary>
        private readonly PendingText[] _textBatch = new PendingText[MaxTextsPerFrame];
        /// <summary>每个出手棋子上次喊口号的时间，防同一棋子刷屏。</summary>
        private readonly Dictionary<int, float> _attackTextAt = new Dictionary<int, float>(81);
        /// <summary>九种棋子的口号配置，首次用到时从 BattleText 表取并缓存，避免每次拼字符串查表。</summary>
        private readonly BattleText[] _attackTexts = new BattleText[9];
        /// <summary>保存攻击文字已就绪的一组值，由无尽场地表现按索引使用。</summary>
        private readonly bool[] _attackTextLoaded = new bool[9];
        /// <summary>无尽场地表现用来判定下一个攻击文字时刻的时间点。</summary>
        private float _nextAttackTextAt;
        /// <summary>文字前后顺序，越新越靠前（与六章 SetTextOrder 一致）。</summary>
        private int _textOrder;
        /// <summary>本帧死亡的盘内棋子编号；SyncPieces 看到它们消失时播溶解，而不是直接回池。</summary>
        private readonly HashSet<int> _dyingIds = new HashSet<int>();
        /// <summary>正在溶解的棋子视图（盘内死亡 + 外围杂兵尸体）。</summary>
        private readonly HashSet<PieceView> _dissolving = new HashSet<PieceView>();
        /// <summary>保存待处理 Corpses，供无尽场地表现读取。</summary>
        private int _pendingCorpses;
        /// <summary>尸体视图用的临时编号（负数，不会和真实棋子编号撞车），每次递减，保证复用的视图一定重新绑定外观。</summary>
        private int _corpseId;
        /// <summary>每个外围槽位上次看到的敌人编号；编号变了说明这个槽刷出了新敌人。</summary>
        private int[] _hordeSeen = new int[0];
        /// <summary>正在播出生燃烧的杂兵视图及开始时间，下标与 Horde 一致；有视图时批量网格里对应的方块隐藏。</summary>
        private PieceView[] _hordeBirth = new PieceView[0];
        /// <summary>保存敌群出场时刻的一组值，由无尽场地表现按索引使用。</summary>
        private float[] _hordeBirthAt = new float[0];
        /// <summary>出生视图“由大渐小”的缩放补间，下标同上；视图回池前 Kill(false)，不留悬空回调。</summary>
        private Tweener[] _hordeBirthTween = new Tweener[0];
        /// <summary>普通杂兵方块的半宽（格）。出生视图缩到这一尺寸后交回网格绘制。</summary>
        private const float HordeQuadHalf = .38f;
        /// <summary>当前持有出生租约的槽号。最多 MaxHordeBirths 项，死亡匹配和帧间跟随只遍历这些槽。</summary>
        private readonly List<int> _liveHordeBirthSlots = new List<int>(MaxHordeBirths);
        /// <summary>已预留名额但资源尚未到手的出生视图数，连同在播数一起受预算限制。</summary>
        private int _pendingHordeBirths;
        /// <summary>第一帧只记录现有敌人、不补播出生（读档或开局时它们早就在场上了）。</summary>
        private bool _hordeSynced;
        /// <summary>每个在用视图上次提交的模型值。只存只读定义和数值，随视图退场删除，回池整表清空。</summary>
        private readonly Dictionary<int, (PieceDef def, GameSide side, int size, bool boss, Vector2 position, float hp)> _pieceBindings =
            new Dictionary<int, (PieceDef, GameSide, int, bool, Vector2, float)>(81);
        /// <summary>无尽场地表现处理特效已结束时调用的回调；无尽场地表现处理 arrange 文字时调用的回调。</summary>
        private System.Action<BattleEffectView> _fxFinished, _arrangeText;
        /// <summary>无尽场地表现处理 corpse 已结束时调用的回调。</summary>
        private System.Action<PieceView> _corpseFinished;

        /// <summary>进入无尽时调用：建挂点、清空上一局的读数。</summary>
        private void BeginCombatFx(EndlessService service)
        {
            if (_fxRoot == null)
            {
                var root = new GameObject("六章战斗反馈");
                _fxRoot = root.transform;
                _fxRoot.SetParent(transform, false);
                _fxRoot.localScale = Vector3.one / Consts.CellSize;
                _fxFinished = OnFxFinished;
                _keepEffect = KeepEffect;
                _arrangeText = ArrangeText;
                _corpseFinished = OnCorpseFinished;
            }
            _fxGeneration++;
            _fxBegun = true;
            _refill = new BurstRefill(this);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _deathPeak = _impactPeak = _damagePeak = _textPeak = 0;
            _ringOverwritten = 0;
            _feedbackFrame = -1;
#endif
            BeginGuard(service);
            // 从当前序号开始读：读档恢复时不补播存档前的旧回执。
            _impactRead = service.ImpactSerial;
            _damageRead = service.DamageSerial;
            _deathRead = service.DeathSerial;
            _hordeSynced = false;
            _nextAttackTextAt = 0;
            _textOrder = 0;
        }

        /// <summary>每帧入口第一段：读死亡回执。必须在 SyncPieces 之前，否则棋子会先被当成“普通移除”收走。</summary>
        private void ReadDeaths(EndlessService service)
        {
            int latest = service.DeathSerial;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ObserveRing(latest, _deathRead, service.DeathReceipts.Length, ref _deathPeak);
#endif
            if (latest == _deathRead)
            {
                return;
            }
            if (latest < _deathRead)
            {
                // 服务重新开局会把序号清零；旧读数比它大时直接对齐，否则会一直“等”到序号追上来。
                _deathRead = latest;
            }
            EndlessHordeComponents horde = service.Horde;
            int first = Mathf.Max(_deathRead + 1, latest - service.DeathReceipts.Length + 1);
            for (int serial = first; serial <= latest; serial++)
            {
                EndlessDeathReceipt death = service.DeathReceipts[serial % service.DeathReceipts.Length];
                if (death.serial != serial)
                {
                    continue;
                }
                if (!death.horde)
                {
                    _dyingIds.Add(death.id);
                }
                else
                {
                    HordeDied(death);
                }
            }
            _deathRead = latest;
        }

        /// <summary>推进出生视图与战斗反馈。出生坐标共用已采样姿态，攻击和飘字仍逐帧消费真实回执。</summary>
        private void UpdateCombatFx(EndlessService service, bool hordeChanged, float hordeBlend)
        {
            EndlessRun run = service.Run;
            UpdateHordeBirths(service.Horde.Length, hordeChanged, hordeBlend);
            // 已发生的齐射和扣血必须在本帧读取。只让预热和队形草稿使用可让出的时间片。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var intake = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Endless.Feedback");
#endif
            ReadImpacts(service);
            ReadDamage(service);
            // 即使本帧没有新伤害也要继续按原节奏清理和显示旧文字。
            if (_pendingTexts.Count > 0)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                _textPeak = Mathf.Max(_textPeak, _pendingTexts.Count);
#endif
                FlushDamageTexts(run);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _feedbackFrame = Time.frameCount;
#endif
            _refill?.Offer(run);
        }

        /// <summary>范围特效逐帧推进；放在 LateUpdate，保证本帧新出的特效也能立刻画出第一帧。</summary>
        private void LateUpdate()
        {
            if (!_active)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Endless.Patterns.LateUpdate");
#endif
            float now = Time.time;
            // 倒序遍历：AdvancePattern 播完会回调 OnFxFinished 把自己从列表里删掉，倒序删除不会跳过元素。
            for (int i = _patterns.Count - 1; i >= 0; i--)
            {
                if (i < _patterns.Count)
                {
                    _patterns[i].AdvancePattern(now);
                }
            }
        }

        // ───────────────────────── 攻击与范围 ─────────────────────────

        /// <summary>读取冲击。</summary>
        private void ReadImpacts(EndlessService service)
        {
            int latest = service.ImpactSerial;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ObserveRing(latest, _impactRead, service.Impacts.Length, ref _impactPeak);
#endif
            if (latest < _impactRead)
            {
                // 服务重新开局会把序号清零；旧读数比它大时直接对齐，否则会一直“等”到序号追上来。
                _impactRead = latest;
            }
            if (_impactRead == latest)
            {
                return;
            }
            _readingVolley = !_referenceFx;
            if (_readingVolley)
            {
                _flights.Begin();
            }
            try
            {
                int first = Mathf.Max(_impactRead + 1, latest - service.Impacts.Length + 1);
                for (int serial = first; serial <= latest; serial++)
                {
                    EndlessImpact hit = service.Impacts[serial % service.Impacts.Length];
                    if (hit.serial == serial)
                    {
                        PlayImpact(service.Run, hit);
                    }
                }
            }
            finally
            {
                _readingVolley = false;
            }
            _impactRead = latest;
        }

        /// <summary>
        /// 把一条攻击回执翻译成六章表现：
        ///   有出手者 → 出手动作 + 口号 + 远程弹道或近战斩击（按棋种）；
        ///   有半径   → 火环/圣光/水波/重剑范围特效（按路线或出手棋种）；
        ///   领主技能的范围已由 BossSkillFxView 播放（见 BossFx），这里跳过避免画两遍。
        /// 设备省电档只收紧最后的普通弹道容量。棋心受击、范围、领主预警和既有攻击反馈沿原入口绘制。
        /// </summary>
        private void PlayImpact(EndlessRun run, EndlessImpact hit)
        {
            if (hit.combo > 0)
            {
                PlayComboShout(run, hit);
                return;
            }
            if (hit.route == EndlessService.AuraRoute && hit.radius > 0)
            {
                FlashAura(hit.sourceId);
                return;
            }
            PlayImpactSound(hit);
            bool hostile = hit.route == 6;
            if (hostile && run.shake)
            {
                _shakeBoost = Mathf.Max(_shakeBoost, .04f);
            }
            Vector3 from = new Vector3(hit.from.x, hit.from.y, 0);
            Vector3 to = new Vector3(hit.to.x, hit.to.y, 0);
            if (hit.sourceId > 0)
            {
                if (_pieces.TryGetValue(hit.sourceId, out PieceView source))
                {
                    // 预算满了也要让出手的棋子动一下，否则玩家会以为它没在打（六章 OnAttack 同理）。
                    source.PlayAttackPulse();
                }
                TryAttackText(run, hit.sourceId, hit.sourceKind, from);
            }
            if (hit.route == EndlessService.ThrustRoute)
            {
                // 刺客突刺：画尖刺冲击（EndlessArena.Guard），不再走普通近战斩击。
                PushThrust(hit.from, hit.to);
                return;
            }
            if (hit.radius > 0)
            {
                PlayArea(hit, from, to, hostile);
                return;
            }
            if ((to - from).sqrMagnitude < .01f)
            {
                return;
            }
            PieceKind kind = hit.hasKind ? hit.sourceKind : RouteKind(hit.route);
            GameSide side = hostile ? GameSide.Player : GameSide.Enemy;
            if (HasProjectileArt(kind))
            {
                if (CanSpawn(FxKind.Projectile, OrdinaryProjectileCapacity(run.lowEffects)))
                {
                    Spawn(new FxRequest { Kind = FxKind.Projectile, From = from, To = to, Piece = kind, Side = side });
                }
            }
            else if (CanSpawn(FxKind.Melee, RevGame.Services.GameDisplaySettings.Budget.EffectBudget(12, 18, MaxMeleeEffects)))
            {
                Spawn(new FxRequest { Kind = FxKind.Melee, From = from, To = to, Piece = kind, Side = side });
            }
        }

        /// <summary>手机与桌面沿用既有低档额度，受限浏览器分配较保守的削减，棋心专用弹道仍单独准入。</summary>
        private static int OrdinaryProjectileCapacity(bool lowEffects)
        {
            if (RevGame.Services.GameDisplaySettings.Visuals?.Choice.Effects != RevVisualLevel.Auto)
            {
                return RevGame.Services.GameDisplaySettings.Budget.EffectBudget(24, 36, MaxProjectiles);
            }
            if (lowEffects)
            {
                return MaxProjectiles / 2;
            }

            var plan = GameBattleDevicePolicy.Current;
            int reduced = plan.Platform == GameBattlePlatform.Web ? MaxProjectiles * 3 / 4 : MaxProjectiles / 2;
            return plan.OrdinaryProjectileBudget(MaxProjectiles, reduced);
        }

        /// <summary>播放范围。</summary>
        private void PlayArea(EndlessImpact hit, Vector3 from, Vector3 to, bool hostile)
        {
            if (hostile && hit.sourceId == 0)
            {
                // 外围敌人突破门点打棋心：画一发六章箭矢飞向棋心，玩家能看清伤害从哪来。
                // 起终点相同的是领主技能落点，已由 BossSkillFxView 播放，不再叠一层。
                if ((to - from).sqrMagnitude > .01f && CanSpawn(FxKind.Projectile, MaxProjectiles))
                {
                    Spawn(new FxRequest { Kind = FxKind.Projectile, From = from, To = to, Piece = PieceKind.Archer, Side = GameSide.Player });
                }
                return;
            }
            if (!CanSpawn(FxKind.Pattern, MaxPatterns))
            {
                return;
            }
            PieceKind kind = hit.hasKind ? hit.sourceKind : AreaKind(hit.route);
            // 六章范围特效按“格”为单位的整数半径画；无尽半径是小数，取最近的整数并限制在 0~4 格，只影响画面大小。
            int radius = Mathf.Clamp(Mathf.RoundToInt(hit.radius), 0, 4);
            Spawn(new FxRequest { Kind = FxKind.Pattern, From = from, To = to, Piece = kind, Radius = radius });
        }

        /// <summary>没有具体出手者时，按祝福路线挑一个六章棋种的弹道外观：0 弩、1 火、2 圣光、3/4 水、5 重剑、6 敌方箭。</summary>
        private static PieceKind RouteKind(int route)
        {
            switch (route)
            {
                case 0: return PieceKind.Crossbow;
                case 1: return PieceKind.MageFire;
                case 2: return PieceKind.Priest;
                case 3: case 4: return PieceKind.MageWater;
                case 5: return PieceKind.HeavySword;
                default: return PieceKind.Archer;
            }
        }
        /// <summary>范围特效的棋种：火路线用火环、圣光路线用圣光柱、水/雷用水波，其余用重剑震地。</summary>
        private static PieceKind AreaKind(int route)
        {
            switch (route)
            {
                case 1: return PieceKind.MageFire;
                case 2: return PieceKind.Priest;
                case 3: case 4: return PieceKind.MageWater;
                default: return PieceKind.HeavySword;
            }
        }
        /// <summary>
        /// 六章 BattleEffect 预制体只给五种远程棋（弓、弩、水法、火法、牧师）配了弹道原画，
        /// 其余棋种走近战斩击/盾击。这里按棋种枚举判断，和预制体配置保持一致。
        /// </summary>
        private static bool HasProjectileArt(PieceKind kind)
        {
            return kind == PieceKind.Archer || kind == PieceKind.Crossbow || kind == PieceKind.MageWater || kind == PieceKind.MageFire || kind == PieceKind.Priest;
        }

        /// <summary>命中音效：范围爆炸用重击、近战/剑气用刀切、远程命中用拳击；各自有最短间隔（见 EndlessArena.Feel）。</summary>
        private void PlayImpactSound(EndlessImpact hit)
        {
            if (hit.radius > 0)
            {
                PlayFeelSound(SoundBurst);
            }
            else if (hit.hasKind && !HasProjectileArt(hit.sourceKind))
            {
                PlayFeelSound(SoundSlash);
            }
            else
            {
                PlayFeelSound(SoundHit);
            }
        }

        /// <summary>攻击口号：同一棋子 0.65 秒内只喊一次、全场 0.12 秒一条、最多 7 条，和六章节奏一致。</summary>
        private void TryAttackText(EndlessRun run, int sourceId, PieceKind kind, Vector3 position)
        {
            float now = Time.time;
            if (run.lowEffects || RevGame.Services.GameDisplaySettings.Budget.Effects == RevVisualLevel.Low || now < _nextAttackTextAt || TextCount() >= RevGame.Services.GameDisplaySettings.Budget.EffectBudget(12, 18, MaxFloatingTexts) || AttackTextCount() >= MaxAttackTexts)
            {
                return;
            }
            if (_attackTextAt.TryGetValue(sourceId, out float last) && now - last < AttackTextCooldown)
            {
                return;
            }
            if (_attackTextAt.Count > 256)
            {
                // 长局里阵亡棋子的记录会越积越多；超过上限整体清空，最多让某个棋子早喊一次。
                _attackTextAt.Clear();
            }
            int index = (int)kind;
            if (!_attackTextLoaded[index])
            {
                _attackTextLoaded[index] = true;
                _attackTexts[index] = GameTextConfig.Require("Attack_" + kind);
            }
            _attackTextAt[sourceId] = now;
            _nextAttackTextAt = now + AttackTextInterval;
            Spawn(new FxRequest { Kind = FxKind.Attack, From = position, Text = _attackTexts[index] });
        }

        // ───────────────────────── 伤害数字 ─────────────────────────

        /// <summary>把新伤害回执合并进待显示表：同目标同类伤害累加，位置取最近一次命中。</summary>
        private void ReadDamage(EndlessService service)
        {
            int latest = service.DamageSerial;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ObserveRing(latest, _damageRead, service.DamageReceipts.Length, ref _damagePeak);
#endif
            if (!RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Damage))
            {
                // 关闭时也消费序号，重开不补播旧伤害。
                _damageRead = latest;
                _pendingTexts.Clear();
                return;
            }
            if (latest < _damageRead)
            {
                // 服务重新开局会把序号清零；旧读数比它大时直接对齐，否则会一直“等”到序号追上来。
                _damageRead = latest;
            }
            if (latest == _damageRead)
            {
                return;
            }
            int first = Mathf.Max(_damageRead + 1, latest - service.DamageReceipts.Length + 1);
            float now = Time.time;
            for (int serial = first; serial <= latest; serial++)
            {
                EndlessDamageReceipt receipt = service.DamageReceipts[serial % service.DamageReceipts.Length];
                if (receipt.serial != serial)
                {
                    continue;
                }
                long key = ((long)receipt.target << 8) | (byte)receipt.kind;
                if (!_pendingTexts.TryGetValue(key, out PendingText pending))
                {
                    if (_pendingTexts.Count >= MaxPendingTexts)
                    {
                        continue;
                    }
                    pending = new PendingText { Key = key, Side = receipt.side, Kind = receipt.kind, CreatedAt = now };
                }
                pending.Damage = (int)System.Math.Min(int.MaxValue, (long)pending.Damage + receipt.damage);
                pending.Position = new Vector3(receipt.position.x, receipt.position.y, 0);
                _pendingTexts[key] = pending;
            }
            _damageRead = latest;
        }

        /// <summary>
        /// 每帧挑最老的至多 8 条显示；文字满 20 条时先让最旧的一条（优先口号）提前谢幕。
        /// 和六章 FlushDamageTexts 同一思路：插入排序选出最老 8 条，不排序整张表、不分配临时列表。
        /// </summary>
        private void FlushDamageTexts(EndlessRun run)
        {
            float now = Time.time;
            int count = 0;
            // 先从待展示数据中过滤已过期条目，再按显示预算挑选还值得提交的伤害文字。
            _expiredTexts.Clear();
            foreach (PendingText item in _pendingTexts.Values)
            {
                if (now - item.CreatedAt > PendingTextLife)
                {
                    _expiredTexts.Add(item.Key);
                    continue;
                }
                int index = count;
                while (index > 0 && item.CreatedAt < _textBatch[index - 1].CreatedAt)
                {
                    index--;
                }
                if (index >= _textBatch.Length)
                {
                    continue;
                }
                int end = System.Math.Min(count, _textBatch.Length - 1);
                for (int i = end; i > index; i--)
                {
                    _textBatch[i] = _textBatch[i - 1];
                }
                _textBatch[index] = item;
                count = System.Math.Min(count + 1, _textBatch.Length);
            }
            for (int i = 0; i < _expiredTexts.Count; i++)
            {
                _pendingTexts.Remove(_expiredTexts[i]);
            }
            int perFrame = run.lowEffects ? MaxTextsPerFrame / 2 : RevGame.Services.GameDisplaySettings.Budget.EffectBudget(4, 6, MaxTextsPerFrame);
            for (int i = 0; i < count && i < perFrame; i++)
            {
                if (TextCount() >= RevGame.Services.GameDisplaySettings.Budget.EffectBudget(12, 18, MaxFloatingTexts))
                {
                    RetireOldestText();
                }
                if (TextCount() >= RevGame.Services.GameDisplaySettings.Budget.EffectBudget(12, 18, MaxFloatingTexts))
                {
                    break;
                }
                PendingText text = _textBatch[i];
                _pendingTexts.Remove(text.Key);
                Spawn(new FxRequest { Kind = FxKind.Damage, To = text.Position, Damage = text.Damage, Side = text.Side, DamageKind = text.Kind });
            }
        }

        /// <summary>满屏时替换最旧的文字：先退口号，再退最早出现的数字（与六章一致）。</summary>
        private void RetireOldestText()
        {
            BattleEffectView retire = null;
            foreach (BattleEffectView text in _activeFx[(int)FxKind.Attack])
            {
                if (retire == null || text.TextOrder < retire.TextOrder)
                {
                    retire = text;
                }
            }
            if (retire == null)
            {
                foreach (BattleEffectView text in _activeFx[(int)FxKind.Damage])
                {
                    if (retire == null || text.TextOrder < retire.TextOrder)
                    {
                        retire = text;
                    }
                }
            }
            // 遍历结束后再退场：RetireFeedback 会回调 OnFxFinished 修改集合。
            if (retire != null)
            {
                retire.RetireFeedback();
            }
        }

        /// <summary>返回无尽场地表现的文字数量结果。</summary>
        private int TextCount()
        {
            return _activeFx[(int)FxKind.Damage].Count + _activeFx[(int)FxKind.Attack].Count + _pendingFx[(int)FxKind.Damage] + _pendingFx[(int)FxKind.Attack];
        }
        /// <summary>返回无尽场地表现的攻击文字数量结果。</summary>
        private int AttackTextCount()
        {
            return _activeFx[(int)FxKind.Attack].Count + _pendingFx[(int)FxKind.Attack];
        }
        /// <summary>新文字排在最前，描边跟着正文一起排序（六章 BoardView 在避让时做同一件事）。</summary>
        private void ArrangeText(BattleEffectView text)
        {
            text.SetTextOrder(++_textOrder);
        }

        // ───────────────────────── 取池与回收 ─────────────────────────

        /// <summary>判断当前状态是否允许生成，为无尽场地表现提供操作许可。</summary>
        private bool CanSpawn(FxKind kind, int limit)
        {
            return _activeFx[(int)kind].Count + _pendingFx[(int)kind] < limit;
        }

        /// <summary>先占预算再取池：池里有现成对象就同步播放，没有才走异步加载（只有冷启动那几发会分配闭包）。</summary>
        private void Spawn(FxRequest request)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            // 从借用前计时，覆盖首轮创建、同步绑定和播放，不能把等待异步资源的整段时间算成主线程开销。
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
#if UNITY_EDITOR
            OpeningTrace.Mark(3);
#endif
            _pendingFx[(int)request.Kind]++;
            int generation = _fxGeneration;
            BattleEffectView ready = _referenceFx ? null : TakeStandby();
#if UNITY_EDITOR
            bool standbyHit = ready != null;
#endif
            if (ready != null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                _standbyHits++;
#endif
                PresentFx(ready, request, generation);
            }
            else if (GamePoolRequests.TryGetReady<BattleEffectView>(out ready, _fxRoot))
            {
                // 只记真实同步缺口，冷加载不产生额外的准备请求。
                if (!_referenceFx)
                {
                    _refill?.Demand.Miss(Time.frameCount, 4);
                }
                PresentFx(ready, request, generation);
            }
            else
            {
                LoadFx(request, generation);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _launchTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
            _launchCount++;
#if UNITY_EDITOR
            OpeningTrace.Feedback(began, true, standbyHit);
#endif
            _interval.RecordSpawn(began);
#endif
        }
        /// <summary>加载特效。</summary>
        private void LoadFx(FxRequest request, int generation)
        {
            GamePoolRequests.GetAsync<BattleEffectView>(effect => PresentFx(effect, request, generation), _fxRoot);
        }
        /// <summary>同步/异步两条路径的共同出口：先验版本，再释放预算，最后登记并开始播放。</summary>
        private void PresentFx(BattleEffectView effect, FxRequest request, int generation)
        {
            if (!_active || generation != _fxGeneration)
            {
                if (effect != null)
                {
                    RevPool.Return(effect, 0);
                }
                return;
            }
            _pendingFx[(int)request.Kind]--;
            if (effect != null && request.Kind == FxKind.Damage && !RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Damage))
            {
                RevPool.Return(effect, 0);
                return;
            }
            if (effect == null)
            {
                RevLog.Warn("无尽战斗反馈加载失败：" + request.Kind, "RevGame");
                return;
            }
            // 先登记再播放：极短弹道会在 Show 里立即结束并回调，回调要能找到并移除它。
            effect.BindVolleyOwner(_referenceFx ? null : _keepEffect);
            _activeFx[(int)request.Kind].Add(effect);
            _fxShown[(int)request.Kind]++;
            switch (request.Kind)
            {
                case FxKind.Projectile:
                    effect.StartFlight(request.From, request.To, _fxFinished, request.Side, request.Piece,
                        _readingVolley ? _flights : null);
                    break;
                case FxKind.Melee:
                    effect.ShowMelee(request.From, request.To, request.Piece, _fxFinished);
                    break;
                case FxKind.Pattern:
                    _patterns.Add(effect);
                    effect.ShowPattern(request.From, request.To, request.Piece, request.Radius, _fxFinished, subtleFire: true);
                    if (request.Piece == PieceKind.MageFire && effect.IsPatternActive)
                    {
                        _fireShown++;
                        _fireParametersCorrect &= Mathf.Approximately(effect.PatternOpacity, .494f) && effect.PatternBorder == 0 && effect.PatternOrder < 8;
                    }
                    break;
                case FxKind.Damage:
                    effect.ShowDamage(request.To, request.Damage, request.DamageKind, _fxFinished, request.Side, _arrangeText);
                    break;
                default:
                    effect.ShowAttack(request.Text, request.From, _fxFinished, _arrangeText);
                    break;
            }
        }
        /// <summary>特效播完的回调：从所有分组里摘掉。回池由 BattleEffectView 自己完成，这里不能再还一次。</summary>
        private void OnFxFinished(BattleEffectView effect)
        {
            for (int i = 0; i < _activeFx.Length; i++)
            {
                _activeFx[i].Remove(effect);
            }
            _patterns.Remove(effect);
        }

        // ───────────────────────── 出生 / 升星 / 死亡 ─────────────────────────

        /// <summary>新棋子视图到手时调用：六章落子同款身体燃烧。</summary>
        private void PlayPieceBirth(PieceView view)
        {
            view.PlayBirthFire();
            _birthsShown++;
        }

        /// <summary>首次取池完整绑定。后续只更新变化的显示值，移动、待机、攻击和锁定动画继续由视图自己推进。</summary>
        private void SyncPieceView(PieceView view, EndlessUnit unit, Vector2 position, bool first)
        {
            var p = unit.Piece;
            float hp = p.HpRatio;
            bool known = _pieceBindings.TryGetValue(p.Id, out var old) && !first;
            bool rebind = !known || old.def != p.Def || old.side != p.Side;
            bool resize = rebind || old.size != p.Size || old.boss != p.IsBoss;
            bool move = resize || !old.position.Equals(position);
            if (rebind)
            {
                // 原位升星沿用编号，先换外观再播雷暴。初次加载已有高星棋不补播。
                view.Bind(p.Id, p.Def.Kind, p.Def.Star, p.Side);
                if (known && p.Def.Star > old.def.Star)
                {
                    view.PlayUpgradeStorm();
                    FlashCardUpgrade(p.Id);
                    _upgradesShown++;
                }
            }
            // 只有驻守的我方棋使用静态尺寸和血条快径。敌方保留领主美术、演出显隐的原生状态核对。
            bool player = p.Side == GameSide.Player;
            if (resize || !player)
            {
                view.SetBodySize(p.Size, p.IsBoss, false);
            }
            if (first)
            {
                view.SnapTo(new Vector3(position.x, position.y, -.5f));
            }
            else if (move)
            {
                view.MoveTo(new Vector3(position.x, position.y, -.5f));
            }
            // Bind 会重置血量和锁定，换绑后必须重交。锁定和驻眼直接比对视图的当前值。
            if (rebind || hp != old.hp || !player)
            {
                view.SetHp(hp);
            }
            if (view.IsLockedVisual != p.IsLocked)
            {
                view.SetLocked(p.IsLocked);
            }
            view.SetEyeGarrison(p.IsEyeGarrison);
            if (move || hp != old.hp)
            {
                _pieceBindings[p.Id] = (p.Def, p.Side, p.Size, p.IsBoss, position, hp);
            }
        }

        /// <summary>
        /// 盘内棋子从规则棋盘消失时调用。死亡回执里有它就播溶解（棋子留在原地慢慢化掉），
        /// 否则（三合一被吃掉、读档重建）直接回池。溶解数量超过预算时也直接回池，只是少一段画面。
        /// </summary>
        private void RetirePieceView(int id, PieceView view)
        {
            _pieceBindings.Remove(id);
            if (_dyingIds.Remove(id) && _dissolving.Count + _pendingCorpses < MaxCorpses && view.BeginDeathDissolve(_corpseFinished))
            {
                TrackDissolve(view);
                return;
            }
            RevPool.Return(view);
        }

        /// <summary>外围杂兵死亡。出生视图转入溶解时使紧凑网格失效，其余敌人沿用死亡回执位置。</summary>
        private void HordeDied(EndlessDeathReceipt death)
        {
            // 每只杂兵倒下都有一声清脆的“啵”（有最短间隔，成片倒下时变成连续的碎裂声），这是割草爽感的关键。
            PlayFeelSound(SoundKill);
            for (int index = 0; index < _liveHordeBirthSlots.Count; index++)
            {
                int slot = _liveHordeBirthSlots[index];
                if (_hordeBirth[slot] != null && _hordeSeen[slot] == death.id)
                {
                    PieceView view = _hordeBirth[slot];
                    _hordeBirth[slot] = null;
                    _liveHordeBirthSlots.RemoveAt(index);
                    _hordeLayoutDirty = true;
                    if (_dissolving.Count + _pendingCorpses < MaxCorpses && view.BeginDeathDissolve(_corpseFinished))
                    {
                        TrackDissolve(view);
                    }
                    else
                    {
                        RevPool.Return(view);
                    }
                    return;
                }
            }
            if (_dissolving.Count + _pendingCorpses >= MaxCorpses)
            {
                return;
            }
            _pendingCorpses++;
            int generation = _fxGeneration;
            Vector3 position = new Vector3(death.position.x, death.position.y, -0.5f);
            if (GamePoolRequests.TryGetReady<PieceView>(out PieceView ready, transform))
            {
                PresentCorpse(ready, position, generation);
                return;
            }
            LoadCorpse(position, generation);
        }
        /// <summary>加载 Corpse。</summary>
        private void LoadCorpse(Vector3 position, int generation)
        {
            GamePoolRequests.GetAsync<PieceView>(view => PresentCorpse(view, position, generation), transform);
        }
        /// <summary>尸体视图：绑定和批量网格同一张敌方剑士外观，摆到死亡位置后立即开始溶解。</summary>
        private void PresentCorpse(PieceView view, Vector3 position, int generation)
        {
            if (!_active || generation != _fxGeneration)
            {
                if (view != null)
                {
                    RevPool.Return(view);
                }
                return;
            }
            _pendingCorpses--;
            if (view == null)
            {
                return;
            }
            BindHordeLook(view);
            // 尸体和死前的网格方块一样大，不会“死的瞬间突然变大”。
            view.transform.localScale = HordeScale(view);
            view.SnapTo(position);
            if (view.BeginDeathDissolve(_corpseFinished))
            {
                TrackDissolve(view);
            }
            else
            {
                RevPool.Return(view);
            }
        }
        /// <summary>批量网格画的是一星敌方剑士（见 OnPoolGet 的 _frames），临时视图用同一外观，画面才能无缝衔接。</summary>
        private void BindHordeLook(PieceView view)
        {
            view.Bind(--_corpseId, PieceKind.Swordman, StarTier.One, GameSide.Enemy);
            view.SetBodySize(1, false, false);
        }
        /// <summary>让视图身体宽度等于网格方块宽度（2 × HordeQuadHalf）所需的缩放；拿不到贴图尺寸时保持原缩放。</summary>
        private static Vector3 HordeScale(PieceView view)
        {
            Vector3 scale = view.transform.localScale;
            float width = view.BodyWorldWidth;
            return width > .0001f ? scale * (HordeQuadHalf * 2 / width) : scale;
        }
        /// <summary>溶解播完（或保险期限到）后回池；离场时已统一回收的视图不会再进来。</summary>
        private void OnCorpseFinished(PieceView view)
        {
            if (_dissolving.Remove(view))
            {
                RevPool.Return(view);
            }
        }

        /// <summary>
        /// 新快照出现不同身份时借一枚视图播出生燃烧。既有出生视图每帧采样同一插值姿态，交还后再切回网格。
        /// 领主有独立登场演出，原有顺序和出生预算由这个入口继续管理。
        /// </summary>
        private void UpdateHordeBirths(int length, bool sampleChanged, float blend)
        {
            if (_hordeSeen.Length != length)
            {
                _hordeSeen = new int[length];
                _hordeBirth = new PieceView[length];
                _hordeBirthAt = new float[length];
                _hordeBirthTween = new Tweener[length];
            }
            float now = Time.time;
            if (!sampleChanged)
            {
                // 普通表现帧只推进仍在播放的租约。倒序允许到期时移除刚采样的槽。
                for (int index = _liveHordeBirthSlots.Count - 1; index >= 0; index--)
                {
                    AdvanceHordeBirth(_liveHordeBirthSlots[index], now, blend);
                }
                return;
            }

            // 只略过既无活动敌人、也没借出出生视图的尾部。仍按原槽序释放名额，保留低位和高位的先后关系。
            int end = _hordePresentation.BirthCheckEnd(_liveHordeBirthSlots);
            for (int i = 0; i < end; i++)
            {
                ref readonly EndlessHorde h = ref _hordePresentation.Read(i);
                if (!h.active)
                {
                    ReturnHordeBirth(i);
                    continue;
                }
                if (h.id != _hordeSeen[i])
                {
                    ReturnHordeBirth(i);
                    _hordeSeen[i] = h.id;
                    if (_hordeSynced && h.kind < 6 && _liveHordeBirthSlots.Count + _pendingHordeBirths < MaxHordeBirths)
                    {
                        RequestHordeBirth(i, h.id);
                    }
                    continue;
                }
                AdvanceHordeBirth(i, now, blend);
            }
            _hordeSynced = true;
        }

        /// <summary>将仍在播放的出生视图对齐到本帧显示位置，到期时将绘制归还批次。</summary>
        private void AdvanceHordeBirth(int slot, float now, float blend)
        {
            PieceView view = _hordeBirth[slot];
            if (view == null)
            {
                return;
            }
            if (now - _hordeBirthAt[slot] >= HordeBirthSeconds)
            {
                ReturnHordeBirth(slot);
                return;
            }
            Vector2 position = _hordePresentation.Position(slot, blend);
            view.SnapTo(new Vector3(position.x, position.y, -.5f));
        }
        /// <summary>返回无尽场地表现的请求敌群出场结果。</summary>
        private void RequestHordeBirth(int slot, int id)
        {
            _pendingHordeBirths++;
            int generation = _fxGeneration;
            if (GamePoolRequests.TryGetReady<PieceView>(out PieceView ready, transform))
            {
                PresentHordeBirth(ready, slot, id, generation);
                return;
            }
            LoadHordeBirth(slot, id, generation);
        }
        /// <summary>加载敌群出场。</summary>
        private void LoadHordeBirth(int slot, int id, int generation)
        {
            GamePoolRequests.GetAsync<PieceView>(view => PresentHordeBirth(view, slot, id, generation), transform);
        }
        /// <summary>异步到手时核对槽位身份。在兼容样本上对齐出生坐标，并使网格在下次绘制时跳过该槽。</summary>
        private void PresentHordeBirth(PieceView view, int slot, int id, int generation)
        {
            if (!_active || generation != _fxGeneration)
            {
                if (view != null)
                {
                    RevPool.Return(view);
                }
                return;
            }
            _pendingHordeBirths--;
            if (view == null)
            {
                return;
            }
            EndlessService service = RevServices.Get<EndlessService>();
            if (service?.Run == null || slot >= service.Horde.Length || !service.Horde[slot].active || service.Horde[slot].id != id || _hordeBirth[slot] != null)
            {
                RevPool.Return(view);
                return;
            }
            EndlessHorde h = service.Horde[slot];
            ref readonly EndlessHorde shown = ref _hordePresentation.Read(slot);
            // 从网格切到出生视图时使用同一显示位置。尚未采样的新身份直接用已确认坐标。
            double now = Time.timeAsDouble;
            Vector2 position = shown.active && shown.id == id
                ? _hordePresentation.Position(slot, _hordePresentation.Blend(now))
                : new Vector2(h.x, h.y);
            BindHordeLook(view);
            view.SnapTo(new Vector3(position.x, position.y, -.5f));
            view.PlayBirthFire();
            // 出生时是六章同款的大身体，烧完要换回较小的网格方块。以前到点直接换，看起来“啪”地一下缩小；
            // 现在用 DOTween 在整段出生时间里平滑缩到网格方块大小（先慢后快再慢），到点换回网格时尺寸正好一致。
            _hordeBirthTween[slot] = view.transform.DOScale(HordeScale(view), HordeBirthSeconds).SetEase(Ease.InOutSine);
            _hordeBirthsShown++;
            _hordeBirth[slot] = view;
            _hordeBirthAt[slot] = Time.time;
            _liveHordeBirthSlots.Add(slot);
            _hordeLayoutDirty = true;
        }
        /// <summary>结束出生租约并恢复原大小。同一槽的网格与血条将在下次提交时恢复。</summary>
        private void ReturnHordeBirth(int slot)
        {
            if (_hordeBirth[slot] == null)
            {
                return;
            }
            if (_hordeBirthTween[slot] != null)
            {
                _hordeBirthTween[slot].Kill(false);
                _hordeBirthTween[slot] = null;
            }
            // 还池前把缩放复原成标准一格身体，下一位借用者（盘内棋子/尸体）不会继承缩小后的尺寸。
            _hordeBirth[slot].SetBodySize(1, false, false);
            RevPool.Return(_hordeBirth[slot]);
            _hordeBirth[slot] = null;
            _liveHordeBirthSlots.Remove(slot);
            _hordeLayoutDirty = true;
        }
        /// <summary>批量网格是否要隐藏这个槽位的方块（它正由出生视图代画）。</summary>
        private bool HordeDrawnByView(int slot)
        {
            return slot < _hordeBirth.Length && _hordeBirth[slot] != null;
        }

        /// <summary>登记一具正在溶解的视图并计数。</summary>
        private void TrackDissolve(PieceView view)
        {
            _dissolving.Add(view);
            _dissolvesShown++;
        }

        /// <summary>本局累计真正播出的反馈次数（只增不减，退出清零）；供自动化验收断言“确实用六章资源播了”。</summary>
        private readonly int[] _fxShown = new int[5];
        /// <summary>实际租约中累计火焰次数与属性验收；查询无火焰也不能冒充已验证。</summary>
        private int _fireShown;
        /// <summary>跟踪无尽场地表现的火焰参数 Correct 是否成立。</summary>
        private bool _fireParametersCorrect = true;
        /// <summary>保存出场已显示，供无尽场地表现读取；保存敌群出场已显示，供无尽场地表现读取；保存升级已显示，供无尽场地表现读取；保存消散已显示，供无尽场地表现读取。</summary>
        private int _birthsShown, _hordeBirthsShown, _upgradesShown, _dissolvesShown;

        /// <summary>读取本局反馈、落子提示和外围网格的实际提交数量。查询不重绘也不改变业务状态。</summary>
        public object FeedbackSnapshot()
        {
            bool fireCorrect = true;
            int fires = 0;
            foreach (BattleEffectView effect in _patterns)
            {
                if (effect.IsPatternActive && effect.PatternKind == PieceKind.MageFire)
                {
                    fires++;
                    fireCorrect &= Mathf.Approximately(effect.PatternOpacity, .494f) && effect.PatternBorder == 0 && effect.PatternOrder < 8;
                }
            }
            return new Dictionary<string, object>
            {
                ["openingAtStart"] = _atStart, ["openingRecipes"] = _recipe, ["openingMisses"] = _notReady,
                ["openingIdleMisses"] = _openingBudget.MissedFrames, ["openingSteps"] = _openingBudget.Steps,
                ["openingTotalMs"] = _openingBudget.TotalMs, ["openingPeakMs"] = _openingBudget.PeakMs,
                ["volleyShared"] = _flights.Shared, ["standbyCount"] = _standbyCount,
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                ["stationarySkips"] = _stationarySkips,
                ["feedbackFrame"] = _feedbackFrame, ["deathRead"] = _deathRead, ["impactRead"] = _impactRead, ["damageRead"] = _damageRead,
                ["deathPeak"] = _deathPeak, ["impactPeak"] = _impactPeak, ["damagePeak"] = _damagePeak,
                ["textPeak"] = _textPeak, ["ringOverwritten"] = _ringOverwritten, ["refilled"] = _refill?.Filled ?? 0,
                ["standbyHits"] = _standbyHits, ["launchCount"] = _launchCount,
                ["launchMs"] = _launchTicks * 1000d / System.Diagnostics.Stopwatch.Frequency,
#endif
                ["fireCorrect"] = fireCorrect && _fireParametersCorrect, ["activeFire"] = fires, ["fireShown"] = _fireShown,
                ["placementHints"] = PlacementHintCount,
                ["ordinaryProjectileCapacity"] = OrdinaryProjectileCapacity(RevServices.Get<EndlessService>()?.Run?.lowEffects == true),
                ["activeProjectiles"] = _activeFx[(int)FxKind.Projectile].Count, ["activeMelee"] = _activeFx[(int)FxKind.Melee].Count,
                ["activePatterns"] = _activeFx[(int)FxKind.Pattern].Count, ["activeTexts"] = TextCount(), ["activeDissolves"] = _dissolving.Count,
                ["projectiles"] = _fxShown[(int)FxKind.Projectile], ["melee"] = _fxShown[(int)FxKind.Melee], ["patterns"] = _fxShown[(int)FxKind.Pattern],
                ["damageTexts"] = _fxShown[(int)FxKind.Damage], ["attackTexts"] = _fxShown[(int)FxKind.Attack],
                ["guard"] = GuardSnapshot(),
                ["upgrade"] = UpgradeVisualSnapshot(),
                ["soundsPlayed"] = _feelSoundsPlayed, ["soundsSuppressed"] = _feelSoundsSuppressed,
                ["auras"] = AuraCount, ["auraFlashes"] = AuraFlashCount, ["comboShouts"] = ComboShoutCount, ["hordeBars"] = HordeBarCount,
                // 读取实际子网格索引，独立核对上传范围和逻辑个数。每个方块固定使用六个索引。
                ["hordeQuadsSubmitted"] = (_hordeBatch?.Mesh.GetIndexCount(0) ?? 0u) / 6u,
                ["hordeBarQuadsSubmitted"] = (_barBatch?.Mesh.GetIndexCount(0) ?? 0u) / 6u,
                ["births"] = _birthsShown, ["hordeBirths"] = _hordeBirthsShown, ["upgrades"] = _upgradesShown, ["dissolves"] = _dissolvesShown,
                ["withinBudget"] = _activeFx[(int)FxKind.Projectile].Count <= MaxProjectiles && _activeFx[(int)FxKind.Melee].Count <= MaxMeleeEffects
                    && TextCount() <= MaxFloatingTexts && _dissolving.Count <= MaxCorpses && _liveHordeBirthSlots.Count <= MaxHordeBirths
            };
        }

        /// <summary>退出无尽：先让所有迟到回调过期，再把特效、尸体、出生视图全部还池。</summary>
        private void ReleaseCombatFx()
        {
            _fxGeneration++;
            _fxBegun = false;
            _refill?.Demand.Reset();
            _refill = null;
            _readingVolley = false;
            _flights.Clear();
            _previewFlights.Clear();
            _firstTarget = 0;
            ReturnWarmFeedback();
            ReleaseStandby();
            _referenceFx = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _standbyHits = 0;
            _launchTicks = 0;
            _launchCount = 0;
#endif
            for (int i = 0; i < _activeFx.Length; i++)
            {
                // BattleEffectView 回池时 Kill(false)，不会触发完成回调，遍历中集合不会被修改。
                foreach (BattleEffectView effect in _activeFx[i])
                {
                    if (effect != null)
                    {
                        RevPool.Return(effect, 0);
                    }
                }
                _activeFx[i].Clear();
                _pendingFx[i] = 0;
            }
            _patterns.Clear();
            _pendingTexts.Clear();
            _attackTextAt.Clear();
            foreach (PieceView view in _dissolving)
            {
                if (view != null)
                {
                    RevPool.Return(view);
                }
            }
            _dissolving.Clear();
            _pendingCorpses = 0;
            for (int index = _liveHordeBirthSlots.Count - 1; index >= 0; index--)
            {
                ReturnHordeBirth(_liveHordeBirthSlots[index]);
            }
            _liveHordeBirthSlots.Clear();
            System.Array.Clear(_hordeSeen, 0, _hordeSeen.Length);
            _pendingHordeBirths = 0;
            _dyingIds.Clear();
            _pieceBindings.Clear();
            System.Array.Clear(_fxShown, 0, _fxShown.Length);
            _fireShown = 0;
            _fireParametersCorrect = true;
            _birthsShown = _hordeBirthsShown = _upgradesShown = _dissolvesShown = 0;
        }
    }
}
