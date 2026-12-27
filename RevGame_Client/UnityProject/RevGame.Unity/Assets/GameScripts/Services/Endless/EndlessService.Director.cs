using RevGame.Patches;
using System;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;
using UnityEngine;
namespace RevGame.Endless
{
    /// <summary>推进无尽的固定步、波次和敌人出生。导演通过本局组件池提交新敌人。</summary>
    public sealed partial class EndlessService : IRevFrameWork
    {
        /// <summary>先接收后台存档回执，再推进唯一固定步。暂停期间仍接收回执，战斗时间保持暂停。</summary>
        public void Tick(float realStep)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.Logic, "RevGame.Endless.Tick");
#endif
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                AdvanceRunCheckpoint();
                TickCore(realStep);
            }
            finally
            {
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000d / System.Diagnostics.Stopwatch.Frequency;
                TickCount++;
                TickMilliseconds += ms;
                MaxTickMilliseconds = Math.Max(MaxTickMilliseconds, ms);
            }
        }
        /// <summary>配方（满级主祝福 + 对应辅印 + 核心）一凑齐就自动进化，这是爽点，不应该藏在按钮后面。</summary>
        private void AutoEvolve()
        {
            if (Run.cores <= 0)
            {
                return;
            }
            for (int i = 0; i < 6; i++)
            {
                if (Run.mains[i] >= N("MainMax") && Run.seals[i] > 0 && !Run.evolved[i])
                {
                    Evolve(i);
                    return;
                }
            }
        }
        /// <summary>按固定顺序提交模拟和成长，同一步的波次、定时和领主保存触发合成一次检查点。</summary>
        private void TickCore(float realStep)
        {
            if (Run == null || Run.phase == EndlessPhase.Result)
            {
                return;
            }
            // 防御区在布阵阶段也要显示，所以每步都先刷新（只有形状变了才递增版本）。
            RefreshShieldZones();
            if (Run.phase == EndlessPhase.Formation)
            {
                Run.formationLeft = Mathf.Max(0, Run.formationLeft - realStep);
                if (Run.formationLeft == 0)
                {
                    StartWave();
                }
                return;
            }
            if (Run.phase != EndlessPhase.Fighting)
            {
                return;
            }
            float step = realStep;
            if (Run.slowLeft > 0)
            {
                step *= V("SlowScale");
                Run.slowLeft = Mathf.Max(0, Run.slowLeft - realStep);
            }
            int oldSeconds = (int)Run.seconds;
            Run.seconds += step;
            AddScore(((int)Run.seconds - oldSeconds) * N("ScoreSeconds"));
            RefreshRules();
            // ECS系统顺序固定：先生成/移动，更新空间桶，再攻击/技能，最后统一死亡提交。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            // 只测本步的整次模拟，父区段仍记录存档回执、成长和阶段切换。
            using (RevFrameBudget.Measure(RevFramePhase.Logic, "RevGame.Endless.World.Simulate"))
#endif
            {
                World.Simulate(this, step);
            }
            RefreshRules();
            UpdateRisk();
            AutoEvolve();
            if (Run.heart <= 0)
            {
                Finish();
                return;
            }
            // 击杀/掉落在本步全部提交，再打开选择，避免弹窗截断一条死亡流水。
            bool checkpoint = false;
            if (Run.pendingLevels > 0 && Run.seconds >= Run.nextChoiceAt)
            {
                OfferUpgrade();
            }
            else if (Run.phase == EndlessPhase.Fighting && Run.seconds >= Run.nextMinute)
            {
                // 每波只做难度预算调整和存档，不再进“整备”停顿；手牌改由 RefillHand 定时补。
                Run.nextMinute += V("MinuteSeconds");
                UpdateMinuteBudget();
                checkpoint = true;
                // 新一波开始的小横幅：告诉玩家敌人又变强了（领主波由领主来袭的大横幅代替）。
                // 领主在场（含刚刷出、还在外围排队）时不推，免得盖掉“领主来袭”的大横幅。
                if (!HasBossIdentity())
                {
                    PushBanner("第 " + WaveNumber + " 波 · 敌人血量 +" + Percent(WaveHpScale() - 1) + "  攻击 +" + Percent(WaveAttackScale() - 1));
                }
            }
            else if (Run.phase == EndlessPhase.Fighting && Run.seconds >= Run.nextEvent)
            {
                Run.nextEvent += V("EventSeconds");
                Run.eventKind = ((int)(Run.nextEvent / V("EventSeconds")) - 2) % 4;
                Run.phase = EndlessPhase.Event;
                AutoEvent();
            }
            if (Run.seconds >= Run.nextSave)
            {
                Run.nextSave = Run.seconds + V("SaveSeconds");
                checkpoint = true;
            }
            if (checkpoint || _saveAtStepEnd)
            {
                // 两个保存期限重叠时留一份包含最新预算和期限的快照，减少同一步重复写入。
                _saveAtStepEnd = false;
                RequestRunCheckpoint();
            }
            RefillHand();
            if (PlayerCount(true) == 0 && !Run.rescueUsed)
            {
                // 全军覆没时送一张盾战救急，但不停顿：玩家边打边放。
                Run.rescueUsed = true;
                Run.rescueUntil = Run.seconds + V("RescueSeconds");
                if (Run.hand.Count == N("HandLimit"))
                {
                    Run.hand.RemoveAt(Run.hand.Count - 1);
                }
                Run.hand.Add((int)PieceKind.Shield);
                PushBanner("救援！送你一张盾战，快放到棋盘上");
            }
        }
        /// <summary>
        /// 战斗中定时补手牌：每 CardRefillSeconds 秒补一张，补到 HandLimit 为止（满了就跳过这一次）。
        /// 随机棋种走存档随机源，读档后补出的牌一致。
        /// </summary>
        private void RefillHand()
        {
            if (Run.phase != EndlessPhase.Fighting || Run.seconds < Run.nextCardAt)
            {
                return;
            }
            Run.nextCardAt = Run.seconds + V("CardRefillSeconds");
            if (Run.hand.Count < N("HandLimit"))
            {
                GiveCards(1);
            }
        }
        /// <summary>
        /// 每个模拟步最多刷几只外围杂兵（结构预算，不是策划数值）：出生间隔已缩到 0.14 秒、峰值还会更短，
        /// 比 0.1 秒的模拟步还密，一步只刷一只就达不到表里的密度。上限防止外围缓冲满后积压的期限一次性喷出一大坨。
        /// </summary>
        private const int MaxSpawnsPerStep = 4;
        /// <summary>仅在实际到达刷怪期限时计算间隔。调度上限、失败退让与领主身份仍由导演维护。</summary>
        internal void UpdateDirector(float step)
        {
            float minute = Run.seconds % V("MinuteSeconds");
            // 积压最多算一个模拟步：外围缓冲满、尾段停刷后恢复时，只补本步内该刷的几只。
            Run.nextSpawn = Mathf.Max(Run.nextSpawn, Run.seconds - step);
            for (int spawned = 0; spawned < MaxSpawnsPerStep && minute < V("TailStart") && Run.seconds >= Run.nextSpawn; spawned++)
            {
                bool peak = minute >= V("PeakStart");
                float basic = V("SpawnInterval");
                float peakFactor = peak ? V("PeakSpawnFactor") : 1f;
                float density = WaveDensityScale();
                float interval = GameRulesPatch.SpawnInterval(basic, peak, peakFactor, Run.adaptiveBudget, density);
                if (interval <= 0f)
                {
                    interval = GameRules.SpawnInterval(basic, peak, peakFactor, Run.adaptiveBudget, density);
                }
                if (Run.affixes.Contains(2) && peak)
                {
                    interval /= V("RiskSpawn");
                }
                if (Run.riskUntil > Run.seconds)
                {
                    interval /= V("RiskSpawn");
                }
                if (!SpawnHorde())
                {
                    break;
                }
                // 期限严格按间隔累加：间隔比模拟步短时同一步连刷几只（上限 MaxSpawnsPerStep）。
                Run.nextSpawn += interval;
            }
            if (Run.seconds >= Run.nextInvader && SpawnInvader(false, -1))
            {
                Run.nextInvader = Run.seconds + V("EnemyInterval");
            }
            if (Run.seconds >= Run.nextElite && SpawnInvader(true, -1))
            {
                Run.nextElite = Run.seconds + V("EliteInterval");
            }
            if (Run.seconds >= Run.nextBoss && !HasBossIdentity())
            {
                int template = (int)((Run.nextBoss - 1) % V("CircuitSeconds") / V("BossInterval"));
                if (SpawnInvader(false, template))
                {
                    Run.nextBoss += V("BossInterval");
                    PushMajorBanner("第 " + WaveNumber + " 波\n领主来袭！击破它\n获得强力增益", BossBannerColor);
                }
            }
        }
        /// <summary>按登记顺序找首位领主。保留本步待结算的身份，攻击方另查实时存活状态。</summary>
        public EndlessUnit BossUnit()
        {
            for (int i = 0; i < Units.EnemyCount; i++)
            {
                EndlessUnit enemy = Units.EnemyAt(i);
                if (enemy.BossTemplate >= 0)
                {
                    return enemy;
                }
            }
            return null;
        }
        /// <summary>在最低空槽生成一个杂兵。满池时拒绝，保留出生游标与身份编号。</summary>
        private bool SpawnHorde()
        {
            int slot = Horde.FirstFree();
            if (slot < 0)
            {
                return false;
            }

            // 先确定有槽，再推进左右两侧 × 九行的出生顺序。满池拒绝不会跳过一行。
            NextLane(out int gate, out int row);
            if (Run.affixes.Contains(0))
            {
                gate = (int)(Run.seconds / V("GateWait")) % 2;
            }
            // 血量按基础值、巡回成长和波次成长计算，再将身份和坐标一并提交。
            float hp = V("HordeHp") * (1 + V("CircuitHpGrowth") * Math.Min(Run.circuit - 1, N("CircuitHpCap"))) * WaveHpScale();
            hp *= Run.difficulty == 1 ? V("DifficultyHp") : 1;
            Horde[slot] = new EndlessHorde
            {
                active = true, id = Run.nextId++, gate = gate, hp = hp, maxHp = hp,
                x = gate == 0 ? -3 : 11,
                y = row,
                speed = V("HordeSpeed") * Mathf.Min(V("CircuitSpeedCap"), 1 + (Run.circuit - 1) * V("CircuitAttackGrowth"))
            };
            World.InvalidateSpatial();
            return true;
        }
        /// <summary>每只外围敌人在自己那一行里的排队名次（0 = 最前排），下标与 Horde 一致；每步重算，不进存档。</summary>
        private int[] _queueRank = new int[0];
        /// <summary>队伍桶：4 个门点 × 16 个行列号 × 2（杂兵/入侵者各排各的）。结构容量，不是策划数值。</summary>
        private readonly int[] _laneCounts = new int[4 * 16 * 2];
        /// <summary>正在预排的敌潮实例。重开或读档时，即使版本号相同也不得复用。</summary>
        private EndlessHordeComponents _rankSource;
        /// <summary>预排开始时的完整写入版本，包括位置、身份、种类与门点。</summary>
        private uint _rankVersion;
        /// <summary>按出生顺序已经处理的活跃数。移动前必须补完余项。</summary>
        private int _rankCursor;
        /// <summary>此次快照中的活跃数量，只有同一版本内可使用。</summary>
        private int _rankCount;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本局真正被固定步复用的预排槽数，不计失效或未消费的工作。</summary>
        public long ReusedMarchSlots { get; private set; }
        /// <summary>固定步仍须按出生序同步补齐的槽数，包括没有提前准备的小波次。</summary>
        public long ImmediateMarchSlots { get; private set; }
        /// <summary>出生、击退等写入使预排作废时丢掉的槽数。</summary>
        public long InvalidMarchSlots { get; private set; }
#endif

#if UNITY_EDITOR
        /// <summary>仅隔离对照窗口禁用行军预排，保留相同的正式固定步与出手顺序。</summary>
        public bool ImmediateMarchForCheck { get; set; }
#endif

#if UNITY_5_3_OR_NEWER
        /// <summary>行军任务独占的成本，拥挤时按实际耗时缩小每块的槽数。</summary>
        public readonly RevSliceCost MarchCost = new RevSliceCost();
        /// <summary>预警覆盖一行的历史成本。</summary>
        public readonly RevSliceCost CoverageCost = new RevSliceCost();
        /// <summary>申报时的固定步，若已推进则不再准备旧步。</summary>
        private long _offeredTick;
        /// <summary>布阵和交火分别使用自己的准备窗口。</summary>
        private EndlessPhase _offeredPhase;
        /// <summary>当前局次的申报身份，重开或读档时清除。</summary>
        private EndlessRun _offeredRun;
        /// <summary>预计单块超过十分之一毫秒时使用更小的连续前缀。</summary>
        private int MarchBlockSize => MarchCost.ExpectedMs > .1 ? 8 : 32;

        /// <summary>服务核对局次、阶段、固定步和棋盘版本，流程层另查暂停和换景。行军组件版本在实际计算时复核。</summary>
        public bool MarchStillCurrent()
        {
            return Run != null && ReferenceEquals(Run, _offeredRun) && Run.phase == _offeredPhase && TickCount == _offeredTick &&
                Board.TopologyVersion == _rayDraft.Version && Board.RosterVersion == _rayDraft.Roster;
        }
#endif
        /// <summary>布阵期只申报静态射线，交火期预排下次行军。预计刷怪时不抢算，不生成敌人或修改坐标。</summary>
        public void PrepareMarch(int frame, float step, Func<bool> valid = null)
        {
#if UNITY_EDITOR
            if (ImmediateMarchForCheck)
            {
                return;
            }
#endif
            if (Run == null || (Run.phase != EndlessPhase.Fighting && Run.phase != EndlessPhase.Formation))
            {
                return;
            }
            bool march = Run.phase == EndlessPhase.Fighting && Run.seconds + step < Run.nextSpawn && Horde.ActiveCount >= 64 &&
                (_rankSource != Horde || _rankVersion != Horde.PresentationVersion || _rankCursor != _rankCount);
#if UNITY_5_3_OR_NEWER
            _offeredRun = Run;
            _offeredPhase = Run.phase;
            _offeredTick = TickCount;
            var scheduler = RevFrameScheduler.Shared;
            if (_rayDraft.Version != Board.TopologyVersion || _rayDraft.Roster != Board.RosterVersion)
            {
                _rayDraft.Version = Board.TopologyVersion;
                _rayDraft.Roster = Board.RosterVersion;
                _rayDraft.Owner = this;
                _rayDraft.Direction = _rayDraft.Cursor = 0;
            }
            if (_rayDraft.Direction < 4 && Units.Count > 0)
            {
                int left = (4 - _rayDraft.Direction) * (Units.Count + 1) - _rayDraft.Cursor;
                scheduler.Offer(frame, _rayDraft, _rayDraft.Cost, RevFramePriority.Speculative, 6, Math.Max(1, left), 3, .06, valid);
            }
            if (Run.phase == EndlessPhase.Fighting)
            {
                // 只为已出现在出生序前缀中的横向来敌准备阻挡行，绝不缓存存活结论。
                if (_blockerDraft.Pending != 0 && _blockerDraft.Version == Board.TopologyVersion)
                {
                    scheduler.Offer(frame, _blockerDraft, _blockerDraft.Cost, RevFramePriority.Preparation, 1,
                        _blockerDraft.Count, 3, .12, valid);
                }
                Board.SkillCoverage.OfferRows(frame, Run.seconds, step, CoverageCost, valid);
            }
            if (march)
            {
                int ready = _rankSource == Horde && _rankVersion == Horde.PresentationVersion ? _rankCursor : 0;
                int blocks = (Horde.ActiveCount - ready + MarchBlockSize - 1) / MarchBlockSize;
                bool light = scheduler.LimitMs > 1;
                scheduler.Offer(frame, this, MarchCost, RevFramePriority.Due, 1, blocks, light ? 12 : 4, light ? .5 : .25, valid);
            }
#else
            if (march)
            {
                RevFrameScheduler.Shared.Run(frame, this, 4, .25);
            }
#endif
        }

        /// <summary>分离名单重建与逐槽名次，始终沿用同一出生序。到期时仍然从实际游标续算。</summary>
        bool IRevFrameWork.Step()
        {
            bool rebuild = Horde.BirthOrderDirty;
            EnsureMarchOrder();
            if (!rebuild)
            {
#if UNITY_5_3_OR_NEWER
                RankThrough(Math.Min(_rankCount, _rankCursor + MarchBlockSize), true);
#else
                RankThrough(Math.Min(_rankCount, _rankCursor + 32));
#endif
            }
            return _rankCursor == _rankCount;
        }

        /// <summary>在最新刷怪结果上复核预排，来不及的工作在原来的行军入口同步补完。</summary>
        private void RankHordeQueues()
        {
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION)
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            EnsureMarchOrder();
#if UNITY_5_3_OR_NEWER
            if (_rankCursor > 0)
            {
                MarchCost.RecordOutcome(true);
            }
            _blockerDraft.Clear();
#endif
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ReusedMarchSlots += _rankCursor;
            ImmediateMarchSlots += _rankCount - _rankCursor;
#endif
            RankThrough(_rankCount);
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION)
            // 包括核对出生序、版本失效后重建和剩余名次，止于真正移动之前。
            MarchCost.RecordTail(System.Diagnostics.Stopwatch.GetTimestamp() - began);
#endif
            _rankSource = null;
        }

        /// <summary>只有快照身份、所有写入及槽位顺序均未改变才能继续。旧名次只会被当前活跃槽覆盖后读取。</summary>
        private void EnsureMarchOrder()
        {
            EndlessHordeComponents horde = Horde;
            if (ReferenceEquals(_rankSource, horde) && _rankVersion == horde.PresentationVersion)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_rankSource != null)
            {
                InvalidMarchSlots += _rankCursor;
            }
#endif
#if UNITY_5_3_OR_NEWER
            if (_rankSource != null && _rankCursor > 0)
            {
                MarchCost.RecordOutcome(false);
            }
            _blockerDraft.Clear();
#endif
            if (_queueRank.Length != horde.Length)
            {
                _queueRank = new int[horde.Length];
            }
            _rankCount = horde.RefreshBirthOrder();
            Array.Clear(_laneCounts, 0, _laneCounts.Length);
            _rankCursor = 0;
            _rankSource = horde;
            _rankVersion = horde.PresentationVersion;
        }

        /// <summary>沿原出生序累加每个门、行和敌种的名次。游标指向下一枚，无需清空一千多个空槽。</summary>
        private void RankThrough(int end, bool predictRows = false)
        {
            while (_rankCursor < end)
            {
                int slot = _rankSource.BirthSlot(_rankCursor++);
                EndlessHorde h = _rankSource[slot];
                int bucket = LaneOf(h) * 2 + (h.kind == 0 ? 0 : 1);
                _queueRank[slot] = _laneCounts[bucket]++;
#if UNITY_5_3_OR_NEWER
                if (predictRows && h.kind == 0 && h.gate < 2)
                {
                    int row = Math.Min(8, (bucket >> 1) & 15);
                    if (_marchBlockerTopology != Board.TopologyVersion || _marchBlockerCounts[row] < 0)
                    {
                        _blockerDraft.Mark(this, row);
                    }
                }
#endif
            }
        }

        /// <summary>出生口编号：哪一侧 × 第几行。旧存档里上下门点的敌人也有自己的口，不会和左右混排。</summary>
        private static int LaneOf(EndlessHorde h)
        {
            // 行列号夹到 0~15：被击退/特殊出生时坐标可能略出界，不能越出队伍桶。
            return Mathf.Clamp(h.gate, 0, 3) * 16 + Mathf.Clamp(Mathf.RoundToInt(h.gate < 2 ? h.y : h.x), 0, 15);
        }
        /// <summary>按活动槽顺序行军、处理门点并提交伤害。每步共享的配置与波速先读一次。</summary>
        internal void UpdateHorde(float step)
        {
            RankHordeQueues();
            int active = Horde.ActiveCount;
            float waveSpeed = WaveSpeedScale();
            float slowedSpeed = 1 - V("SlowRatio");
            float queueSpacing = V("GateQueueSpacing");
            int lastQueueRow = N("GateQueueRows") - 1;
            float gateWait = V("GateWait");
            float warningSeconds = V("WarningSeconds");
            if (_marchSlots.Length != Horde.Length)
            {
                _marchSlots = new int[Horde.Length];
            }
            // 行军会改成员，按原槽序冻结本步入口名单。新生槽仍留到下一步参加行军。
            Horde.CopyActiveTo(_marchSlots);
            for (int cursor = 0; cursor < active; cursor++)
            {
                int i = _marchSlots[cursor];
                if (!Horde[i].active)
                {
                    continue;
                }
                EndlessHorde h = Horde[i];
                if (h.burnUntil > Run.seconds && h.burnAt <= Run.seconds)
                {
                    ReportDamage(h.id, new Vector2(h.x, h.y), Mathf.Min(h.hp, h.burnDamage), GameSide.Enemy);
                    h.hp -= h.burnDamage;
                    h.burnAt = Run.seconds + 1;
                }
                float speed = h.frozenUntil > Run.seconds ? 0 : h.speed * waveSpeed * (h.slowUntil > Run.seconds ? slowedSpeed : 1);
                if (h.kind == 0 && h.gate < 2)
                {
                    // 普通杂兵：沿自己那一行涌进棋盘（见 MarchHorde），和棋子正面火拼。
                    MarchHorde(ref h, speed * step, _queueRank[i], queueSpacing, slowedSpeed);
                    Horde[i] = h;
                    if (h.hp <= 0)
                    {
                        KillHorde(i);
                    }
                    else if (h.arrivedAt > 0 && Run.seconds - h.arrivedAt >= gateWait && Run.gateNext[h.gate] <= Run.seconds && Run.gateWarnings[h.gate] == 0)
                    {
                        Run.gateWarnings[h.gate] = Run.seconds + warningSeconds;
                    }
                    continue;
                }
                float distance = (h.gate == 0 ? -h.x : h.gate == 1 ? h.x - 8 : h.gate == 2 ? -h.y : h.y - 8);
                // 同一行按到达先后排队：第 0 名贴着棋盘边，后面的每名退后一个层距；
                // 前排被打死，后排的名次跟着变小，自然往前补位，看起来就是一波接一波往里涌。
                float queueDistance = 0.6f + Mathf.Min(_queueRank[i], lastQueueRow) * queueSpacing;
                if (distance > queueDistance)
                {
                    if (h.gate == 0)
                    {
                        h.x += speed * step;
                    }
                    else if (h.gate == 1)
                    {
                        h.x -= speed * step;
                    }
                    else if (h.gate == 2)
                    {
                        h.y += speed * step;
                    }
                    else
                    {
                        h.y -= speed * step;
                    }
                }
                else if (h.arrivedAt == 0)
                {
                    h.arrivedAt = Run.seconds;
                }
                if (h.arrivedAt > 0 && Run.seconds - h.arrivedAt >= gateWait && Run.gateNext[h.gate] <= Run.seconds && Run.gateWarnings[h.gate] == 0)
                {
                    Run.gateWarnings[h.gate] = Run.seconds + warningSeconds;
                }
                Horde[i] = h;
                if (h.hp <= 0)
                {
                    KillHorde(i);
                }
                else if (h.kind > 0 && h.arrivedAt > 0 && Run.seconds - h.arrivedAt >= warningSeconds)
                {
                    TryEnterBoard(i);
                }
            }
            int arrived = 0;
            bool gatesRead = false;
            for (int gate = 0; gate < Run.gateWarnings.Length; gate++)
            {
                if (Run.gateWarnings[gate] > 0 && Run.gateWarnings[gate] <= Run.seconds)
                {
                    // 只在首个到期门点扫描一次行军结束后的活跃槽。伤害条件和逐门提交次序保持原样。
                    if (!gatesRead)
                    {
                        for (int cursor = 0; cursor < Horde.ActiveCount; cursor++)
                        {
                            var current = Horde[Horde.ActiveSlot(cursor)];
                            if (current.arrivedAt > 0 && (uint)current.gate < 4)
                            {
                                arrived |= 1 << current.gate;
                            }
                        }
                        gatesRead = true;
                    }
                    if ((arrived & (1 << gate)) != 0)
                    {
                        if (Run.riskKind == 0 && Run.relicGate == gate)
                        {
                            Run.relicHp = Mathf.Max(0, Run.relicHp - V("HordeAttack"));
                        }
                        else
                        {
                            DamageHeart(V("HordeAttack"), "门点" + (gate + 1) + "突破投射");
                        }
                    }
                    Run.gateWarnings[gate] = 0;
                    Run.gateNext[gate] = Run.seconds + gateWait;
                }
            }
        }
#if UNITY_5_3_OR_NEWER
        /// <summary>从行军预排名单收集最多九个行号。只在相邻显示帧间保存行号，缓存由原棋盘维护。</summary>
        private sealed class BlockerDraft : IRevFrameWork
        {
            /// <summary>当前无尽服务，不跨局借用。</summary>
            private EndlessService _owner;
            /// <summary>尚未填充的行掩码。</summary>
            internal int Pending;
            /// <summary>当前行掩码对应的占格版本。</summary>
            internal int Version;
            /// <summary>剩余不重复行数，供预算预测。</summary>
            internal int Count;
            /// <summary>预备一行的独立成本。</summary>
            internal readonly RevSliceCost Cost = new RevSliceCost();

            /// <summary>同一行只登记一次。拓扑变化先清理旧行。</summary>
            internal void Mark(EndlessService owner, int row)
            {
                if (Version != owner.Board.TopologyVersion)
                {
                    Clear();
                    Version = owner.Board.TopologyVersion;
                }
                _owner = owner;
                int bit = 1 << row;
                if ((Pending & bit) == 0)
                {
                    Pending |= bit;
                    Count++;
                }
            }

            /// <summary>每次只填一行。失效时交给原查询重新读取，绝不提前移动杂兵。</summary>
            public bool Step()
            {
                if (Pending == 0 || _owner == null || Version != _owner.Board.TopologyVersion)
                {
                    Clear();
                    return true;
                }
                int row = 0;
                while ((Pending & (1 << row)) == 0)
                {
                    row++;
                }
                Pending &= ~(1 << row);
                Count--;
                _owner.ReadMarchBlockers(row);
                return Pending == 0;
            }

            /// <summary>固定步、读档或重新排位时撤销未执行的行。</summary>
            internal void Clear()
            {
                Pending = Count = 0;
                _owner = null;
            }
        }

        /// <summary>每个服务独占的行阻挡预排器。</summary>
        private readonly BlockerDraft _blockerDraft = new BlockerDraft();
        /// <summary>真正获调度的预排块数，不等于命中次数。</summary>
        public long BlockerSteps => _blockerDraft.Cost.Blocks;
#endif
        /// <summary>杂兵停在挡路棋子/棋心前多远（格）：略小于一格，看起来是贴脸肉搏而不是重叠。几何容差，不是数值。</summary>
        private const float ContactGap = .85f;
        /// <summary>无尽盘的边长，单位格。阻挡缓存按固定九路棋盘排列。</summary>
        private const int MarchBoardSide = 9;
        /// <summary>按行收集可能阻挡的棋子和中心断点，只保留当前占格版本的引用。</summary>
        private readonly Piece[] _marchBlockers = new Piece[MarchBoardSide * MarchBoardSide];
        /// <summary>与棋子缓存同下标的列号。每行由小到大，右侧队伍逆序读取。</summary>
        private readonly int[] _marchBlockerColumns = new int[MarchBoardSide * MarchBoardSide];
        /// <summary>每行已缓存的候选数量；-1 表示该行尚未在当前版本读取。</summary>
        private readonly int[] _marchBlockerCounts = { -1, -1, -1, -1, -1, -1, -1, -1, -1 };
        /// <summary>缓存对应的棋盘占格版本。放置、移动或移除后，下次访问会重新读取当行。</summary>
        private int _marchBlockerTopology = -1;

        /// <summary>归还上一版棋盘的引用；也用于离场，避免竞技场清空后继续引用旧棋。</summary>
        private void ClearMarchBlockers()
        {
            _marchBlockerTopology = -1;
            Array.Clear(_marchBlockers, 0, _marchBlockers.Length);
            for (int row = 0; row < _marchBlockerCounts.Length; row++)
            {
                _marchBlockerCounts[row] = -1;
            }
        }

        /// <summary>只填本次有人访问的行。缓存按占格版本失效，普通掉血不触发全盘重读。</summary>
        private int ReadMarchBlockers(int row)
        {
            int version = Board.TopologyVersion;
            if (_marchBlockerTopology != version)
            {
                ClearMarchBlockers();
                _marchBlockerTopology = version;
            }

            int count = _marchBlockerCounts[row];
            if (count >= 0)
            {
                return count;
            }

            count = 0;
            int start = row * MarchBoardSide;
            for (int col = 0; col < MarchBoardSide; col++)
            {
                // 旧规则在中心行遇到棋心即停止。即使该格没有棋子，也要把这个位置放在原遍历顺序中。
                Piece piece = Board.GetPiece(new BoardPos(col, row));
                if (piece != null || (row == 4 && col == 4))
                {
                    _marchBlockers[start + count] = piece;
                    _marchBlockerColumns[start + count] = col;
                    count++;
                }
            }
            _marchBlockerCounts[row] = count;
            return count;
        }

        /// <summary>按来敌方向读取同一行的候选。棋心断点与半格边界沿用原判定，空路返回中心列。</summary>
        private Piece FindMarchBlocker(int row, int gate, float x, out int column)
        {
            float dir = gate == 0 ? 1 : -1;
            int count = ReadMarchBlockers(row);
            int start = row * MarchBoardSide;
            for (int step = 0; step < count; step++)
            {
                int index = start + (gate == 0 ? step : count - 1 - step);
                int col = _marchBlockerColumns[index];
                if ((col - x) * dir < -.5f)
                {
                    continue;
                }
                if (row == 4 && col == 4)
                {
                    break;
                }
                Piece piece = _marchBlockers[index];
                if (piece != null && piece.Side == GameSide.Player && piece.IsAlive)
                {
                    column = col;
                    return piece;
                }
            }
            column = 4;
            return null;
        }

        /// <summary>
        /// 杂兵涌入（吸血鬼幸存者式“敌潮压上来”）：
        ///   1. 沿所在行朝棋盘中心前进，前方第一枚己方棋子就是“墙”，停在墙前 ContactGap 处；
        ///   2. 同一行的后来者按排队名次依次退后 GateQueueSpacing，前排倒下后排自动顶上；
        ///   3. 排头贴住棋子时，每 EnemyAttackSeconds 秒对它造成一次 HordeAttack 伤害（随巡回成长，同棋心伤害口径）；
        ///   4. 整行没有棋子挡（或挡在前面的就是棋心）时，排头冲到中心列算“突破”，沿用原有的门点预警 + 打棋心规则。
        /// 杂兵不占格、不参与围棋连通块，所以能穿过盘内的敌方入侵者；只有己方棋子能挡住它们——这正是布阵的意义。
        /// 层距和减速后的倍率由本模拟步传入。占格候选按拓扑版本复用，阵营和生死仍逐次读取。
        /// 前一槽击杀、移动或移除挡路棋子后，下一槽立即按当前棋盘判断。
        /// </summary>
        private void MarchHorde(ref EndlessHorde h, float move, int rank, float queueSpacing, float slowedSpeed)
        {
            int row = Mathf.Clamp(Mathf.RoundToInt(h.y), 0, 8);
            float dir = h.gate == 0 ? 1 : -1;
            Piece blocker = FindMarchBlocker(row, h.gate, h.x, out int column);
            float front = column - dir * ContactGap;
            float stop = front - dir * rank * queueSpacing;
            float remaining = (stop - h.x) * dir;
            if (remaining > .01f)
            {
                h.x += dir * Mathf.Min(move, remaining);
                remaining = (stop - h.x) * dir;
            }
            bool engaged = rank == 0 && remaining <= .05f;
            h.arrivedAt = engaged && blocker == null ? (h.arrivedAt > 0 ? h.arrivedAt : Run.seconds) : 0;
            if (!engaged || blocker == null || h.attackAt > Run.seconds)
            {
                return;
            }
            h.attackAt = Run.seconds + V("EnemyAttackSeconds") / (h.slowUntil > Run.seconds ? slowedSpeed : 1);
            EndlessUnit victim = Find(blocker.Id);
            HurtPlayer(victim, V("HordeAttack") * HordeAttackScale(), null);
            // 敌方斩击回执：表现层用六章近战斩击画出“杂兵砍棋子”。
            ImpactFx(new Vector2(h.x, h.y), Position(blocker), 6, 0, 0, PieceKind.Swordman, true, 0);
        }
        /// <summary>杂兵攻击随巡回与难度的成长倍率，与 DamageHeart 同一口径，保证打棋子和打棋心一样随难度变强。</summary>
        private float HordeAttackScale()
        {
            float scale = (1 + Math.Min(Run.circuit - 1, N("CircuitAttackCap")) * V("CircuitAttackGrowth")) * WaveAttackScale();
            return scale * (Run.difficulty == 1 ? V("DifficultyAttack") : 1);
        }
        /// <summary>生成入侵者。</summary>
        private bool SpawnInvader(bool elite, int boss)
        {
            return QueueInvader(elite, boss);
        }
        /// <summary>返回无尽对局的伤害棋心结果。</summary>
        private void DamageHeart(float amount, string source)
        {
            float scale = HordeAttackScale();
            if (Run.heartShieldUntil > Run.seconds)
            {
                return;
            }
            if (Run.breakthroughs.Contains(2) && amount * scale >= V("HeartShieldTrigger") && Run.heartShieldReady <= Run.seconds)
            {
                Run.heartShieldUntil = Run.seconds + V("HeartShieldSeconds");
                Run.heartShieldReady = Run.seconds + V("MinuteSeconds");
            }
            Run.heartDamageEvents++;
            float heartBefore = Run.heart;
            Run.heart = Mathf.Max(0, Run.heart - amount * scale);
            RevEvent.DispatchEvent<YayaCombatFact>(Events.YayaCombatObserved, new YayaCombatFact(2, GameSide.Player, Mathf.CeilToInt(heartBefore - Run.heart)));
            Run.lastDamage = source;
            Impact(new Vector2(4, 9), new Vector2(4, 4), 6, 1);
        }
    }
}
