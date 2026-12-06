// ============================================================
// Balance.cs —— “战斗数值参数”表（BalanceRule）的类型化读取与校验。
//
// 为什么不直接在业务里 FindByKey("Battle.DurationSeconds")：
// 字符串键拼错只会在运行到那一行时才发现，且每处各写各的默认值。这里在装配阶段一次性读出全部参数并校验：
//   · 代码需要的键缺了        → 报“缺少参数 xxx”
//   · 表里多了代码不认识的键  → 报“多余参数 xxx”（通常是拼错了键，改了却没生效）
//   · 数值越界 / NaN / 非整数 → 报具体范围
// 通过之后业务读 Balance.BattleDurationSeconds 这类强类型只读属性，拿不到 0 这种“悄悄的坏值”。
//
// 加一个新参数：① 在 Excel（战斗数值参数.xlsx）加一行；② 在下面三处各加一行（字段、读取、属性）；③ 导表。
// ============================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using RevGame.Core;
using Revolution;

namespace RevGame.Data
{
    /// <summary>参数表读取器：记录哪些键被读过，用来发现“表里有、代码不认识”的多余键。</summary>
    internal sealed class BalanceReader
    {
        /// <summary>本次配置装配读取的战斗参数表实例。</summary>
        private readonly BalanceRuleTable _table;
        /// <summary>归集本次装配发现的缺值和越界问题，装配完成时统一报告。</summary>
        private readonly List<string> _problems;
        /// <summary>记录读取过的参数键，用于检查表中是否还存在拼错或未消费的条目。</summary>
        private readonly HashSet<string> _used = new HashSet<string>();

        /// <summary>接收参数表和本次共享的问题列表，让各字段校验累积到同一份结果。</summary>
        public BalanceReader(BalanceRuleTable table, List<string> problems)
        {
            _table = table;
            _problems = problems;
        }
        /// <summary>读取指定小数参数并验证有限值和范围，失败时记下原因并用下限继续剩余检查。</summary>
        public float Float(string key, float min, float max)
        {
            _used.Add(key);

            if (!_table.FindByKey(key, out BalanceRule row))
            {
                _problems.Add("BalanceRule 缺少参数 " + key + "（代码需要它，请在“战斗数值参数.xlsx”补一行）");
                return min;
            }
            if (float.IsNaN(row.Value) || float.IsInfinity(row.Value) || row.Value < min || row.Value > max)
            {
                _problems.Add("BalanceRule[" + key + "] = " + row.Value.ToString("R", CultureInfo.InvariantCulture) + " 超出合法范围 [" + GameConfig.Fmt(min) + ", " + GameConfig.Fmt(max) + "]");
                return min;
            }
            return row.Value;
        }
        /// <summary>读取指定整数参数，小数、越界和缺失条目会被记录并暂用下限继续扫描。</summary>
        public int Int(string key, int min, int max)
        {
            _used.Add(key);

            if (!_table.FindByKey(key, out BalanceRule row))
            {
                _problems.Add("BalanceRule 缺少参数 " + key + "（代码需要它，请在“战斗数值参数.xlsx”补一行）");
                return min;
            }
            float v = row.Value;

            if (float.IsNaN(v) || float.IsInfinity(v) || v != (float)Math.Floor(v) || v < min || v > max)
            {
                _problems.Add("BalanceRule[" + key + "] = " + v.ToString("R", CultureInfo.InvariantCulture) + " 必须是 [" + min + ", " + max + "] 内的整数");
                return min;
            }
            return (int)v;
        }
        /// <summary>读完全部参数后调用：表里没被读到的键都是多余的。</summary>
        public void ReportUnused()
        {
            foreach (string key in _table.Keys)
            {
                if (!_used.Contains(key))
                {
                    _problems.Add("BalanceRule 里的参数 " + key + " 代码并不使用（多半是键名拼错，改了不会生效；确需新增请让程序同步读取）");
                }
            }
        }
    }
    /// <summary>一份不可变的参数快照。</summary>
    internal sealed class BalanceValues
    {
        /// <summary>普通棋子攻击配方归属当前配置快照；重新装配时整份替换，热路径不解析字符串。</summary>
        public Dictionary<RevGame.Core.PieceKind, PieceAttackProfile> PieceAttacks;
        // ---- 积分与暴击；所有数值来自Excel，范围在Read中一次性校验。
        public int DeployBatchCount;
        /// <summary>玩家普通攻击暴击概率（0～1）；每次真实出手独立抽取，环境/Boss 技能不抽取。</summary>
        public float CriticalChance;
        /// <summary>暴击伤害倍率（1～10）；先乘真实伤害再结算护盾、防御，仅实际扣血才给暴击积分。</summary>
        public float CriticalMultiplier;
        /// <summary>玩家普通攻击或友方支援击杀一颗敌棋的基础积分（整数 0～100000）；环境波动不归玩家击杀。</summary>
        public int ScoreKillPoints;
        /// <summary>一次造成真实扣血的玩家暴击基础积分（整数 0～100000）；致死暴击同时获得击杀分。</summary>
        public int ScoreCriticalPoints;
        /// <summary>倍率的连续回合增长系数（0～10）；进度=(章节-1)×每章回合数+回合-1。</summary>
        public float ScoreRoundGrowth;
        /// <summary>倍率的存活玩家棋数增长系数（0～10）；第一颗为基准，死亡后按当前数量重新计算。</summary>
        public float ScorePieceGrowth;
        /// <summary>积分倍率上限（1～1000）；倍率=min(上限,(1+进度×回合系数)×(1+额外存活棋数×棋数系数))。</summary>
        public float ScoreMultiplierCap;
        // ---- 战斗节奏
        public float BossCaptureHpRatio;
        /// <summary>战斗增益效果倍率；数量类支援也受此倍率影响。</summary>
        public float EventEffectMultiplier;
        /// <summary>驻眼加成比例，1表示增加100%；配置装配后只读。</summary>
        public float PlayerEyeAttackBonus;
        /// <summary>驻眼加成比例，1表示增加100%；配置装配后只读。</summary>
        public float PlayerEyeSpeedBonus;
        /// <summary>驻眼加成比例，1表示增加100%；配置装配后只读。</summary>
        public float PlayerEyeDefenseBonus;
        /// <summary>驻眼加成比例，1表示增加100%；配置装配后只读。</summary>
        public float EnemyEyeAttackBonus;
        /// <summary>守眼四邻防御加成，比例，多个眼不叠加。</summary>
        public float EyeGuardDefenseBonus;
        /// <summary>空眼远程支援间隔，秒。</summary>
        public float EyeSupportSeconds;
        /// <summary>驻眼原地复活生命比例，每颗棋一生一次。</summary>
        public float EyeReviveHpRatio;
        /// <summary>复活时四邻友军治疗比例，按各自最大生命计算。</summary>
        public float EyeReviveHealRatio;
        /// <summary>敌方驻眼攻速加成比例，0.5表示增加50%；不影响移动速度。</summary>
        public float EnemyEyeSpeedBonus;
        /// <summary>玩家战术移动独立冷却秒数，不随攻速加快。</summary>
        public float PlayerMoveSeconds;
        /// <summary>远程在距敌不大于此格数时寻找更安全位置。</summary>
        public int PlayerRetreatDistance;
        /// <summary>区域波动每 3 秒一次。</summary>
        public float RegionIntervalSeconds;
        /// <summary>区域高亮预警秒数。</summary>
        public float RegionWarningSeconds;
        /// <summary>方形区域边长，单位格。</summary>
        public int RegionSize;
        /// <summary>区域逐格波动间隔秒数（按行序号）。</summary>
        public float RegionCellDelaySeconds;
        /// <summary>仅扣区域内敌棋最大生命 15%；大棋每次仅受击一次。</summary>
        public float RegionDamageHpRatio;
        /// <summary>能量巨大的触发间隔（秒）。</summary>
        public float BombIntervalSeconds;
        /// <summary>炸弹落地蓄力秒数，到点统一命中。</summary>
        public float BombWarningSeconds;
        /// <summary>扣除敌棋最大生命的比例。</summary>
        public float BombDamageHpRatio;
        /// <summary>本轮额外攻击/攻速/生命加成上限；防御为等效耐久倍率加成。</summary>
        public float CombatBuffCap;
        // 失误支援只在辅助模式和仍有活棋时生效；数值来自Excel，不把GM无敌当正常平衡。
        public float EmergencyFirstSeconds, EmergencyIntervalSeconds, EmergencyHpRatio, EmergencyHealRatio;
        /// <summary>每回合最多三次应急治疗，仍允许全灭失败。</summary>
        public int EmergencyMaxCount;
        /// <summary>玩家存活远程上限，所有新增入口共用，不扣失败手牌。</summary>
        public int RangedLimit;
        /// <summary>进入Boss回合时超过此数量吞噬低星棋，先近战。</summary>
        public int BossPlayerPieceLimit;
        /// <summary>敌近战跳跃接敌冷却秒，保眼与占格预检不变。</summary>
        public float EnemyJumpSeconds;
        /// <summary>玩家普攻真实命中基础积分；主要能源来源。</summary>
        public int HelperPlayerHitScore;
        /// <summary>风暴触发上界：存活玩家棋数大于0且小于此数；由战斗服务消费，不能由视图改变。</summary>
        /// <summary>Boss风暴攻击/速度增量及治疗倍率，均由Excel读取；不在回合内累计修改。</summary>
        public float HelperBossStormAttackBonus, HelperBossStormSpeedBonus, HelperBossHealPerSecond;
        /// <summary>保存通关辅助角色首领治疗攻击加成，供配置装配读取；保存通关辅助角色首领治疗速度加成，供配置装配读取。</summary>
        public float HelperBossHealingAttackBonus, HelperBossHealingSpeedBonus;
        /// <summary>纯显示倍率，禁止参与伤害计算与积分；Excel参数使文案显示规则可调整。</summary>
        public int DamageDisplayMultiplier;
        /// <summary>风暴触发上界：存活玩家棋数大于 0 且小于此数。</summary>
        public int HelperStormThreshold;
        /// <summary>风暴导弹间隔，模拟秒；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormMissileSeconds;
        /// <summary>风暴导弹每次直接命中基础伤害；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormMissileDamage;
        /// <summary>导弹爆炸半径，棋盘格；溅射为直接伤害的一半；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormBlastRadius;
        /// <summary>风暴水母弹幕间隔，模拟秒；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormJellySeconds;
        /// <summary>每轮水母颗数，按敌棋稳定轮转；由战斗服务消费，不能由视图改变。</summary>
        public int HelperStormJellyCount;
        /// <summary>单颗水母基础伤害；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormJellyDamage;
        /// <summary>风暴激光持续模拟秒；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormBeamSeconds;
        /// <summary>风暴激光启动间隔，模拟秒；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormBeamCooldown;
        /// <summary>风暴激光每个命中敌人的每秒基础伤害；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormBeamDps;
        /// <summary>风暴激光完整宽度，棋盘格，几何检测与画面共用；由战斗服务消费，不能由视图改变。</summary>
        public float HelperStormBeamWidth;

        /// <summary>帮手单发命中返还积分；必须小于单发成本。</summary>
        public int HelperHitScore;
        /// <summary>每个普通攻击粒子消耗可用积分。</summary>
        public int HelperShotCost;
        /// <summary>帮手单发基础伤害，仍走统一扣血管线。</summary>
        public float HelperBaseDamage;
        /// <summary>每积累该章积分提升一档，最多配置档数。</summary>
        public int HelperScoreStep;
        /// <summary>攻击成长档数上限，防无限火力。</summary>
        public int HelperMaxTier;
        /// <summary>每档单发伤害增加比例。</summary>
        public float HelperDamageGrowth;
        /// <summary>普通攻击间隔秒。</summary>
        public float HelperBaseInterval;
        /// <summary>最快普通攻击间隔秒。</summary>
        public float HelperMinInterval;
        /// <summary>Boss回合帮手额外攻速比例与单发伤害倍率；独立配置，避免弹幕加密等于伤害翻倍。</summary>
        public float HelperBossSpeedBonus, HelperBossDamageScale;
        /// <summary>最后一颗棋子的每秒最大生命回复比例、攻击与攻速加成；服务逐步结算，不由动画回血。</summary>
        public float HelperProtectionHealPerSecond, HelperProtectionAttackBonus, HelperProtectionSpeedBonus;
        /// <summary>通用主动技能放几次后轮到本章专属；狂暴不消耗轮换名额。</summary>
        public int BossCommonSkillsPerExclusive;
        /// <summary>爬行或跳至外圈的决策间隔秒。</summary>
        public float HelperMoveSeconds;
        /// <summary>活棋达到此数量时转棋盘外攻击。</summary>
        public int HelperCrowdedCount;
        /// <summary>本章累计积分达到该值解锁激光。</summary>
        public int HelperBeamScore;
        /// <summary>开始激光所需可用积分储备。</summary>
        public int HelperBeamReserve;
        /// <summary>激光每次持续命中消耗积分，耗尽立即停止。</summary>
        public int HelperBeamTickCost;
        /// <summary>每个固定模拟步激光伤害，不返还积分。</summary>
        public float HelperBeamDamage;
        /// <summary>激光最长持续秒。</summary>
        public float HelperBeamSeconds;
        /// <summary>两次巨大能量束最短间隔秒。</summary>
        public float HelperBeamCooldown;
        /// <summary>帮手伤害/频率成长传给远程棋的比例，上限防高分跨章成长失控。</summary>
        public float HelperRangedAttackLink, HelperRangedSpeedLink, HelperRangedAttackCap, HelperRangedSpeedCap;

        /// <summary>远征同时存活的玩家棋超过此整数时，单位普攻火力开始递减。</summary>
        public int PlayerFirepowerSoftCount { get; private set; }
        /// <summary>火力递减公式的指数，来自本次配置装配。</summary>
        public float PlayerFirepowerExponent { get; private set; }
        /// <summary>单位普攻火力倍率的下限，无量纲。</summary>
        public float PlayerFirepowerMinScale { get; private set; }
        /// <summary>按活棋数保存旧公式的单精度结果，随整份数值配置一起发布。</summary>
        private float[] _playerFirepowerByCount;
        /// <summary>普通回合战斗限时（秒）；Boss 回合不限时。到点按双方剩余总血量判胜负。</summary>
        public float BattleDurationSeconds;
        /// <summary>标准行动周期（秒）：普通棋攒满一个周期出手一次；同时是模拟与敌人移动的时间基准。</summary>
        public float BattleTickSeconds;
        /// <summary>一个行动周期拆成几个固定模拟小步（整数 ≥1）。越大远程分次出手越细，计算量越大。</summary>
        public int BattleStepsPerTick;
        /// <summary>攻击提速倍率：只乘出手进度，不改变模拟时钟，因此不会加快敌人走位、增益或回合倒计时。</summary>
        public float AttackSpeedScale;
        /// <summary>敌军普通攻击的独立倍率；不影响移动、技能冷却或玩家攻速。</summary>
        public float EnemyAttackRate;
        /// <summary>普通敌方远程的独立普攻倍率；配置值1为原强度，不改变共享图鉴或Boss。</summary>
        public float EnemyRangedAttackMultiplier;
        /// <summary>普通敌方远程的攻击频率倍率；只乘攻击进度，不加速移动和技能。</summary>
        public float EnemyRangedSpeedMultiplier;
        /// <summary>无眼近战一次冲锋最多经过的空格数，路径上的每一格都必须放得下整个身体。</summary>
        public int EnemyChaseSteps;
        /// <summary>远程自动整队开关（0 关/1 开）；只在战斗中整理散阵，不拆眼、不搬动零气棋。</summary>
        public int RangedFormationEnabled;
        /// <summary>参与自动整队的远程棋最少数量（2～20）；已有相连阵型保持原位。</summary>
        public int RangedFormationMinCount;
        /// <summary>自动整队检查间隔（秒，1～60）；尊重手动移动冷却，失败也消耗间隔，避免反复搜索。</summary>
        public float RangedFormationSeconds;
        /// <summary>单发伤害基础系数。实际伤害系数 = 本值 ÷ 攻击提速倍率：提高出手频率时用它摊薄单发伤害，维持总火力。</summary>
        public float CombatBaseScale;
        /// <summary>敌人移动冷却为本值×标准行动周期（整数≥1）；当前 1 即 1.25 秒；不改变攻击频率。</summary>
        public int EnemyMoveEveryTicks;
        /// <summary>我方眼位四邻回血间隔，秒。</summary>
        public float EyeHealSeconds;
        /// <summary>我方眼位四邻每秒回复各自最大生命 3%；多个眼不叠加。</summary>
        public float EyeHealRatio;
        /// <summary>历史兼容字段；新规则按是否紧邻有效我方眼判定，不按整群眼数回血。</summary>
        public int EyeHealMinEyes;
        // ---- 伤害
        public float DamageBaseMultiplier;
        /// <summary>目标被锁死（气为 0）时受到的伤害倍率。</summary>
        public float LockedDamageMultiplier;
        /// <summary>目标孤立（只剩自己一格相连）时受到的伤害倍率。</summary>
        public float IsolatedDamageMultiplier;
        /// <summary>攻击方每多一格相连棋，攻击额外加成的比例。</summary>
        public float LinkAttackPerCell;
        /// <summary>相连加成的上限比例。</summary>
        public float MaxLinkAttackBonus;
        /// <summary>职业加成：同职业在场数量每达到一个门槛增加的攻击比例。</summary>
        public float ClassAttackBonus;
        /// <summary>职业加成第一档门槛：同职业在场棋数（整数）。</summary>
        public int ClassThresholdLow;
        /// <summary>职业加成第二档门槛：同职业在场棋数（整数）。</summary>
        public int ClassThresholdHigh;
        // ---- Boss
        /// <summary>Boss 回合“决死加速”：每满多少秒加一档（秒）。</summary>
        public float BossAccelerationSeconds;
        /// <summary>Boss 加速每档增加的伤害比例；高频小额伤害取整后至少再加 1 点，保证压力可见。</summary>
        public float BossAccelerationBonus;
        /// <summary>远征 Boss 开战后，玩家棋子攻击加成从 0 升至 100% 所需的战斗秒数。</summary>
        public float BossPlayerAttackRampSeconds;
        /// <summary>主将生命已随关卡基础成长；不再额外叠加章节倍率，避免后章厚血重复放大。</summary>
        public float BossHpGrowthPerChapter;
        /// <summary>仅主将的额外最大生命倍率；护卫沿用普通敌军成长，不通过增加Boss数量堆耐久。</summary>
        public float BossHpMultiplier;
        /// <summary>主将出生时独立乘入攻击倍率，普攻与技能共用；不降低普通敌棋和护卫的伤害。</summary>
        public float BossAttackMultiplier;
        /// <summary>主将承受最大生命比例伤害的系数，范围(0,1]；固定伤害与棋子普攻不受影响。</summary>
        public float BossPercentDamageScale;
        // ---- Boss 技能节奏（技能本身的参数在 BossSkillConfig 表里）
        public float BossFirstSkillSeconds;
        /// <summary>两次技能之间的公共间隔（秒）：防止不同技能首尾相接、毫无喘息。</summary>
        public float BossSkillGapSeconds;
        /// <summary>技能最后一段命中后的收招硬直（秒），之后才回到普通攻击。</summary>
        public float BossRecoverSeconds;
        /// <summary>Boss 生命比例低于该值时触发一次狂暴（仅限已解锁狂暴的章节）。</summary>
        public float BossEnrageHpRatio;
        /// <summary>狂暴后所有技能冷却乘以该系数（越小越频繁）。</summary>
        public float BossEnrageCooldownScale;
        /// <summary>每高一章，技能冷却缩短的比例：冷却 × (1 − (章节−1) × 该值)。</summary>
        public float BossCooldownPerChapter;
        /// <summary>每高一章，技能伤害提高的比例：倍率 × (1 + (章节−1) × 该值)。</summary>
        public float BossPowerPerChapter;
        // ---- 敌方成长
        public float EnemyHpBase;
        /// <summary>六章敌方生命在原有额外生命倍率 1.4 基础上提升 60%；Boss 仍叠加独立耐久。</summary>
        public float EnemyHpMultiplier;
        /// <summary>六章敌人承伤时的无量纲除数，1 为原伤害，Boss 与普通敌棋共用。</summary>
        public float EnemyDefenseMultiplier;
        /// <summary>敌方生命随连续回合进度递增：× (1 + 进度 × 本值)；进度跨章不归零。</summary>
        public float EnemyHpGrowthPerRound;
        /// <summary>敌方攻击随连续回合进度递增：× (1 + 进度 × 本值)。</summary>
        public float EnemyAttackGrowthPerRound;
        /// <summary>敌方 AI 档位每隔多少个连续回合提升一档（整数 ≥1）。</summary>
        public int EnemyAiRoundsPerLevel;
        /// <summary>敌方 AI 最高档位（整数，1~4）。</summary>
        public int EnemyAiMaxLevel;
        /// <summary>每章第 1 回合的敌方初始棋子数量，包含已安排的驻眼棋。</summary>
        public int EnemyCountBase;
        /// <summary>同一章每隔多少个回合多开局 1 颗敌棋；当前每回合+1。</summary>
        public int EnemyCountRoundsPerExtra;
        /// <summary>每回合初始敌方棋子数量上限，包含 Boss 与驻眼棋；战中增援另计。</summary>
        public int EnemyCountMax;
        /// <summary>继承阵容压力 = 存活我方棋星级总和 ÷ 本值（至少为 1）；用于按我方强度动态抬高敌方血攻。</summary>
        public float EnemyPressureStarDivisor;
        /// <summary>继承阵容压力对敌方生命倍率的上限（压力平方后的封顶值）。</summary>
        public float EnemyPressureHpMax;
        /// <summary>继承阵容压力对敌方攻击倍率的上限（压力开方后的封顶值）。</summary>
        public float EnemyPressureAttackMax;
        /// <summary>敌方弓箭手直线射程（格，整数）；保留阻挡判定，与重弩跨盘攻击不同。</summary>
        public int EnemyArcherRange;
        // ---- 战斗中敌方补兵
        public float DeployStartSeconds;
        /// <summary>到这个时刻起不再补兵（秒），避免与决胜支援形成无限拉锯。</summary>
        public float DeployStopSeconds;
        /// <summary>敌方在场棋数上限（整数）；死亡棋子不占额度。</summary>
        public int DeployLivingCap;
        /// <summary>本回合增援棋子预算=本值+AI 档位；按成功落地棋数计数，不按窗口计数。</summary>
        public int DeployBaseCount;
        /// <summary>补兵间隔的下限（秒）。</summary>
        public float DeployIntervalMinSeconds;
        /// <summary>补兵间隔 = max(下限, 本值 − AI 档位 × 每档缩短秒数)。</summary>
        public float DeployIntervalBaseSeconds;
        /// <summary>AI 档位每提升一档缩短的补兵间隔（秒）。</summary>
        public float DeployIntervalPerLevelSeconds;
        /// <summary>棋盘空格数不超过本值（整数）就不补兵，留给玩家调阵和援军。</summary>
        public int DeployMinEmptyCells;
        // ---- 战斗事件
        public float EventScheduleChance;
        /// <summary>关闭通关辅助时，抽到稀有事件组的概率（0~1）。</summary>
        public float EventRareChance;
        /// <summary>一回合里第一次事件最早的战斗时刻（秒）。</summary>
        public float EventDelaySeconds;
        /// <summary>相邻两次战斗事件之间的最短间隔（秒）。</summary>
        public float EventIntervalSeconds;
        /// <summary>每回合战斗事件次数上限（整数）。</summary>
        public int EventMaxPerRound;
        /// <summary>事件没有合法目标时，改为全队回复最大生命的比例。</summary>
        public float EventFallbackHealRatio;
        /// <summary>炮火支援的范围半径（格，整数）：以最密集的敌人为中心的 (2R+1)×(2R+1)。</summary>
        public int EventArtilleryRadius;
        /// <summary>进入僵持/决胜支援阶段后，普通战斗事件至少推迟多少秒，避免两条大标题争抢。</summary>
        public float EventStageDelaySeconds;
        // ---- 通关辅助
        public int AssistSupportDamage;
        // ---- 准备期
        public float PrepDelaySeconds;
        /// <summary>每轮抽取增益数量的下限（整数）。</summary>
        public int PrepBuffCountMin;
        /// <summary>每轮抽取增益数量的上限（整数，≤ 增益总数）。</summary>
        public int PrepBuffCountMax;
        /// <summary>生生不息、慧眼共鸣的周期回复间隔（秒）。</summary>
        public float PrepRegenIntervalSeconds;
        // ---- 成长与奖励
        public int RoundNormalPerChapter;
        /// <summary>跳过最后一个普通回合直接挑战 Boss 时，永久获得的攻击加成比例。</summary>
        public float RoundSkipAttackBonus;
        /// <summary>抽手牌时，已解锁棋种的基础权重（整数）。</summary>
        public int HandKindBaseWeight;
        /// <summary>场上已有同职业棋子时，该棋种额外增加的抽取权重（整数）。</summary>
        public int HandClassBonusWeight;
        /// <summary>成功打出多少张同类牌，场上已有同类棋升一星（整数 ≥1）。</summary>
        public int UpgradePairsPerStar;
        /// <summary>判定“人数落后”：我方棋数 × 本值 &lt; 敌方棋数时，奖励获得额外权重（整数 ≥1）。</summary>
        public int RewardOutnumberedFactor;

        /// <summary>装配表中常量及派生值，只有完整快照经配置验证后才供战斗使用。</summary>
        public static BalanceValues Read(BalanceRuleTable table, List<string> problems)
        {
            var r = new BalanceReader(table, problems);
            var v = new BalanceValues();
            v.DeployBatchCount = r.Int("Deploy.BatchCount", 1, 2);
            v.CriticalChance = r.Float("Damage.CriticalChance", 0f, 1f);
            v.CriticalMultiplier = r.Float("Damage.CriticalMultiplier", 1f, 10f);
            v.ScoreKillPoints = r.Int("Score.KillPoints", 0, 100000);
            v.ScoreCriticalPoints = r.Int("Score.CriticalPoints", 0, 100000);
            v.ScoreRoundGrowth = r.Float("Score.RoundGrowth", 0f, 10f);
            v.ScorePieceGrowth = r.Float("Score.PieceGrowth", 0f, 10f);
            v.ScoreMultiplierCap = r.Float("Score.MultiplierCap", 1f, 1000f);

            v.EnemyAttackRate = r.Float("EnemyAI.AttackRate", 0.1f, 5f);
            v.EnemyRangedAttackMultiplier = r.Float("Enemy.RangedAttackMultiplier", 0.1f, 10f);
            v.EnemyRangedSpeedMultiplier = r.Float("Enemy.RangedSpeedMultiplier", 0.1f, 10f);
            v.EnemyChaseSteps = r.Int("EnemyAI.ChaseSteps", 1, 4);
            v.RangedFormationEnabled = r.Int("PlayerAI.FormationEnabled", 0, 1);
            v.RangedFormationMinCount = r.Int("PlayerAI.FormationMinCount", 2, 20);
            v.RangedFormationSeconds = r.Float("PlayerAI.FormationSeconds", 1f, 60f);
            v.BattleDurationSeconds = r.Float("Battle.DurationSeconds", 1f, 3600f);
            v.BattleTickSeconds = r.Float("Battle.TickSeconds", 0.05f, 60f);
            v.BattleStepsPerTick = r.Int("Battle.StepsPerTick", 1, 60);
            v.AttackSpeedScale = r.Float("Battle.AttackSpeedScale", 0.1f, 20f);
            v.CombatBaseScale = r.Float("Battle.CombatBaseScale", 0.01f, 20f);
            v.EnemyMoveEveryTicks = r.Int("Battle.EnemyMoveEveryTicks", 1, 100);
            v.EyeHealSeconds = r.Float("Battle.EyeHealSeconds", 0.1f, 600f);
            v.EyeHealRatio = r.Float("Battle.EyeHealRatio", 0f, 1f);
            v.EyeHealMinEyes = r.Int("Battle.EyeHealMinEyes", 1, 8);

            v.DamageBaseMultiplier = r.Float("Damage.BaseMultiplier", 0.01f, 100f);
            v.LockedDamageMultiplier = r.Float("Damage.LockedMultiplier", 1f, 100f);
            v.IsolatedDamageMultiplier = r.Float("Damage.IsolatedMultiplier", 1f, 100f);
            v.LinkAttackPerCell = r.Float("Damage.LinkPerCell", 0f, 10f);
            v.MaxLinkAttackBonus = r.Float("Damage.LinkMax", 0f, 100f);
            v.ClassAttackBonus = r.Float("Damage.ClassBonus", 0f, 100f);
            v.ClassThresholdLow = r.Int("Damage.ClassThresholdLow", 1, 81);
            v.ClassThresholdHigh = r.Int("Damage.ClassThresholdHigh", 1, 81);

            v.BossAccelerationSeconds = r.Float("Boss.AccelerationSeconds", 1f, 3600f);
            v.BossAccelerationBonus = r.Float("Boss.AccelerationBonus", 0f, 100f);
            v.BossPlayerAttackRampSeconds = r.Float("Boss.PlayerAttackRampSeconds", 1f, 3600f);
            v.BossHpGrowthPerChapter = r.Float("Boss.HpGrowthPerChapter", 0f, 100f);
            // 用户要求从100提高到125；范围门禁允许后续调试，但仍拒绝非有限值与负生命倍率。
            v.BossHpMultiplier = r.Float("Boss.HpMultiplier", 1f, 200f);
            v.BossCommonSkillsPerExclusive = r.Int("Boss.CommonSkillsPerExclusive", 1, 10);
            // 主将倍率既可压低也可强化攻击，普通棋与百分比环境效果各走自己的计算。
            v.BossAttackMultiplier = r.Float("Boss.AttackMultiplier", 0.01f, 10f);
            v.BossPercentDamageScale = r.Float("Boss.PercentDamageScale", 0.01f, 1f);
            v.BossFirstSkillSeconds = r.Float("Boss.FirstSkillSeconds", 0f, 120f);
            v.BossSkillGapSeconds = r.Float("Boss.SkillGapSeconds", 0f, 60f);
            v.BossRecoverSeconds = r.Float("Boss.RecoverSeconds", 0f, 10f);
            v.BossEnrageHpRatio = r.Float("Boss.EnrageHpRatio", 0f, 1f);
            v.BossEnrageCooldownScale = r.Float("Boss.EnrageCooldownScale", 0.1f, 1f);
            // 上限 0.15：第六章冷却最多缩到 1-5×0.15=25%，不会出现 0 或负冷却。
            v.BossCooldownPerChapter = r.Float("Boss.CooldownPerChapter", 0f, 0.15f);
            v.BossPowerPerChapter = r.Float("Boss.PowerPerChapter", 0f, 2f);

            v.EnemyHpBase = r.Float("Enemy.HpBase", 0.01f, 1000f);
            v.EnemyHpMultiplier = r.Float("Enemy.HpMultiplier", 0.01f, 1000f);
            v.EnemyDefenseMultiplier = r.Float("Enemy.DefenseMultiplier", 1f, 1000f);
            v.EnemyHpGrowthPerRound = r.Float("Enemy.HpGrowthPerRound", 0f, 10f);
            v.EnemyAttackGrowthPerRound = r.Float("Enemy.AttackGrowthPerRound", 0f, 10f);
            v.EnemyAiRoundsPerLevel = r.Int("Enemy.AiRoundsPerLevel", 1, 1000);
            v.EnemyAiMaxLevel = r.Int("Enemy.AiMaxLevel", 1, 4);
            v.EnemyCountBase = r.Int("Enemy.CountBase", 1, 80);
            v.EnemyCountRoundsPerExtra = r.Int("Enemy.CountRoundsPerExtra", 1, 1000);
            v.EnemyCountMax = r.Int("Enemy.CountMax", 1, 80);
            v.EnemyPressureStarDivisor = r.Float("Enemy.PressureStarDivisor", 0.1f, 1000f);
            v.EnemyPressureHpMax = r.Float("Enemy.PressureHpMax", 1f, 1000f);
            v.EnemyPressureAttackMax = r.Float("Enemy.PressureAttackMax", 1f, 1000f);
            v.EnemyArcherRange = r.Int("Enemy.ArcherRange", 1, 20);

            v.DeployStartSeconds = r.Float("Deploy.StartSeconds", 0f, 3600f);
            v.DeployStopSeconds = r.Float("Deploy.StopSeconds", 0f, 3600f);
            v.DeployLivingCap = r.Int("Deploy.LivingCap", 1, 81);
            v.DeployBaseCount = r.Int("Deploy.BaseCount", 0, 100);
            v.DeployIntervalMinSeconds = r.Float("Deploy.IntervalMinSeconds", 0.1f, 3600f);
            v.DeployIntervalBaseSeconds = r.Float("Deploy.IntervalBaseSeconds", 0.1f, 3600f);
            v.DeployIntervalPerLevelSeconds = r.Float("Deploy.IntervalPerLevelSeconds", 0f, 3600f);
            v.DeployMinEmptyCells = r.Int("Deploy.MinEmptyCells", 0, 81);

            v.EventScheduleChance = r.Float("Event.ScheduleChance", 0f, 1f);
            v.EventRareChance = r.Float("Event.RareChance", 0f, 1f);
            v.EventDelaySeconds = r.Float("Event.DelaySeconds", 0f, 3600f);
            v.EventIntervalSeconds = r.Float("Event.IntervalSeconds", 0f, 3600f);
            v.EventMaxPerRound = r.Int("Event.MaxPerRound", 0, 1000);
            v.EventFallbackHealRatio = r.Float("Event.FallbackHealRatio", 0f, 1f);
            v.EventArtilleryRadius = r.Int("Event.ArtilleryRadius", 0, 10);
            v.EventStageDelaySeconds = r.Float("Event.StageDelaySeconds", 0f, 3600f);

            v.AssistSupportDamage = r.Int("Assist.SupportDamage", 1, 100000);

            v.PrepDelaySeconds = r.Float("Prep.DelaySeconds", 0f, 3600f);
            v.PrepBuffCountMin = r.Int("Prep.BuffCountMin", 0, 16);
            v.PrepBuffCountMax = r.Int("Prep.BuffCountMax", 0, 16);
            v.PrepRegenIntervalSeconds = r.Float("Prep.RegenIntervalSeconds", 0.1f, 3600f);

            v.RoundNormalPerChapter = r.Int("Round.NormalPerChapter", 1, 100);
            v.RoundSkipAttackBonus = r.Float("Round.SkipAttackBonus", 0f, 100f);
            v.HandKindBaseWeight = r.Int("Hand.KindBaseWeight", 1, 1000);
            v.HandClassBonusWeight = r.Int("Hand.ClassBonusWeight", 0, 1000);
            v.UpgradePairsPerStar = r.Int("Upgrade.PairsPerStar", 1, 100);
            v.RewardOutnumberedFactor = r.Int("Reward.OutnumberedFactor", 1, 100);
            v.BossCaptureHpRatio = r.Float("Boss.CaptureHpRatio", 0.01f, 1f);
            v.EventEffectMultiplier = r.Float("Event.EffectMultiplier", 1f, 10f);
            v.PlayerEyeAttackBonus = r.Float("Eye.PlayerAttackBonus", 0f, 10f);
            v.PlayerEyeSpeedBonus = r.Float("Eye.PlayerSpeedBonus", 0f, 10f);
            v.PlayerEyeDefenseBonus = r.Float("Eye.PlayerDefenseBonus", 0f, 10f);
            v.EnemyEyeAttackBonus = r.Float("Eye.EnemyAttackBonus", 0f, 10f);
            v.EyeGuardDefenseBonus = r.Float("Eye.GuardDefenseBonus", 0f, 10f);
            v.EyeSupportSeconds = r.Float("Eye.SupportSeconds", 0.1f, 600f);
            v.EyeReviveHpRatio = r.Float("Eye.ReviveHpRatio", 0.01f, 1f);
            v.EyeReviveHealRatio = r.Float("Eye.ReviveHealRatio", 0f, 1f);
            v.EnemyEyeSpeedBonus = r.Float("Eye.EnemySpeedBonus", 0f, 10f);
            v.PlayerMoveSeconds = r.Float("PlayerAI.MoveSeconds", 0.5f, 60f);
            v.PlayerRetreatDistance = r.Int("PlayerAI.RetreatDistance", 1, 8);
            v.RegionIntervalSeconds = r.Float("Region.IntervalSeconds", 3f, 600f);
            v.RegionWarningSeconds = r.Float("Region.WarningSeconds", 0.5f, 5f);
            v.RegionSize = r.Int("Region.Size", 1, 9);
            v.RegionCellDelaySeconds = r.Float("Region.CellDelaySeconds", 0.02f, 0.2f);
            v.RegionDamageHpRatio = r.Float("Region.DamageHpRatio", 0.001f, 0.2f);
            v.BombIntervalSeconds = r.Float("Bomb.IntervalSeconds", 5f, 600f);
            v.BombWarningSeconds = r.Float("Bomb.WarningSeconds", 0.5f, 5f);
            v.BombDamageHpRatio = r.Float("Bomb.DamageHpRatio", 0.001f, 1f);
            v.CombatBuffCap = r.Float("Combat.BuffCap", 0.1f, 10f);
            v.EmergencyFirstSeconds = r.Float("Assist.EmergencyFirstSeconds", 0f, 120f);
            v.EmergencyIntervalSeconds = r.Float("Assist.EmergencyIntervalSeconds", 1f, 120f);
            v.EmergencyHpRatio = r.Float("Assist.EmergencyHpRatio", .05f, 1f);
            v.EmergencyHealRatio = r.Float("Assist.EmergencyHealRatio", .01f, .8f);
            v.RangedLimit = r.Int("Player.RangedLimit", 1, 81);
            v.BossPlayerPieceLimit = r.Int("Boss.PlayerPieceLimit", 1, 70);
            v.EnemyJumpSeconds = r.Float("Enemy.JumpSeconds", 0.3f, 20f);
            v.DamageDisplayMultiplier = r.Int("Presentation.DamageMultiplier", 1, 100);
            v.HelperStormThreshold = r.Int("Helper.StormThreshold", 1, 10);
            v.HelperStormMissileSeconds = r.Float("Helper.StormMissileSeconds", 0.2f, 30f);
            v.HelperStormMissileDamage = r.Float("Helper.StormMissileDamage", 1f, 1000f);
            v.HelperStormBlastRadius = r.Float("Helper.StormBlastRadius", 0.1f, 5f);
            v.HelperStormJellySeconds = r.Float("Helper.StormJellySeconds", 0.2f, 30f);
            v.HelperStormJellyCount = r.Int("Helper.StormJellyCount", 1, 32);
            v.HelperStormJellyDamage = r.Float("Helper.StormJellyDamage", 1f, 100f);
            v.HelperStormBeamSeconds = r.Float("Helper.StormBeamSeconds", 0.2f, 10f);
            v.HelperStormBeamCooldown = r.Float("Helper.StormBeamCooldown", 1f, 60f);
            v.HelperStormBeamDps = r.Float("Helper.StormBeamDps", 1f, 1000f);
            v.HelperStormBeamWidth = r.Float("Helper.StormBeamWidth", 0.2f, 5f);
            v.HelperPlayerHitScore = r.Int("Helper.PlayerHitScore", 1, 100);
            v.HelperHitScore = r.Int("Helper.HitScore", 0, 10);
            v.HelperShotCost = r.Int("Helper.ShotCost", 1, 100);
            v.HelperBaseDamage = r.Float("Helper.BaseDamage", 1f, 100f);
            v.HelperScoreStep = r.Int("Helper.ScoreStep", 10, 10000);
            v.HelperMaxTier = r.Int("Helper.MaxTier", 1, 10);
            v.HelperDamageGrowth = r.Float("Helper.DamageGrowth", 0f, 1f);
            v.HelperBaseInterval = r.Float("Helper.BaseInterval", 0.2f, 10f);
            v.HelperMinInterval = r.Float("Helper.MinInterval", 0.2f, 10f);
            v.HelperBossSpeedBonus = r.Float("Helper.BossSpeedBonus", 0f, 3f);
            v.HelperBossStormAttackBonus = r.Float("Helper.BossStormAttackBonus", 0f, 4f);
            v.HelperBossStormSpeedBonus = r.Float("Helper.BossStormSpeedBonus", 0f, 4f);
            v.HelperBossHealPerSecond = r.Float("Helper.BossHealPerSecond", 0f, 1f);
            v.HelperBossHealingAttackBonus = r.Float("Helper.BossHealingAttackBonus", 0f, 4f);
            v.HelperBossHealingSpeedBonus = r.Float("Helper.BossHealingSpeedBonus", 0f, 4f);
            v.HelperProtectionHealPerSecond = r.Float("Helper.ProtectionHealPerSecond", 0f, 1f);
            v.HelperProtectionAttackBonus = r.Float("Helper.ProtectionAttackBonus", 0f, 2f);
            v.HelperProtectionSpeedBonus = r.Float("Helper.ProtectionSpeedBonus", 0f, 2f);
            v.HelperBossDamageScale = r.Float("Helper.BossDamageScale", 0.1f, 1f);
            v.HelperMoveSeconds = r.Float("Helper.MoveSeconds", 0.3f, 10f);
            v.HelperCrowdedCount = r.Int("Helper.CrowdedCount", 1, 81);
            v.HelperBeamScore = r.Int("Helper.BeamScore", 10, 100000);
            v.HelperBeamReserve = r.Int("Helper.BeamReserve", 10, 10000);
            v.HelperBeamTickCost = r.Int("Helper.BeamTickCost", 1, 100);
            v.HelperBeamDamage = r.Float("Helper.BeamDamage", 1f, 200f);
            v.HelperBeamSeconds = r.Float("Helper.BeamSeconds", 0.3f, 10f);
            v.HelperBeamCooldown = r.Float("Helper.BeamCooldown", 3f, 120f);
            v.HelperRangedAttackLink = r.Float("Helper.RangedAttackLink", 0f, 2f);
            v.HelperRangedSpeedLink = r.Float("Helper.RangedSpeedLink", 0f, 2f);
            v.HelperRangedAttackCap = r.Float("Helper.RangedAttackCap", 0f, 2f);
            v.HelperRangedSpeedCap = r.Float("Helper.RangedSpeedCap", 0f, 2f);
            v.EmergencyMaxCount = r.Int("Assist.EmergencyMaxCount", 0, 10);
            v.PlayerFirepowerSoftCount = r.Int("Player.FirepowerSoftCount", 1, 81);
            v.PlayerFirepowerExponent = r.Float("Player.FirepowerExponent", 0f, 3f);
            v.PlayerFirepowerMinScale = r.Float("Player.FirepowerMinScale", .01f, 1f);
            v.BuildPlayerFirepowerTable();
            v.PieceAttacks = PieceAttackProfile.Read(r);
            r.ReportUnused();

            // ---- 跨参数的逻辑约束：单个值合法，组合起来不合法也会出事
            if (v.HelperHitScore >= v.HelperShotCost)
            {
                problems.Add("帮手命中返分必须小于单发消耗，避免自给自足无限开火");
            }
            if (v.HelperMinInterval > v.HelperBaseInterval)
            {
                problems.Add("帮手最快间隔不能超过基础间隔");
            }
            // 执行规则，处理本次配置装配操作。
            void Rule(bool ok, string message)
            {
                if (!ok)
                {
                    problems.Add("BalanceRule 参数组合不合法：" + message);
                }
            }
            Rule(v.PrepBuffCountMin <= v.PrepBuffCountMax, "Prep.BuffCountMin 不能大于 Prep.BuffCountMax");
            Rule(v.ClassThresholdLow <= v.ClassThresholdHigh, "Damage.ClassThresholdLow 不能大于 Damage.ClassThresholdHigh");
            Rule(v.EnemyCountBase <= v.EnemyCountMax, "Enemy.CountBase 不能大于 Enemy.CountMax");
            Rule(v.DeployStartSeconds <= v.DeployStopSeconds, "Deploy.StartSeconds 不能大于 Deploy.StopSeconds");
            Rule(v.EyeHealMinEyes >= 1, "Battle.EyeHealMinEyes 至少为 1");
            Rule(v.RegionWarningSeconds + (v.RegionSize * v.RegionSize - 1) * v.RegionCellDelaySeconds < v.RegionIntervalSeconds, "区域预警与逐格命中总时长必须小于波动间隔");
            Rule(v.BombWarningSeconds < v.BombIntervalSeconds, "炸弹蓄力必须小于施放间隔");
            return v;
        }

        /// <summary>装配时穷举从空盘到满盘的活棋数。调用原精度和取整顺序，运行中只需读出对应下标。</summary>
        private void BuildPlayerFirepowerTable()
        {
            _playerFirepowerByCount = new float[Consts.BoardSize * Consts.BoardSize + 1];
            for (int alive = 0; alive < _playerFirepowerByCount.Length; alive++)
            {
                _playerFirepowerByCount[alive] = EvaluatePlayerFirepower(alive);
            }
        }

        /// <summary>按真实活棋数取普攻倍率。超出棋盘表范围时也沿用原公式，避免默默夹成人数上限。</summary>
        internal float PlayerFirepowerAt(int alive)
        {
            return (uint)alive < (uint)_playerFirepowerByCount.Length
                ? _playerFirepowerByCount[alive] : EvaluatePlayerFirepower(alive);
        }

        /// <summary>人数超过软上限后执行原幂次递减，再取最低值。先用双精度计算，最后只转换成一次浮点数。</summary>
        private float EvaluatePlayerFirepower(int alive)
        {
            if (alive <= PlayerFirepowerSoftCount)
            {
                return 1f;
            }
            double ratio = PlayerFirepowerSoftCount / (double)alive;
            return (float)Math.Max(PlayerFirepowerMinScale, Math.Pow(ratio, PlayerFirepowerExponent));
        }
    }
    /// <summary>
    /// 战斗数值参数的强类型只读入口（业务一律读这里，不要在代码里再写一份数值）。
    /// 未装配配置就读取会立刻抛异常。
    /// </summary>
    public static class Balance
    {
        /// <summary>沿用数值配置作为当前 V，从同一处读取该值。</summary>
        private static BalanceValues V => GameConfig.Current.Balance;
        /// <summary>按棋种读取已校验的攻击配方；配置尚未完成时沿用统一失败出口，不返回静默默认值。</summary>
        public static PieceAttackProfile AttackProfile(RevGame.Core.PieceKind kind)
        {
            return V.PieceAttacks[kind];
        }
        /// <summary>每个增援窗口最多落子数量（1～2）；每颗落地后重新检查人数、空格和气眼，不能穿透总预算。</summary>
        public static int DeployBatchCount => V.DeployBatchCount;
        /// <summary>玩家普通攻击暴击概率（0～1）；每次真实出手独立抽取，环境/Boss 技能不抽取。</summary>
        public static float CriticalChance => V.CriticalChance;
        /// <summary>暴击伤害倍率（1～10）；先乘真实伤害再结算护盾、防御，仅实际扣血才给暴击积分。</summary>
        public static float CriticalMultiplier => V.CriticalMultiplier;
        /// <summary>玩家普通攻击或友方支援击杀一颗敌棋的基础积分（整数 0～100000）；环境波动不归玩家击杀。</summary>
        public static int ScoreKillPoints => V.ScoreKillPoints;
        /// <summary>一次造成真实扣血的玩家暴击基础积分（整数 0～100000）；致死暴击同时获得击杀分。</summary>
        public static int ScoreCriticalPoints => V.ScoreCriticalPoints;
        /// <summary>倍率的连续回合增长系数（0～10）；进度=(章节-1)×每章回合数+回合-1。</summary>
        public static float ScoreRoundGrowth => V.ScoreRoundGrowth;
        /// <summary>倍率的存活玩家棋数增长系数（0～10）；第一颗为基准，死亡后按当前数量重新计算。</summary>
        public static float ScorePieceGrowth => V.ScorePieceGrowth;
        /// <summary>积分倍率上限（1～1000）；倍率=min(上限,(1+进度×回合系数)×(1+额外存活棋数×棋数系数))。</summary>
        public static float ScoreMultiplierCap => V.ScoreMultiplierCap;

        // ---- 战斗节奏
        public static float BattleDurationSeconds => V.BattleDurationSeconds;
        /// <summary>标准行动周期（秒）：普通棋攒满一个周期出手一次；同时是模拟与敌人移动的时间基准。</summary>
        public static float BattleTickSeconds => V.BattleTickSeconds;
        /// <summary>固定模拟小步：一个行动周期拆成 StepsPerTick 份。</summary>
        public static float BattleSimulationStepSeconds => V.BattleTickSeconds / V.BattleStepsPerTick;
        /// <summary>攻击提速倍率：只乘出手进度，不改变模拟时钟，因此不会加快敌人走位、增益或回合倒计时。</summary>
        public static float AttackSpeedScale => V.AttackSpeedScale;
        /// <summary>敌人普攻倍率，包含主将普攻；不缩短主将技能预警。</summary>
        public static float EnemyAttackRate => V.EnemyAttackRate;
        /// <summary>普通敌方远程普攻攻击倍率，来自战斗数值参数Excel。</summary>
        public static float EnemyRangedAttackMultiplier => V.EnemyRangedAttackMultiplier;
        /// <summary>普通敌方远程攻击频率倍率，来自战斗数值参数Excel。</summary>
        public static float EnemyRangedSpeedMultiplier => V.EnemyRangedSpeedMultiplier;
        /// <summary>无眼近战每次冲锋最多经过的空格数（1～4）；不穿棋、不占敌眼，马步保留原走法。</summary>
        public static int EnemyChaseSteps => V.EnemyChaseSteps;
        /// <summary>远程自动整队开关（0 关/1 开）；只在战斗中整理散阵，不拆眼、不搬动零气棋。</summary>
        public static bool RangedFormationEnabled => V.RangedFormationEnabled == 1;
        /// <summary>参与自动整队的远程棋最少数量（2～20）；已有相连阵型保持原位。</summary>
        public static int RangedFormationMinCount => V.RangedFormationMinCount;
        /// <summary>自动整队检查间隔（秒，1～60）；尊重手动移动冷却，失败也消耗间隔，避免反复搜索。</summary>
        public static float RangedFormationSeconds => V.RangedFormationSeconds;
        /// <summary>单发伤害系数 = 基础系数 ÷ 攻击提速：提高出手频率时摊薄单发伤害，维持总火力。</summary>
        public static float CombatDamageScale => V.CombatBaseScale / V.AttackSpeedScale;
        /// <summary>敌人移动冷却为本值×标准行动周期（整数≥1）；当前 1 即 1.25 秒；不改变攻击频率。</summary>
        public static int EnemyMoveEveryTicks => V.EnemyMoveEveryTicks;
        /// <summary>我方眼位四邻回血间隔，秒。</summary>
        public static float EyeHealSeconds => V.EyeHealSeconds;
        /// <summary>我方眼位四邻每秒回复各自最大生命 3%；多个眼不叠加。</summary>
        public static float EyeHealRatio => V.EyeHealRatio;
        /// <summary>历史兼容字段；新规则按是否紧邻有效我方眼判定，不按整群眼数回血。</summary>
        public static int EyeHealMinEyes => V.EyeHealMinEyes;
        // ---- 伤害
        public static float BaseDamageMultiplier => V.DamageBaseMultiplier;
        /// <summary>目标被锁死（气为 0）时受到的伤害倍率。</summary>
        public static float LockedDamageMultiplier => V.LockedDamageMultiplier;
        /// <summary>目标孤立（只剩自己一格相连）时受到的伤害倍率。</summary>
        public static float IsolatedDamageMultiplier => V.IsolatedDamageMultiplier;
        /// <summary>攻击方每多一格相连棋，攻击额外加成的比例。</summary>
        public static float LinkAttackPerCell => V.LinkAttackPerCell;
        /// <summary>相连加成的上限比例。</summary>
        public static float MaxLinkAttackBonus => V.MaxLinkAttackBonus;
        /// <summary>职业加成：同职业在场数量每达到一个门槛增加的攻击比例。</summary>
        public static float ClassAttackBonus => V.ClassAttackBonus;
        /// <summary>职业加成第一档门槛：同职业在场棋数（整数）。</summary>
        public static int ClassThresholdLow => V.ClassThresholdLow;
        /// <summary>职业加成第二档门槛：同职业在场棋数（整数）。</summary>
        public static int ClassThresholdHigh => V.ClassThresholdHigh;
        // ---- Boss
        /// <summary>Boss 回合“决死加速”：每满多少秒加一档（秒）。</summary>
        public static float BossAccelerationSeconds => V.BossAccelerationSeconds;
        /// <summary>Boss 加速每档增加的伤害比例；高频小额伤害取整后至少再加 1 点，保证压力可见。</summary>
        public static float BossAccelerationBonus => V.BossAccelerationBonus;
        /// <summary>读取本次装配的 Boss 战玩家攻击成长时长，单位为秒。</summary>
        public static float BossPlayerAttackRampSeconds => V.BossPlayerAttackRampSeconds;
        /// <summary>主将生命已随关卡基础成长；不再额外叠加章节倍率，避免后章厚血重复放大。</summary>
        public static float BossHpGrowthPerChapter => V.BossHpGrowthPerChapter;
        /// <summary>2026-11-14：远征 Boss 出生生命倍率由 125 减少 50%至 62.5。</summary>
        public static float BossHpMultiplier => V.BossHpMultiplier;
        /// <summary>每 3 次通用主动技能穿插 1 次本章专属，组内轮换且仍检查冷却与合法目标。</summary>
        public static int BossCommonSkillsPerExclusive => V.BossCommonSkillsPerExclusive;
        /// <summary>远征主将实际普攻与技能攻击倍率，显示乘十独立。</summary>
        public static float BossAttackMultiplier => V.BossAttackMultiplier;
        /// <summary>主将承受最大生命比例伤害系数；炸弹、区域、炮火共用，保留固定伤害下限。</summary>
        public static float BossPercentDamageScale => V.BossPercentDamageScale;
        /// <summary>开战后 Boss 第一次放技能前的等待秒数。</summary>
        public static float BossFirstSkillSeconds => V.BossFirstSkillSeconds;
        /// <summary>任意两次技能之间的公共间隔秒数，防止技能首尾相接。</summary>
        public static float BossSkillGapSeconds => V.BossSkillGapSeconds;
        /// <summary>技能最后一段命中后的收招硬直秒数。</summary>
        public static float BossRecoverSeconds => V.BossRecoverSeconds;
        /// <summary>生命比例低于它时触发一次狂暴。</summary>
        public static float BossEnrageHpRatio => V.BossEnrageHpRatio;
        /// <summary>狂暴后技能冷却乘以的系数。</summary>
        public static float BossEnrageCooldownScale => V.BossEnrageCooldownScale;
        /// <summary>每高一章冷却缩短的比例。</summary>
        public static float BossCooldownPerChapter => V.BossCooldownPerChapter;
        /// <summary>每高一章技能伤害提高的比例。</summary>
        public static float BossPowerPerChapter => V.BossPowerPerChapter;
        // ---- 敌方成长
        /// <summary>敌方生命基础系数（旧名 EnemyHpScale）。</summary>
        public static float EnemyHpScale => V.EnemyHpBase;
        /// <summary>六章敌方生命在原有额外生命倍率 1.4 基础上提升 60%；Boss 仍叠加独立耐久。</summary>
        public static float EnemyHpMultiplier => V.EnemyHpMultiplier;
        /// <summary>六章敌人防御除数，由战斗统一伤害管线读取。</summary>
        public static float EnemyDefenseMultiplier => V.EnemyDefenseMultiplier;
        /// <summary>敌方生命随连续回合进度递增：× (1 + 进度 × 本值)；进度跨章不归零。</summary>
        public static float EnemyHpGrowthPerRound => V.EnemyHpGrowthPerRound;
        /// <summary>敌方攻击随连续回合进度递增：× (1 + 进度 × 本值)。</summary>
        public static float EnemyAttackGrowthPerRound => V.EnemyAttackGrowthPerRound;
        /// <summary>敌方 AI 档位每隔多少个连续回合提升一档（整数 ≥1）。</summary>
        public static int EnemyAiRoundsPerLevel => V.EnemyAiRoundsPerLevel;
        /// <summary>敌方 AI 最高档位（整数，1~4）。</summary>
        public static int EnemyAiMaxLevel => V.EnemyAiMaxLevel;
        /// <summary>每章第 1 回合的敌方初始棋子数量，包含已安排的驻眼棋。</summary>
        public static int EnemyCountBase => V.EnemyCountBase;
        /// <summary>同一章每隔多少个回合多开局 1 颗敌棋；当前每回合+1。</summary>
        public static int EnemyCountRoundsPerExtra => V.EnemyCountRoundsPerExtra;
        /// <summary>每回合初始敌方棋子数量上限，包含 Boss 与驻眼棋；战中增援另计。</summary>
        public static int EnemyCountMax => V.EnemyCountMax;
        /// <summary>继承阵容压力 = 存活我方棋星级总和 ÷ 本值（至少为 1）；用于按我方强度动态抬高敌方血攻。</summary>
        public static float EnemyPressureStarDivisor => V.EnemyPressureStarDivisor;
        /// <summary>继承阵容压力对敌方生命倍率的上限（压力平方后的封顶值）。</summary>
        public static float EnemyPressureHpMax => V.EnemyPressureHpMax;
        /// <summary>继承阵容压力对敌方攻击倍率的上限（压力开方后的封顶值）。</summary>
        public static float EnemyPressureAttackMax => V.EnemyPressureAttackMax;
        /// <summary>敌方弓箭手直线射程（格，整数）；保留阻挡判定，与重弩跨盘攻击不同。</summary>
        public static int EnemyArcherRange => V.EnemyArcherRange;
        // ---- 战斗中敌方补兵
        public static float DeployStartSeconds => V.DeployStartSeconds;
        /// <summary>到这个时刻起不再补兵（秒），避免与决胜支援形成无限拉锯。</summary>
        public static float DeployStopSeconds => V.DeployStopSeconds;
        /// <summary>敌方在场棋数上限（整数）；死亡棋子不占额度。</summary>
        public static int DeployLivingCap => V.DeployLivingCap;
        /// <summary>本回合增援棋子预算=本值+AI 档位；按成功落地棋数计数，不按窗口计数。</summary>
        public static int DeployBaseCount => V.DeployBaseCount;
        /// <summary>补兵间隔的下限（秒）。</summary>
        public static float DeployIntervalMinSeconds => V.DeployIntervalMinSeconds;
        /// <summary>补兵间隔 = max(下限, 本值 − AI 档位 × 每档缩短秒数)。</summary>
        public static float DeployIntervalBaseSeconds => V.DeployIntervalBaseSeconds;
        /// <summary>AI 档位每提升一档缩短的补兵间隔（秒）。</summary>
        public static float DeployIntervalPerLevelSeconds => V.DeployIntervalPerLevelSeconds;
        /// <summary>棋盘空格数不超过本值（整数）就不补兵，留给玩家调阵和援军。</summary>
        public static int DeployMinEmptyCells => V.DeployMinEmptyCells;
        // ---- 战斗事件
        /// <summary>来自 BalanceRule[Boss.CaptureHpRatio]，单位与取值说明见原始 Excel。</summary>
        public static float BossCaptureHpRatio => V.BossCaptureHpRatio;
        /// <summary>来自 BalanceRule[Event.EffectMultiplier]，单位与取值说明见原始 Excel。</summary>
        public static float EventEffectMultiplier => V.EventEffectMultiplier;
        /// <summary>来自 BalanceRule[PlayerAI.MoveSeconds]，单位与取值说明见原始 Excel。</summary>
        /// <summary>来自驻眼配置Eye.PlayerAttackBonus，离眼立即还原，不累乘基础属性。</summary>
        public static float PlayerEyeAttackBonus => V.PlayerEyeAttackBonus;
        /// <summary>来自驻眼配置Eye.PlayerSpeedBonus，离眼立即还原，不累乘基础属性。</summary>
        public static float PlayerEyeSpeedBonus => V.PlayerEyeSpeedBonus;
        /// <summary>来自驻眼配置Eye.PlayerDefenseBonus，离眼立即还原，不累乘基础属性。</summary>
        public static float PlayerEyeDefenseBonus => V.PlayerEyeDefenseBonus;
        /// <summary>来自驻眼配置Eye.EnemyAttackBonus，离眼立即还原，不累乘基础属性。</summary>
        public static float EnemyEyeAttackBonus => V.EnemyEyeAttackBonus;
        /// <summary>守眼四邻防御加成，比例，多个眼不叠加；来自Excel的Eye.GuardDefenseBonus。</summary>
        public static float EyeGuardDefenseBonus => V.EyeGuardDefenseBonus;
        /// <summary>空眼远程支援间隔，秒；来自Excel的Eye.SupportSeconds。</summary>
        public static float EyeSupportSeconds => V.EyeSupportSeconds;
        /// <summary>驻眼原地复活生命比例，每颗棋一生一次；来自Excel的Eye.ReviveHpRatio。</summary>
        public static float EyeReviveHpRatio => V.EyeReviveHpRatio;
        /// <summary>复活时四邻友军治疗比例，按各自最大生命计算；来自Excel的Eye.ReviveHealRatio。</summary>
        public static float EyeReviveHealRatio => V.EyeReviveHealRatio;
        /// <summary>来自驻眼配置Eye.EnemySpeedBonus，离眼立即还原，不累乘基础属性。</summary>
        public static float EnemyEyeSpeedBonus => V.EnemyEyeSpeedBonus;
        /// <summary>玩家战术移动独立冷却秒数，不随攻速加快。</summary>
        public static float PlayerMoveSeconds => V.PlayerMoveSeconds;
        /// <summary>来自 BalanceRule[PlayerAI.RetreatDistance]，单位与取值说明见原始 Excel。</summary>
        public static int PlayerRetreatDistance => V.PlayerRetreatDistance;
        /// <summary>来自 BalanceRule[Region.IntervalSeconds]，单位与取值说明见原始 Excel。</summary>
        public static float RegionIntervalSeconds => V.RegionIntervalSeconds;
        /// <summary>来自 BalanceRule[Region.WarningSeconds]，单位与取值说明见原始 Excel。</summary>
        public static float RegionWarningSeconds => V.RegionWarningSeconds;
        /// <summary>来自 BalanceRule[Region.Size]，单位与取值说明见原始 Excel。</summary>
        public static int RegionSize => V.RegionSize;
        /// <summary>来自 BalanceRule[Region.CellDelaySeconds]，单位与取值说明见原始 Excel。</summary>
        public static float RegionCellDelaySeconds => V.RegionCellDelaySeconds;
        /// <summary>来自 BalanceRule[Region.DamageHpRatio]，单位与取值说明见原始 Excel。</summary>
        public static float RegionDamageHpRatio => V.RegionDamageHpRatio;
        /// <summary>来自 BalanceRule[Bomb.IntervalSeconds]，单位与取值说明见原始 Excel。</summary>
        public static float BombIntervalSeconds => V.BombIntervalSeconds;
        /// <summary>来自 BalanceRule[Bomb.WarningSeconds]，单位与取值说明见原始 Excel。</summary>
        public static float BombWarningSeconds => V.BombWarningSeconds;
        /// <summary>来自 BalanceRule[Bomb.DamageHpRatio]，单位与取值说明见原始 Excel。</summary>
        public static float BombDamageHpRatio => V.BombDamageHpRatio;
        /// <summary>来自 BalanceRule[Combat.BuffCap]，单位与取值说明见原始 Excel。</summary>
        public static float CombatBuffCap => V.CombatBuffCap;
        /// <summary>失误支援最早 5 秒；只帮助仍有存活棋子的低血队伍。</summary>
        public static float EmergencyFirstSeconds => V.EmergencyFirstSeconds;
        /// <summary>两次应急治疗的最短间隔，秒。</summary>
        public static float EmergencyIntervalSeconds => V.EmergencyIntervalSeconds;
        /// <summary>存活队伍当前/最大生命比例低于该值才治疗。</summary>
        public static float EmergencyHpRatio => V.EmergencyHpRatio;
        /// <summary>每次治疗存活队伍最大生命 32%，不复活。</summary>
        public static float EmergencyHealRatio => V.EmergencyHealRatio;
        /// <summary>每回合最多三次应急治疗，仍允许全灭失败。</summary>
        public static int EmergencyMaxCount => V.EmergencyMaxCount;
        /// <summary>玩家存活远程上限，所有新增入口共用，不扣失败手牌。</summary>
        public static int RangedLimit => V.RangedLimit;
        /// <summary>进入 Boss 回合时超过此数量吞噬低星棋，先近战。</summary>
        public static int BossPlayerPieceLimit => V.BossPlayerPieceLimit;
        /// <summary>敌近战跳跃接敌冷却秒，保眼与占格预检不变。</summary>
        public static float EnemyJumpSeconds => V.EnemyJumpSeconds;
        /// <summary>所有伤害飘字乘十，真实扣血、伤害事件、积分和伤害合并仍保留原数值。</summary>
        public static int DamageDisplayMultiplier => V.DamageDisplayMultiplier;
        /// <summary>风暴触发上界：存活玩家棋数大于 0 且小于此数。</summary>
        public static int HelperStormThreshold => V.HelperStormThreshold;
        /// <summary>风暴导弹间隔，模拟秒。</summary>
        public static float HelperStormMissileSeconds => V.HelperStormMissileSeconds;
        /// <summary>风暴导弹每次直接命中基础伤害。</summary>
        public static float HelperStormMissileDamage => V.HelperStormMissileDamage;
        /// <summary>导弹爆炸半径，棋盘格；溅射为直接伤害的一半。</summary>
        public static float HelperStormBlastRadius => V.HelperStormBlastRadius;
        /// <summary>风暴水母弹幕间隔，模拟秒。</summary>
        public static float HelperStormJellySeconds => V.HelperStormJellySeconds;
        /// <summary>每轮水母颗数，按敌棋稳定轮转。</summary>
        public static int HelperStormJellyCount => V.HelperStormJellyCount;
        /// <summary>单颗水母基础伤害。</summary>
        public static float HelperStormJellyDamage => V.HelperStormJellyDamage;
        /// <summary>风暴激光持续模拟秒。</summary>
        public static float HelperStormBeamSeconds => V.HelperStormBeamSeconds;
        /// <summary>风暴激光启动间隔，模拟秒。</summary>
        public static float HelperStormBeamCooldown => V.HelperStormBeamCooldown;
        /// <summary>风暴激光每个命中敌人的每秒基础伤害。</summary>
        public static float HelperStormBeamDps => V.HelperStormBeamDps;
        /// <summary>风暴激光完整宽度，棋盘格，几何检测与画面共用。</summary>
        public static float HelperStormBeamWidth => V.HelperStormBeamWidth;
        /// <summary>玩家普攻真实命中基础积分；主要能源来源。</summary>
        public static int HelperPlayerHitScore => V.HelperPlayerHitScore;
        /// <summary>帮手单发命中返还积分；必须小于单发成本。</summary>
        public static int HelperHitScore => V.HelperHitScore;
        /// <summary>每个普通攻击粒子消耗可用积分。</summary>
        public static int HelperShotCost => V.HelperShotCost;
        /// <summary>帮手普通弹幕单发基础伤害；加密弹幕以小伤害多命中呈现。</summary>
        public static float HelperBaseDamage => V.HelperBaseDamage;
        /// <summary>每积累该章积分提升一档，最多配置档数。</summary>
        public static int HelperScoreStep => V.HelperScoreStep;
        /// <summary>攻击成长档数上限，防无限火力。</summary>
        public static int HelperMaxTier => V.HelperMaxTier;
        /// <summary>每档弹幕单发伤害与普通攻速成长比例；受档数与最低间隔限制。</summary>
        public static float HelperDamageGrowth => V.HelperDamageGrowth;
        /// <summary>普通攻击间隔秒。</summary>
        public static float HelperBaseInterval => V.HelperBaseInterval;
        /// <summary>最快普通攻击间隔秒。</summary>
        public static float HelperMinInterval => V.HelperMinInterval;
        /// <summary>Boss 回合帮手普通弹幕额外攻速比例，1=提高 100%；不提高远程共鸣。</summary>
        public static float HelperBossSpeedBonus => V.HelperBossSpeedBonus;
        /// <summary>Boss 回合风暴武器攻击额外+100%，普通少子风暴保持原倍率。</summary>
        public static float HelperBossStormAttackBonus => V.HelperBossStormAttackBonus;
        /// <summary>Boss 回合风暴导弹/水母/激光冷却速度额外+100%。</summary>
        public static float HelperBossStormSpeedBonus => V.HelperBossStormSpeedBonus;
        /// <summary>Boss 治疗每模拟秒恢复目标最大生命 70%，不复活死棋。</summary>
        public static float HelperBossHealPerSecond => V.HelperBossHealPerSecond;
        /// <summary>Boss 治疗连线的当前棋子攻击额外+100%，换人撤销。</summary>
        public static float HelperBossHealingAttackBonus => V.HelperBossHealingAttackBonus;
        /// <summary>Boss 治疗连线的当前棋子攻速额外+100%，换人撤销。</summary>
        public static float HelperBossHealingSpeedBonus => V.HelperBossHealingSpeedBonus;
        /// <summary>战斗只剩 1 枚存活玩家棋时，每秒恢复其最大生命 30%；不复活、不提供无敌。</summary>
        public static float HelperProtectionHealPerSecond => V.HelperProtectionHealPerSecond;
        /// <summary>最后单棋保护攻击+50%，同伴补入即撤销，不累计写回原始属性。</summary>
        public static float HelperProtectionAttackBonus => V.HelperProtectionAttackBonus;
        /// <summary>最后单棋保护攻速+50%，与已有加成相乘，回合退出撤销。</summary>
        public static float HelperProtectionSpeedBonus => V.HelperProtectionSpeedBonus;
        /// <summary>Boss 回合帮手单发弹幕伤害倍率；与加速分开，避免火力翻倍秒杀。</summary>
        public static float HelperBossDamageScale => V.HelperBossDamageScale;
        /// <summary>爬行或跳至外圈的决策间隔秒。</summary>
        public static float HelperMoveSeconds => V.HelperMoveSeconds;
        /// <summary>活棋达到此数量时转棋盘外攻击。</summary>
        public static int HelperCrowdedCount => V.HelperCrowdedCount;
        /// <summary>本章累计积分达到该值解锁激光。</summary>
        public static int HelperBeamScore => V.HelperBeamScore;
        /// <summary>开始激光所需可用积分储备。</summary>
        public static int HelperBeamReserve => V.HelperBeamReserve;
        /// <summary>激光每次持续命中消耗积分，耗尽立即停止。</summary>
        public static int HelperBeamTickCost => V.HelperBeamTickCost;
        /// <summary>帮手激光每个标准模拟步基础伤害；Boss 加速不放大激光每秒伤害。</summary>
        public static float HelperBeamDamage => V.HelperBeamDamage;
        /// <summary>激光最长持续秒。</summary>
        public static float HelperBeamSeconds => V.HelperBeamSeconds;
        /// <summary>两次巨大能量束最短间隔秒。</summary>
        public static float HelperBeamCooldown => V.HelperBeamCooldown;
        /// <summary>帮手攻击成长向玩家远程普攻传递比例，乘现有阵容火力系数。</summary>
        public static float HelperRangedAttackLink => V.HelperRangedAttackLink;
        /// <summary>帮手实际攻速成长向玩家远程攻击进度传递比例。</summary>
        public static float HelperRangedSpeedLink => V.HelperRangedSpeedLink;
        /// <summary>远程共鸣攻击最高增加 15%，不影响敌方/环境技能。</summary>
        public static float HelperRangedAttackCap => V.HelperRangedAttackCap;
        /// <summary>远程共鸣攻速最高增加 60%，钱包消费不降档，换章重置。</summary>
        public static float HelperRangedSpeedCap => V.HelperRangedSpeedCap;
        /// <summary>活棋不超过 14 时原火力；超过后单位普攻收益递减，不删除棋子或修改占格。</summary>
        public static int PlayerFirepowerSoftCount => V.PlayerFirepowerSoftCount;
        /// <summary>单位伤害倍率=(阈值/活棋数)^指数，最后按最小值夹紧。</summary>
        public static float PlayerFirepowerExponent => V.PlayerFirepowerExponent;
        /// <summary>火力最低保留比例，避免拥挤阵容失去攻击；正伤害仍至少 1。</summary>
        public static float PlayerFirepowerMinScale => V.PlayerFirepowerMinScale;
        /// <summary>从当前装配结果查玩家普攻倍率。切换配置时连同整张表换成新结果。</summary>
        public static float PlayerFirepowerAt(int alive) => V.PlayerFirepowerAt(alive);
        /// <summary>沿用事件排程概率作为当前战斗事件概率，从同一处读取该值。</summary>
        public static float BattleEventChance => V.EventScheduleChance;
        /// <summary>沿用事件稀有概率作为当前稀有事件概率，从同一处读取该值。</summary>
        public static float RareEventChance => V.EventRareChance;
        /// <summary>沿用事件延迟秒作为当前战斗事件延迟，从同一处读取该值。</summary>
        public static float BattleEventDelay => V.EventDelaySeconds;
        /// <summary>沿用事件间隔（秒）作为当前战斗事件间隔，从同一处读取该值。</summary>
        public static float BattleEventInterval => V.EventIntervalSeconds;
        /// <summary>沿用事件上限每回合作为当前上限战斗事件每回合，从同一处读取该值。</summary>
        public static int MaxBattleEventsPerRound => V.EventMaxPerRound;
        /// <summary>事件没有合法目标时，改为全队回复最大生命的比例。</summary>
        public static float EventFallbackHealRatio => V.EventFallbackHealRatio;
        /// <summary>炮火支援的范围半径（格，整数）：以最密集的敌人为中心的 (2R+1)×(2R+1)。</summary>
        public static int EventArtilleryRadius => V.EventArtilleryRadius;
        /// <summary>进入僵持/决胜支援阶段后，普通战斗事件至少推迟多少秒，避免两条大标题争抢。</summary>
        public static float EventStageDelaySeconds => V.EventStageDelaySeconds;
        // ---- 通关辅助
        public static int SupportDamage => V.AssistSupportDamage;
        // ---- 准备期
        public static float PrepDelaySeconds => V.PrepDelaySeconds;
        /// <summary>每轮抽取增益数量的下限（整数）。</summary>
        public static int PrepBuffCountMin => V.PrepBuffCountMin;
        /// <summary>每轮抽取增益数量的上限（整数，≤ 增益总数）。</summary>
        public static int PrepBuffCountMax => V.PrepBuffCountMax;
        /// <summary>生生不息、慧眼共鸣的周期回复间隔（秒）。</summary>
        public static float PrepRegenIntervalSeconds => V.PrepRegenIntervalSeconds;
        // ---- 回合结构与成长
        public static int NormalRoundsPerChapter => V.RoundNormalPerChapter;
        /// <summary>每章第一个 Boss 回合序号 = 普通回合数 + 1。</summary>
        public static int BossRoundIndex => V.RoundNormalPerChapter + 1;
        /// <summary>每章总回合数（普通 + 1 个 Boss）。</summary>
        public static int RoundsPerChapter => V.RoundNormalPerChapter + 1;
        /// <summary>跳过最后一个普通回合直接挑战 Boss 时，永久获得的攻击加成比例。</summary>
        public static float RoundSkipAttackBonus => V.RoundSkipAttackBonus;
        /// <summary>抽手牌时，已解锁棋种的基础权重（整数）。</summary>
        public static int HandKindBaseWeight => V.HandKindBaseWeight;
        /// <summary>场上已有同职业棋子时，该棋种额外增加的抽取权重（整数）。</summary>
        public static int HandClassBonusWeight => V.HandClassBonusWeight;
        /// <summary>成功打出多少张同类牌，场上已有同类棋升一星（整数 ≥1）。</summary>
        public static int UpgradePairsPerStar => V.UpgradePairsPerStar;
        /// <summary>判定“人数落后”：我方棋数 × 本值 &lt; 敌方棋数时，奖励获得额外权重（整数 ≥1）。</summary>
        public static int RewardOutnumberedFactor => V.RewardOutnumberedFactor;
    }
}
