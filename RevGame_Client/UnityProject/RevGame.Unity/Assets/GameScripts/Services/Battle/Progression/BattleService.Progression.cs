// ============================================================
// BattleService.Progression.cs —— 战斗服务的成长与回合推进部分。
// partial 只是把同一个服务按职责拆文件，不是另一份服务或单例。
// 奖励先生成后消费；只有「选择成功」才会开下一章，重复点击不能重复领奖。
// ============================================================
using RevGame.Patches;
using System;
using System.Collections.Generic;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    // partial 片段：与其他 BattleService.*.cs 共享同一实例，完整类说明见 Simulation/BattleService.cs。
    public sealed partial class BattleService
    {
        /// <summary>本章 Boss 后的三选一候选；生成后只能消费一次，重复点击会被拒绝。</summary>
        private readonly List<RewardDef> _rewards = new List<RewardDef>();
        // ★ 开局解锁的棋种来自 PieceConfig.UnlockedAtStart，而战斗服务在启动入口注册时配置表还没加载完，
        // 所以不能在字段初始化里读配置——第一次真正用到时才从配置创建，之后随运行保留解锁进度。
        private HashSet<PieceKind> _unlockedKindsStore;
        /// <summary>
        /// 已解锁棋种，首次使用时才从配置创建。
        /// 为什么延迟：服务在启动入口注册时配置表还没加载完，字段初始化里读表会拿到空集合。
        /// </summary>
        private HashSet<PieceKind> _unlockedKinds => _unlockedKindsStore ?? (_unlockedKindsStore = PieceCatalog.CreateInitialUnlockedSet());
        /// <summary>跨回合保留的全队攻击加成（跳过强化、奖励等）；准备增益另算，不混在一起。</summary>
        private float _attackBonus;
        /// <summary>跨回合保留的攻击提速加成；只影响出手频率，不影响移动。</summary>
        private float _speedBonus;
        /// <summary>跨回合保留的额外气数；会改变围困判定，改动后必须 RefreshGoState。</summary>
        private int _libertyBonus;
        /// <summary>下一回合额外塞进手牌的奖励棋种；发牌时先占一个槽位，避免超限被丢。</summary>
        private PieceKind? _rewardCard;
        /// <summary>已开过的战役数；奖励池据此解锁更高档选项，退出重进不会清零。</summary>
        private int _campaignsStarted;
        /// <summary>整局是否已结束；防止结算按钮重复触发通关事件。</summary>
        private bool _finished;
        /// <summary>奖励候选只读视图；真实领取必须走 ChooseReward，不能由界面自己加属性。</summary>
        public IReadOnlyList<RewardDef> Rewards
        {
            get
            {
                return _rewards.AsReadOnly();
            }
        }
        /// <summary>持有眼位石数量；每局开始归零，只有选中补眼奖励才会增加。</summary>
        public int EyeStones
        {
            get; private set;
        }
        /// <summary>
        /// 是否处于“点金色空格补眼”的模式；与手牌、棋子选择互斥。
        /// </summary>
        public bool EyeStoneSelected
        {
            get; private set;
        }
        /// <summary>
        /// 当前可以挑战的最高章节。默认开放模式可直达六章，进度模式按实际通关推进。
        /// </summary>
        public int UnlockedChapter { get; private set; } = Consts.ContentOpenByDefault ? Consts.ChapterCount : 1;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>GM 验收读取战斗实际发牌池使用的已解锁棋种数。</summary>
        public int UnlockedPieceKindCountForDevelopment => _unlockedKinds.Count;

        /// <summary>GM 验收用于对照已解锁棋种的配置总数。</summary>
        public int ConfiguredPieceKindCountForDevelopment => GameConfig.Current.PieceOrder.Count;

        /// <summary>GM解锁本次运行的全部章节。服务拥有解锁值；不伪造通关、发奖励或改当前战役，退出程序后不保存。</summary>
        public int UnlockAllChaptersForDevelopment()
        {
            // 重复执行不重复广播；使用项目章节总数，避免GM与正式选关范围不一致。
            if (UnlockedChapter < Consts.ChapterCount)
            {
                UnlockedChapter = Consts.ChapterCount;
                RevEvent.DispatchEvent(Events.ProgressChanged);
            }
            return UnlockedChapter;
        }
#endif

        /// <summary>HUD 展示的全队通用攻击加成，包含本场 Boss 战随时间获得的攻击比例。</summary>
        public float TeamAttackBonus
        {
            get
            {
                return _attackBonus + ClassBonus(GameSide.Player) + _combatAttackBonus + _prepAttack + BossPlayerAttackBonus;
            }
        }
        /// <summary>本场 Boss 战的玩家棋子攻击加成，范围 0 到 1。复用每回合重置的战斗时钟。</summary>
        private float BossPlayerAttackBonus
        {
            get
            {
                if (!IsBossRound || Phase != GamePhase.Battle)
                {
                    return 0f;
                }
                return System.Math.Min(1f, _battleElapsed / Balance.BossPlayerAttackRampSeconds);
            }
        }
        /// <summary>持久强化、本轮奖励和战斗成长在普攻计时中相加；HUD读取同一组加成。</summary>
        public float TeamAttackSpeedBonus => _speedBonus + _roundSpeedBonus + _combatHasteBonus;

        /// <summary>伤害先乘准备期减伤，再除以战斗防御。反推同等的防御倍率，避免把两种百分比直接相加。</summary>
        public float TeamDefenseBonus => (1f + _combatDefenseBonus) / (1f - _prepDamageReduction) - 1f;

        /// <summary>从选关界面开一局；只保留局外解锁，清掉上局战斗增益，避免反复进出刷强化。</summary>
        public bool BeginCampaign(int chapter)
        {
            if (chapter < 1 || chapter > UnlockedChapter)
            {
                return Reject("这一章尚未解锁");
            }
            return BeginCampaignAtRound(chapter, 1);
        }
        /// <summary>普通入口与开发章回直达共享战役重置。敌阵、手牌与胜负沿用真实配置。</summary>
        private bool BeginCampaignAtRound(int chapter, int round)
        {
            if (LevelCatalog.GetRound(chapter, round) == null)
            {
                return Reject("目标关卡配置不存在");
            }
            _playedPairs.Clear();
            _campaignsStarted++;
            _attackBonus = 0f;
            _speedBonus = 0f;
            _libertyBonus = 0;
            EyeStones = 0;
            EyeStoneSelected = false;
            SelectedPieceId = 0;
            _rewardCard = null;
            _rewards.Clear();
            _finished = false;
            _playerPieces.Clear();
            ChapterScore = 0;
            CombatScore = 0;
            RevEvent.DispatchEvent(Events.ProgressChanged);
            return StartRound(chapter, round);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发版 Boss 测试与原有规则检查共用的第十回合开局入口。</summary>
        public bool BeginBossCampaignForDevelopment(int chapter)
        {
            return BeginCampaignRoundForDevelopment(chapter, Balance.BossRoundIndex);
        }

        /// <summary>开发专用：新 Battle 域按章回重开战役并清旧强化，进入时不发通关或奖励。</summary>
        internal bool BeginCampaignRoundForDevelopment(int chapter, int round)
        {
            // 先校验目标和强化的归属，失败时保留当前盘面。
            if (chapter < 1 || chapter > Consts.ChapterCount || round < 1 || round > Balance.BossRoundIndex)
            {
                return Reject("章回超出配置范围");
            }
            var target = LevelCatalog.GetRound(chapter, round);

            if (target == null || (round == Balance.BossRoundIndex && !target.IsBoss))
            {
                return Reject("目标章回缺少有效配置");
            }
            if (_automationBoostOwner != null && _automationBoostOwner != this)
            {
                return Reject("另一份自动化仍持有战斗增益，请先结束该测试");
            }
            ClearAutomationBoost(this);
            return BeginCampaignAtRound(chapter, round);
        }
#endif

        /// <summary>战败时回退一轮。战报和实际推进都从此处取得目标回合。</summary>
        public int DefeatRetryRound => System.Math.Max(1, Round - 1);

        /// <summary>结算播报后推进回合。失败回退一轮，首轮留在首轮；最终 Boss 通关只派发一次。</summary>
        public bool ContinueRound()
        {
            if (Phase != GamePhase.Settle)
            {
                return Reject("请先完成当前战斗并查看结算");
            }
            if (_finished)
            {
                return Reject("本局已经结束，请返回主界面");
            }
            // 先按结算胜负分流。战败重试指定回合，普通胜利推进回合，首领胜利才进入章节交付。
            if (_lastWinner != GameSide.Player)
            {
                return StartRound(Chapter, DefeatRetryRound);
            }
            if (!IsBossRound)
            {
                return StartRound(Chapter, Round + 1);
            }
            // 仅在章节首领胜利后推进可选章号，再广播进度给当前界面。
            UnlockedChapter = System.Math.Min(Consts.ChapterCount, System.Math.Max(UnlockedChapter, Chapter + 1));
            RevEvent.DispatchEvent(Events.ProgressChanged);

            if (Chapter == Consts.ChapterCount)
            {
                _finished = true;
                RevEvent.DispatchEvent<bool>(Events.GameFinished, true);
                return true;
            }
            // 尚有下一章时先进入奖励状态并构建候选，界面收到通知时才能读到完整的三选一。
            Phase = GamePhase.Reward;
            BuildRewards();
            RevEvent.DispatchEvent(Events.PhaseEnterReward);
            return true;
        }
        /// <summary>
        /// 按奖励表生成三选一候选：先按权重抽不重复的项，再写入 _rewards 并广播。
        /// 失败时宁可给出保底项，也不能让结算界面出现空白选项。
        /// </summary>
        private void BuildRewards()
        {
            _rewards.Clear();
            var candidates = new List<RewardDef>();
            PieceKind duplicate = PickUnlockedKind();
            candidates.Add(new RewardDef(RewardKind.DuplicateCard, duplicate, BoostKind.Attack));
            candidates.Add(new RewardDef(RewardKind.TeamBoost, duplicate, (BoostKind)_random.Next(3)));
            var locked = new List<PieceKind>();
            foreach (PieceKind kind in System.Enum.GetValues(typeof(PieceKind)))
            {
                if (!_unlockedKinds.Contains(kind))
                {
                    locked.Add(kind);
                }
            }

            if (locked.Count > 0)
            {
                candidates.Add(new RewardDef(RewardKind.NewPiece, locked[_random.Next(locked.Count)], BoostKind.Attack));
            }
            // 测试包和普通网页版开放眼位石的奖励资格，实际数量由玩家领取。
            if (Consts.ContentOpenByDefault || _campaignsStarted >= RewardCatalog.UnlockAfterCampaigns(RewardKind.EyeStone))
            {
                candidates.Add(new RewardDef(RewardKind.EyeStone, PieceKind.Shield, BoostKind.Liberty));
            }
            // 解锁池耗尽而眼位石尚未开放时，用不同的强化内容补齐三项，不能显示一个无效的「新棋子」。
            if (candidates.Count < 3)
            {
                BoostKind other = (BoostKind)(((int)candidates[1].Boost + 1) % 3);
                candidates.Add(new RewardDef(RewardKind.TeamBoost, duplicate, other));
            }
            while (_rewards.Count < 3)
            {
                int total = 0;
                foreach (var option in candidates)
                {
                    total += RewardWeight(option.Kind);
                }
                int roll = _random.Next(total);
                int chosen = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    roll -= RewardWeight(candidates[i].Kind);

                    if (roll < 0)
                    {
                        chosen = i;
                        break;
                    }
                }

                _rewards.Add(candidates[chosen]);
                candidates.RemoveAt(chosen);
            }
        }
        /// <summary>
        /// 计算某类奖励的抽取权重：人数落后等局势会提高对应奖励的权重。
        /// 权重值来自配置表，本方法只负责把局势换算成倍率。
        /// </summary>
        private int RewardWeight(RewardKind kind)
        {
            // 基础权重与“人数落后时的额外权重”都来自 RewardConfig；落后判定的倍数来自 Reward.OutnumberedFactor。
            bool outnumbered = GameRulesPatch.Outnumbered(_board.GetPiecesOf(GameSide.Player).Count,
                _board.GetPiecesOf(GameSide.Enemy).Count, Balance.RewardOutnumberedFactor);
            return RewardCatalog.WeightOf(kind, outnumbered);
        }
        /// <summary>
        /// 领取第 index 个奖励并推进下一章。
        /// 必须校验阶段、索引和“是否已领过”，重复点击不能重复加属性。
        /// </summary>
        public bool ChooseReward(int index)
        {
            if (Phase != GamePhase.Reward)
            {
                return Reject("当前没有待选择的章节奖励");
            }
            if (index < 0 || index >= _rewards.Count)
            {
                return Reject("奖励编号超出范围");
            }
            RewardDef reward = _rewards[index];
            switch (reward.Kind)
            {
                case RewardKind.TeamBoost:

                    // 加成量来自 RewardBoostConfig；奖励卡上的说明文字用的是同一个数，所以“看到的”和“拿到的”一致。
                    if (reward.Boost == BoostKind.Attack)
                    {
                        _attackBonus += RewardCatalog.BoostAmount(BoostKind.Attack);
                    }
                    else

                        if (reward.Boost == BoostKind.Speed)
                        {
                            _speedBonus += RewardCatalog.BoostAmount(BoostKind.Speed);
                        }
                        else
                        {
                            _libertyBonus += (int)RewardCatalog.BoostAmount(BoostKind.Liberty);
                        }
                    break;
                case RewardKind.NewPiece:
                    _unlockedKinds.Add(reward.PieceKind);
                    break;
                case RewardKind.DuplicateCard:
                    _rewardCard = reward.PieceKind;
                    break;
                case RewardKind.EyeStone:
                    EyeStones++;
                    break;
            }
            _rewards.Clear();
            RevEvent.DispatchEvent(Events.ProgressChanged);
            return StartRound(Chapter + 1, 1);
        }
        /// <summary>按钮与提交共用的判定。已经落子或离开末轮准备阶段时返回原因。</summary>
        public string SkipRoundBlockReason
        {
            get
            {
                if (Phase != GamePhase.Prepare || Round != Balance.NormalRoundsPerChapter)
                {
                    return "只能在第 " + Balance.NormalRoundsPerChapter + " 回合准备阶段跳过";
                }
                return _cardsPlayedThisRound != 0 ? "本回合已落子，不能再跳过换强化" : string.Empty;
            }
        }

        /// <summary>跳轮加成随 Boss 准备态一起发布。若 Boss 敌阵预检失败，恢复点击前的精确数值。</summary>
        public bool SkipRound()
        {
            string reason = SkipRoundBlockReason;
            if (reason.Length > 0)
            {
                return Reject(reason);
            }
            float previous = _attackBonus;
            _attackBonus += Balance.RoundSkipAttackBonus;
            if (!StartRound(Chapter, Balance.BossRoundIndex))
            {
                _attackBonus = previous;
                return false;
            }
            return true;
        }
        /// <summary>
        /// 从已解锁棋种按权重抽一个手牌种类；场上已有同职业时提高其权重。
        /// 只决定“发什么牌”，不扣额度、不落子。
        /// </summary>
        private PieceKind PickUnlockedKind()
        {
            var pool = new List<PieceKind>();
            foreach (PieceKind kind in System.Enum.GetValues(typeof(PieceKind)))
            {
                if (!_unlockedKinds.Contains(kind))
                {
                    continue;
                }
                // 每个已解锁棋种先放基础权重份；场上已有同职业棋子时再多放额外权重份（Hand.KindBaseWeight / Hand.ClassBonusWeight）。
                for (int copy = 0; copy < Balance.HandKindBaseWeight; copy++)
                {
                    pool.Add(kind);
                }
                PieceClass job = PieceCatalog.Get(kind, StarTier.One).Class;

                if (_playerPieces.Exists(p => p.IsAlive && p.Def.Class == job))
                {
                    for (int copy = 0; copy < Balance.HandClassBonusWeight; copy++)
                    {
                        pool.Add(kind);
                    }
                }
            }
            return pool[_random.Next(pool.Count)];
        }
        /// <summary>职业编号从守卫到刺客连续排列，每方各有四个计数槽。</summary>
        private const int ClassCount = (int)PieceClass.Assassin + 1;
        /// <summary>服务独占的双方职业计数。只保存数值，不持有棋子或图鉴。</summary>
        private readonly int[] _classCounts = new int[2 * ClassCount];
        /// <summary>计数对应的棋盘成员版本。武器、生命和移位变化沿用已有计数。</summary>
        private int _classRosterVersion = -1;

        /// <summary>伤害和 HUD 共用职业加成。仅在成员变化后重数棋子，门槛与比例仍读取当前配置。</summary>
        private float ClassBonus(GameSide side)
        {
            if (_classRosterVersion != _board.RosterVersion)
            {
                // 棋盘名单保持原占格口径。尚未移除的棋子仍计入，尺寸大于一格的棋也只计一次。
                Array.Clear(_classCounts, 0, _classCounts.Length);
                foreach (Piece piece in _board.Pieces)
                {
                    _classCounts[(int)piece.Side * ClassCount + (int)piece.Def.Class]++;
                }
                _classRosterVersion = _board.RosterVersion;
            }
            return ResolveClassBonus(_classCounts.AsSpan((int)side * ClassCount, ClassCount));
        }

        /// <summary>以相同职业顺序逐项累加达标加成，保持原浮点顺序。缓存只覆盖人数，数值表热更新后直接生效。</summary>
        private static float ResolveClassBonus(ReadOnlySpan<int> counts)
        {
            float bonus = 0f;
            foreach (int count in counts)
            {
                // 同职业在场数量每达到一档门槛，加一次职业加成（门槛与加成比例都在“战斗数值参数.xlsx”）。
                if (count >= Balance.ClassThresholdLow)
                {
                    bonus += Balance.ClassAttackBonus;
                }
                if (count >= Balance.ClassThresholdHigh)
                {
                    bonus += Balance.ClassAttackBonus;
                }
            }

            return bonus;
        }
        // 每种棋的成功打牌数跨轮累计，重开一局才清零；刷新、落子失败、自动援军均不计数。
        private readonly Dictionary<PieceKind, int> _playedPairs = new Dictionary<PieceKind, int>();

        /// <summary>每成功打出第二张同类牌，给场上已有同类棋升一级；新牌照常留在指定格。</summary>
        private void RegisterPlayedPair(PieceKind kind, Piece placed)
        {
            int count;
            _playedPairs.TryGetValue(kind, out count);
            _playedPairs[kind] = ++count;

            if (count % Balance.UpgradePairsPerStar != 0)
            {
                return;
            }
            // 优先最早入场的棋，四次同类牌可把第一颗逐步养到三星；满星后再培养下一颗。
            Piece original = _playerPieces.Find(p => p != placed && p.IsAlive && p.Def.Kind == kind && p.Def.Star < StarTier.Three);

            if (original == null)
            {
                return;
            }
            UpgradePiece(original);
        }
        /// <summary>
        /// 原位升星：替换定义、刷新最大生命与攻击，并广播升级事件。
        /// 不新建棋子，避免棋盘上出现“旧棋消失、新棋出生”的假移动。
        /// </summary>
        private void UpgradePiece(Piece piece)
        {
            if (!piece.UpgradeInPlace())
            {
                return;
            }
            RefreshGoState();
            RevEvent.DispatchEvent<int>(Events.PieceMerged, piece.Id);
            RevEvent.DispatchEvent<int>(Events.PieceHpChanged, piece.Id);
        }
    }
}
