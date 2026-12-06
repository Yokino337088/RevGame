using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Pieces;
using UnityEngine;
namespace RevGame.Endless
{
    /// <summary>无尽局内阶段。战斗时钟只在Fighting推进；改阵仅改变同一时钟倍率。</summary>
    public enum EndlessPhase
    {
        /// <summary>开局编队阶段，摆好阵型后才启动正式模拟。</summary>
        Formation,
        // 战斗模拟正在推进，敌群、技能与结算时钟继续更新。
        Fighting,
        // 当前等待玩家从升级候选中选择一项。
        Upgrade,
        // 当前可以整备棋盘和路线配置。
        Preparation,
        // 当前等待处理无尽中的事件选项。
        Event,
        // 当前交付一轮循环后的选择或晋级。
        Circuit,
        // 模拟暂时停住，恢复时使用保存的原阶段。
        Paused,
        // 本局已经结算，可以展示最终数据。
        Result
    }
    /// <summary>
    /// 组合技的效果类型，Excel EndlessCombo.Effect 写这些名字：
    /// Pierce 贯穿一条线并在末端爆炸；Spread 扇形多发；Rain 从天而降的箭雨；Burst 目标处范围爆裂；
    /// Pillar 目标处光柱；Chain 依次瞬斩附近敌人；Ring 以自身为中心的冲击环。
    /// 枚举只决定“怎么打”，伤害倍率、半径、数量全在表里。
    /// </summary>
    public enum EndlessComboEffect
    {
        /// <summary>沿朝向目标的直线命中经过的敌人。</summary>
        Pierce,
        // 把攻击拆成多条分散方向的射线。
        Spread,
        // 按落点分布结算多处范围命中。
        Rain,
        // 围绕目标结算一次爆发伤害。
        Burst,
        // 在目标区域落下柱形打击。
        Pillar,
        // 在不同敌人之间逐段转移命中。
        Chain,
        // 在环绕位置展开范围打击。
        Ring
    }
    /// <summary>
    /// 领主奖励（滚雪球）的效果类型，Excel EndlessBoon.Effect 写这些名字：
    /// Attack 全体伤害、AttackSpeed 全体攻速、Health 生命上限（并回满）、AuraRange 剑气/盾击范围、ComboPower 组合技伤害、Heart 棋心回复。
    /// 枚举只决定“加到哪”，加多少全在表里。
    /// </summary>
    public enum EndlessBoonEffect
    {
        /// <summary>领主恩赐强化基础攻击。</summary>
        Attack,
        // 领主恩赐强化出手速度。
        AttackSpeed,
        // 领主恩赐提供生命方面的强化。
        Health,
        // 领主恩赐扩大光环覆盖范围。
        AuraRange,
        // 领主恩赐强化组合技效果。
        ComboPower,
        // 领主恩赐作用于本局棋心。
        Heart
    }
    /// <summary>单个盘内演员的附属状态，归本局所有；离场从有限名单移除，不保留历史对象。</summary>
    public sealed class EndlessUnit
    {
        /// <summary>此无尽单位在规则核心中的棋子实例，持有阵营、兵种、占格与生命值。</summary>
        public Piece Piece;
        /// <summary>盘外领主不参与占格/气眼；Center保存连续世界坐标（单位棋格），视图只消费它。</summary>
        public bool Outside;
        /// <summary>单位在无尽场地中的中心点，用于场外移动、距离判定和视觉表现。</summary>
        public Vector2 Center;
        /// <summary>本模拟步累计承伤，限制的是所有来源的合计，防止高攻速/献祭连锁在同一步秒杀。</summary>
        public float DamageBudgetAt = -1, DamageBudgetUsed;
        /// <summary>Summoned 标记召唤物，Stone 标记棋盘石，Revived 记录是否用过复活，Elite 区分精英单位。</summary>
        public bool Summoned, Stone, Revived, Elite;
        /// <summary>
        /// AttackAt、MoveAt、CounterAt 分别记录可出手、可移动和可反击的对局时刻。
        /// BurnUntil、BurnAt 记录燃烧的结束和下一次结算，BurnDamage 记录这次燃烧的伤害，SlowUntil 记录减速到期。
        /// </summary>
        public float AttackAt, MoveAt, BurnUntil, BurnAt, BurnDamage, SlowUntil, CounterAt;
        /// <summary>BrokenUntil 是破防到期，NextSkillAt 是下一次技能时刻，WarningAt 是现有预警的时间点，BornAt 是单位入场时刻，均沿用无尽对局的秒钟。</summary>
        public float BrokenUntil, NextSkillAt, WarningAt, BornAt;
        /// <summary>BossTemplate 指定首领模板，WarningLine 指定技能预警线；两者以负一表示无对应配置。</summary>
        public int BossTemplate = -1, WarningLine = -1;
        /// <summary>本次领主借用的六章身份，1~6；出生时确定，巡回推进不会改变在场Boss。</summary>
        public int BossChapter;
        /// <summary>锁定的章节技能、三处目标和当前伤害段；全部写入存档，读档后不重新抽目标。</summary>
        public int ChapterSkill, SkillStage;
        /// <summary>这只领主累计放了几次技能；由它推导“这次是不是专属技”，读档后结果不变。</summary>
        public int SkillCasts;
        /// <summary>按技能定义保存三个棋盘点位，用于预警、命中和表现共用同一份落点。</summary>
        public BoardPos SkillA, SkillB, SkillC;
        /// <summary>入侵职责与来袭门点；屏障朝向按门点判断，身份转换后保持不变。</summary>
        public int Role, Gate;
        /// <summary>破眼蓄力结束时间/目标身份；目标移走或死亡时取消，不能隔空破眼。</summary>
        public float BreakEyeAt;
        /// <summary>首领破眼操作选中的棋子标识，具体判定时再从当前棋盘查找。</summary>
        public int BreakEyeTarget;
        /// <summary>稀有祝福的局内寿命：破眼攻速结束、静守起点和一次抵挡，不使用全局静态计时。</summary>
        public float FuryUntil, StationarySince;
        /// <summary>标记本单位是否已经满足稳守护盾条件。</summary>
        public bool SteadyShield;
        /// <summary>近战剑气下次切割的战斗时间（秒）；只有近战棋使用。存档保存，读档后不会立刻多切一次。</summary>
        public float AuraAt;
        /// <summary>组合技计数：本棋子满足搭档条件后已打出的普攻次数，到 Every 次就放一次组合技。存档保存。</summary>
        public int ComboCount;
    }
    /// <summary>外围敌人是值类型，不挂MonoBehaviour，不参与围棋连通块。Id在转入棋盘后保持。</summary>
    [Serializable]
    public struct EndlessHorde
    {
        /// <summary>该敌潮槽当前是否占用，空槽可交还给后续刷出的敌人。</summary>
        public bool active;
        /// <summary>id 是敌人身份，gate 指来袭入口，kind 指敌人种类，chainGeneration 记录该实体在链式效果中的代次。</summary>
        public int id, gate, kind, chainGeneration;
        /// <summary>献祭潮杂兵：被杀时给领主掉血。</summary>
        public bool surge;
        /// <summary>瘟沼毒囊杂兵：被杀时爆炸波及周围。</summary>
        public bool pustule;
        /// <summary>
        /// x、y 是场地坐标，hp、maxHp 是当前与最大生命，speed 是行进速度。
        /// arrivedAt、burnUntil、burnAt、frozenUntil 和 slowUntil 沿用战斗秒钟，burnDamage 保存燃烧结算量。
        /// </summary>
        public float x, y, hp, maxHp, speed, arrivedAt, burnUntil, burnAt, burnDamage, frozenUntil, slowUntil;
        /// <summary>涌入后贴住己方棋子时下次出手的战斗时间（秒）。旧存档为 0，表示可以立刻出手。</summary>
        public float attackAt;
    }
    /// <summary>表现只读伤害结果；环形缓冲覆盖旧画面不会删除任何业务伤害。</summary>
    public struct EndlessImpact
    {
        /// <summary>serial 标识这条效果回执的顺序，route 指定对应的养成路线或伤害来源。</summary>
        public int serial, route;
        /// <summary>保存一次效果的起点与终点，表现层据此布置弹道和命中点。</summary>
        public Vector2 from, to;
        /// <summary>time 是效果产生时的对局秒数，radius 是这次范围表现的半径。</summary>
        public float time, radius;
        /// <summary>
        /// 出手棋子的编号与棋种，0 表示环境/连锁这类没有具体出手者的效果。
        /// 表现层据此挑六章同款弹道或斩击、播出手动作和攻击口号；只是快照，棋子死后仍能正确播放。
        /// </summary>
        public int sourceId;
        /// <summary>表现层用于选择弹道或范围外观的棋子兵种，是否提供由同条回执的标记决定。</summary>
        public PieceKind sourceKind;
        /// <summary>sourceKind 是否有效。组合技的弹道/范围没有具体出手者（sourceId=0），但要指定六章棋种外观。</summary>
        public bool hasKind;
        /// <summary>组合技喊招回执：组合技编号 + 1（0 表示普通回执）。表现层据此弹出组合技名字飘字并播组合技音效。</summary>
        public int combo;
    }
    /// <summary>
    /// 一次真实扣血的表现回执，用来显示六章同款伤害数字。
    /// target 是被打者编号（外围杂兵和盘内棋子共用 Run.nextId 发号，不会重复），同目标同帧的数字由表现层合并。
    /// 写入时伤害已经结算完毕；环形缓冲被覆盖只会少显示一个数字，不影响任何血量。
    /// </summary>
    public struct EndlessDamageReceipt
    {
        /// <summary>serial 标识回执顺序，target 指受击对象，damage 保存规则已结算的伤害整数。</summary>
        public int serial, target, damage;
        /// <summary>伤害发生的场地位置，用来布置飘字。</summary>
        public Vector2 position;
        /// <summary>受击方的阵营，表现层可据此选择颜色或反馈。</summary>
        public GameSide side;
        /// <summary>伤害类别，用于区分普攻、效果来源和对应显示。</summary>
        public BattleDamageKind kind;
    }
    /// <summary>
    /// 一次真实死亡的表现回执。盘内棋子靠它区分“死亡”（播溶解）和“三合一被吃掉”（直接收走）；
    /// 外围杂兵没有 PieceView，表现层按 position 临时借一枚棋子视图播放同款溶解。
    /// </summary>
    /// <summary>一次盾战防御区格挡的表现回执：哪枚己方棋子的护盾挡了伤害，表现层让它的护盾泡泡波动。</summary>
    public struct EndlessBlockReceipt
    {
        /// <summary>serial 追踪回执顺序，id 指此次阻挡涉及的单位。</summary>
        public int serial, id;
        /// <summary>阻挡发生的场地位置，供表现层就地显示。</summary>
        public Vector2 position;
    }
    /// <summary>记录真实死亡之后提供给表现层的一条结果。</summary>
    public struct EndlessDeathReceipt
    {
        /// <summary>serial 是死亡回执的顺序编号，id 是死亡单位在本局的标识。</summary>
        public int serial, id;
        /// <summary>死亡回执携带的场地位置，用于安置实例回收前的表现。</summary>
        public Vector2 position;
        /// <summary>区分外围敌潮实体和盘内棋子，方便渲染层找到对应视图。</summary>
        public bool horde;
    }
    /// <summary>可序列化完整局状态。所有随机抽选、导演期限和奖励状态都属于它，读档不得重新抽选。</summary>
    [Serializable]
    public sealed class EndlessRun
    {
        /// <summary>version 是存档版本，seed、difficulty、formation 定义开局；circuit、level、xp 跟踪推进，cores 和 fragments 记录成长资源。</summary>
        public int version = 1, seed, difficulty, formation, circuit = 1, level = 1, xp, cores, fragments;
        /// <summary>
        /// nextId 是下次分配的实体编号，kills、invaderKills、eliteKills、bossKills 分别累计击杀，completedCircuits 和 maximumChain 用于循环成绩与连锁纪录。
        /// </summary>
        public int nextId = 1, kills, invaderKills, eliteKills, bossKills, completedCircuits, maximumChain;
        /// <summary>本局随机数发生器的当前状态，存档时带上才能按原序继续抽取。</summary>
        public uint random;
        /// <summary>score 累计本局积分，bankedScore 记录已入账的积分。</summary>
        public long score, bankedScore;
        /// <summary>runId 标识本局，lastDamage 给出最近受伤原因，error 记录当前流程错误。</summary>
        public string runId, lastDamage = "尚未受伤", error = "";
        /// <summary>phase 是目前阶段，previousPhase 保存暂停或阶段切换前的返回点。</summary>
        public EndlessPhase phase, previousPhase;
        /// <summary>seconds 是战斗时钟，heart 是棋心生命，formationLeft 是布阵倒计时；nextSpawn 到 nextSave 分别保存下次刷怪、事件或存档的时刻。</summary>
        public float seconds, heart, formationLeft, nextSpawn, nextInvader, nextElite, nextBoss, nextMinute, nextEvent, nextSave;
        /// <summary>slowLeft、riskUntil 和 rescueUntil 记录限时状态，nextSummon、nextPulse 与 nextBomb 记录下一次对应技能的时刻。</summary>
        public float slowLeft, riskUntil, nextSummon, nextPulse, nextBomb, rescueUntil;
        /// <summary>
        /// slowMoves 记录减速相关次数，slowMinute 限定重复触发。
        /// rerolls、banishes、pendingLevels 和 pityMisses 属于成长选择。
        /// selectedCard 和 selectedUnit 指当前选中的牌或单位。
        /// </summary>
        public int slowMoves, slowMinute = -1, rerolls, banishes, pendingLevels, pityMisses, selectedCard = -1, selectedUnit = -1;
        /// <summary>supplyMinute 记上次分钟补给，supplyHealing 记补给治疗量，disassemblyPoints 记拆解后积攒的奖励点。</summary>
        public int supplyMinute = -1, supplyHealing, disassemblyPoints;
        /// <summary>rescueUsed 限制重复救场，settled 和 scoreStopped 控制结算计分；lowEffects、shake、flashes 管理当前局的表现开关。</summary>
        public bool rescueUsed, settled, scoreStopped, lowEffects, shake = true, flashes = true;
        /// <summary>事件索引与风险任务起点，均使用战斗时间；遗迹坐标固定在盘边且每局最多一个。</summary>
        public int eventKind, riskKind = -1, riskKillsAt, riskDamageAt;
        /// <summary>
        /// riskEnds、heartShieldUntil 和 doubleShotUntil 是风险、护盾和双发的到期时间。
        /// heartShieldReady 是下一次护盾可用时刻。adaptiveBudget 和 minuteHeart 用来调整阶段压力。
        /// </summary>
        public float riskEnds, heartShieldUntil, heartShieldReady, doubleShotUntil, adaptiveBudget = 1, minuteHeart;
        /// <summary>heartDamageEvents 累计棋心受伤事件，replacementMinute 记录上次替换所处分钟，upgradeStreak 记连续升级的表现节奏。</summary>
        public int heartDamageEvents, replacementMinute = -1, upgradeStreak;
        /// <summary>
        /// 出生槽游标：每刷一只外围敌人加 1，由它推出“左/右哪一侧、第几行”。
        /// 存进档里，读档后接着轮转，不会重新从第 0 行开始把敌人挤在一起。
        /// </summary>
        public int laneCursor;
        /// <summary>下次自动补手牌的战斗时间（秒）。无尽全程不停顿，手牌由它定时补到上限，存档保存。</summary>
        public float nextCardAt;
        /// <summary>
        /// 领主奖励累计（滚雪球）：每击杀一只领主从 EndlessBoon 表抽一条累加到这里，整局永久生效、跟存档走。
        /// boonAttack 伤害加成比例、boonSpeed 攻速加成比例、boonHealth 生命上限加成比例、
        /// boonAura 剑气/盾击范围加成比例、boonCombo 组合技伤害加成比例；boonCount 已领取次数。
        /// </summary>
        public float boonAttack, boonSpeed, boonHealth, boonAura, boonCombo;
        /// <summary>本局已记录的领主恩赐数量，恩赐的各项效果另存。</summary>
        public int boonCount;
        /// <summary>下一次可以交付成长选项的时间点。</summary>
        public float nextChoiceAt;
        /// <summary>累计尚未达到下次治疗结算间隔的战斗时间。</summary>
        public float healRemainder;
        /// <summary>风险目标遗物的当前生命值。</summary>
        public float relicHp;
        /// <summary>遗物关联的入口编号，负一表示当前没有此目标。</summary>
        public int relicGate = -1;
        /// <summary>标记当前风险目标的额外要求是否已经完成。</summary>
        public bool riskObjectiveDone;
        /// <summary>同格只保留最新燃烧区，最多81格；独立时钟保证读档不多触发一次持续伤害。</summary>
        public float[] burnZoneUntil = new float[81], burnZoneDamage = new float[81];
        /// <summary>下一次地面灼烧或区域规则结算的对局时刻。</summary>
        public float nextZoneTick;
        // 六种路线是策划的枚举结构，数组长度不是可调数值；槽位上限仍取Excel。
        public int[] mains = new int[6], seals = new int[6];
        /// <summary>evolved 记录路线是否进化，banned 标记被排除的候选，rare 标记已取得的稀有能力。</summary>
        public bool[] evolved = new bool[6], banned = new bool[16], rare = new bool[4];
        /// <summary>按 81 个棋盘格记录每格的破眼收益下次可触发时刻。</summary>
        public float[] brokenEyeReady = new float[81];
        /// <summary>按六条路线分别累计已经结算的伤害，供本局统计读取。</summary>
        public double[] damage = new double[6];
        /// <summary>当前升级界面显示的三项候选编号。</summary>
        public int[] choices = new int[3];
        /// <summary>按四个入口保存已有的预警时间和下一次事件时间。</summary>
        public float[] gateWarnings = new float[4], gateNext = new float[4];
        /// <summary>当前可部署的手牌列表，列表值可转为棋子兵种。</summary>
        public List<int> hand = new List<int>();
        /// <summary>分别记录已取得的路线突破和词缀编号。</summary>
        public List<int> breakthroughs = new List<int>(), affixes = new List<int>();
        /// <summary>存档中的盘内与场外单位快照列表，由保存入口填充。</summary>
        public List<EndlessSavedUnit> units = new List<EndlessSavedUnit>();
        /// <summary>存档中的外围敌潮快照，恢复后会重新建立运行时索引。</summary>
        public EndlessHorde[] horde;

        /// <summary>
        /// 由主线程生成存档专用数据。标量和字符串按值复制，每个可变容器有独立副本。
        /// 调用方交出新建的棋子和敌潮数据，工作线程编码期间不再改动这些对象。
        /// </summary>
        internal EndlessRun CaptureForSave(List<EndlessSavedUnit> unitSnapshot, EndlessHorde[] hordeSnapshot)
        {
            var snapshot = (EndlessRun)MemberwiseClone();
            snapshot.burnZoneUntil = (float[])burnZoneUntil?.Clone();
            snapshot.burnZoneDamage = (float[])burnZoneDamage?.Clone();
            snapshot.mains = (int[])mains?.Clone();
            snapshot.seals = (int[])seals?.Clone();
            snapshot.evolved = (bool[])evolved?.Clone();
            snapshot.banned = (bool[])banned?.Clone();
            snapshot.rare = (bool[])rare?.Clone();
            snapshot.brokenEyeReady = (float[])brokenEyeReady?.Clone();
            snapshot.damage = (double[])damage?.Clone();
            snapshot.choices = (int[])choices?.Clone();
            snapshot.gateWarnings = (float[])gateWarnings?.Clone();
            snapshot.gateNext = (float[])gateNext?.Clone();
            snapshot.hand = hand == null ? null : new List<int>(hand);
            snapshot.breakthroughs = breakthroughs == null ? null : new List<int>(breakthroughs);
            snapshot.affixes = affixes == null ? null : new List<int>(affixes);
            snapshot.units = unitSnapshot;
            snapshot.horde = hordeSnapshot;
            return snapshot;
        }
    }
    /// <summary>存档只写业务数据，不序列化Unity对象或Piece内部缓存。恢复时由Board.Place重建索引。</summary>
    [Serializable]
    public sealed class EndlessSavedUnit
    {
        /// <summary>存档中的身份和兵种、盘面坐标及生命值；首领模板、预警线、角色、入口和破眼目标也随单位保存。</summary>
        public int id, kind, star, side, x, y, size, hp, maxHp, bossTemplate, warningLine, role, gate, breakEyeTarget;
        /// <summary>保存首领已施法次数、当前章节技能阶段和最多三个技能落点，以便断点续打恢复同一段演出。</summary>
        public int skillCasts, bossChapter, chapterSkill, skillStage, skillAX, skillAY, skillBX, skillBY, skillCX, skillCY;
        /// <summary>保存召唤、石头、复活、精英、稳守和场外等状态标记。</summary>
        public bool summoned, stone, revived, elite, steadyShield, outside;
        /// <summary>centerX、centerY 保存场地中心坐标，damageBudgetAt、damageBudgetUsed 保存伤害预算窗口和已扣额度。</summary>
        public float centerX, centerY, damageBudgetAt, damageBudgetUsed;
        /// <summary>保存攻击倍率、行动时刻与燃烧、减速、反击相关数值，读档按同一对局秒钟解释。</summary>
        public float attackScale, attackAt, moveAt, burnUntil, burnAt, burnDamage, slowUntil, counterAt;
        /// <summary>保存首领破防、技能和预警、出生、破眼、狂怒以及静止状态所需的时刻。</summary>
        public float brokenUntil, nextSkillAt, warningAt, bornAt, breakEyeAt, furyUntil, stationarySince;
        /// <summary>剑气或盾击下次触发的战斗时间（秒）。旧存档缺省为 0，表示首次模拟步即可出手。</summary>
        public float auraAt;
        /// <summary>上一次组合技后已积累的普攻次数。旧存档缺省为 0，从头计数。</summary>
        public int comboCount;
    }
}
