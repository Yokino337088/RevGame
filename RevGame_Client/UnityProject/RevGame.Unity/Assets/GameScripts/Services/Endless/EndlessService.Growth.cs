using RevGame.Patches;
using System;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using UnityEngine;
namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式服务中的成长相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessService
    {
        /// <summary>从当前等级和配置得到经验门槛，拒绝零或负值，避免一次奖励连续跨级。</summary>
        public int ExperienceNeeded()
        {
            int basis = N("ExperienceBase");
            int linear = N("ExperienceLinear");
            int quadratic = N("ExperienceQuadratic");
            int result = GameRulesPatch.ExperienceNeeded(Run.level, basis, linear, quadratic);
            return result > 0 ? result : Math.Max(1, GameRules.ExperienceNeeded(Run.level, basis, linear, quadratic));
        }
        /// <summary>执行获得经验，处理本次无尽对局操作。</summary>
        private void GainExperience(int amount)
        {
            Run.xp += amount;
            // 一次结算可能获得多级经验，逐级扣除各自门槛并累加待选择的升级次数。
            while (Run.level < N("LevelMax"))
            {
                // 资格判断和实际扣除只计算一次，防止同一级重复执行复杂规则。
                int threshold = ExperienceNeeded();
                if (Run.xp < threshold)
                {
                    break;
                }
                Run.xp -= threshold;
                Run.level++;
                Run.pendingLevels++;
            }
            if (Run.level == N("LevelMax") && Run.xp >= N("OverflowExperience"))
            {
                Run.xp -= N("OverflowExperience");
                int minute = (int)(Run.seconds / V("MinuteSeconds"));
                if (minute != Run.supplyMinute)
                {
                    Run.supplyMinute = minute;
                    Run.supplyHealing = 0;
                }
                int heal = Math.Min(N("SupplyHeal"), N("SupplyHealPerMinute") - Run.supplyHealing);
                if (Run.heart < V("HeartHp") && heal > 0)
                {
                    Run.heart = Mathf.Min(V("HeartHp"), Run.heart + heal);
                    Run.supplyHealing += heal;
                }
                else
                {
                    AddScore(N("SupplyScore"));
                }
            }
        }
        /// <summary>保存候选的一组值，由无尽对局按索引使用。</summary>
        private readonly int[] _candidates = new int[16];
        /// <summary>返回无尽对局的槽位数量结果。</summary>
        private int SlotCount(int[] values)
        {
            int count = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > 0)
                {
                    count++;
                }
            }
            return count;
        }
        /// <summary>返回无尽对局的合法选项结果。</summary>
        private bool LegalChoice(int id)
        {
            if (id < 0)
            {
                return true;
            }
            if (Run.banned[id])
            {
                return false;
            }
            if (id >= 12)
            {
                return !Run.rare[id - 12] && SlotCount(Run.mains) + RareSlots() < N("MainSlots");
            }
            bool seal = id >= 6;
            int route = id % 6;
            int[] values = seal ? Run.seals : Run.mains;
            return values[route] < N(seal ? "SealMax" : "MainMax") && (values[route] > 0 || SlotCount(values) + (seal ? 0 : RareSlots()) < N(seal ? "SealSlots" : "MainSlots"));
        }
        /// <summary>
        /// 获取三个候选后再选择一次，默认优先原第一项。规则不能修改候选、随机状态或存档。
        /// 显示和提交共用同一个下标，实际加成、保存和剩余升级次数只由 Choose 处理。
        /// </summary>
        private void OfferUpgrade()
        {
            if (Run.phase != EndlessPhase.Fighting)
            {
                return;
            }
            Run.phase = EndlessPhase.Upgrade;
            RollChoices();
            int pick = GameRulesPatch.UpgradeChoice(Run.choices[0], Run.choices[1], Run.choices[2],
                Run.level, Run.formation, Run.heart, V("HeartHp"));
            if ((uint)pick >= 3u || !LegalChoice(Run.choices[pick]))
            {
                pick = 0;
            }
            string text = ChoiceText(Run.choices[pick]).Replace("\n", " ");
            if (Choose(pick))
            {
                PushBanner("升级 Lv" + Run.level + "！" + text);
            }
        }
        /// <summary>风险事件同样不弹窗：自动选“稳一手”的收益，推横幅说明。</summary>
        private void AutoEvent()
        {
            int kind = Run.eventKind;
            if (SelectEvent(false))
            {
                PushBanner("事件 · " + EventNames[kind] + "：" + EventSafeText(kind));
            }
        }
        /// <summary>巡回突破与敌方词条的名字（按巡回数轮换），横幅与 HUD 共用。</summary>
        public static readonly string[] BreakthroughNames =
        {
            "多重弩阵", "灼尽再燃", "棋心回响", "临阵换锋"
        };
        /// <summary>保存词缀名称的一组值，由无尽对局按索引使用。</summary>
        public static readonly string[] AffixNames =
        {
            "双门奔袭", "碎盾潮", "潮汐冲锋", "断线精英"
        };
        /// <summary>四种风险事件的名字，HUD 横幅和旧版弹窗共用。</summary>
        public static readonly string[] EventNames =
        {
            "遗迹守阵", "暴走潮", "刻印交换", "救援棋手"
        };
        /// <summary>“稳一手”实际给了什么，数字从表里读，和真实效果一致。</summary>
        private static string EventSafeText(int kind)
        {
            return kind == 0 ? "获得一张同名牌" : kind == 1 ? "回复棋心 " + N("EventHeal") : kind == 2 ? "刻印保持不变" : "免费补一张牌";
        }
        /// <summary>最新一条横幅文字与序号；HUD 记住读到的序号，序号变了就弹一次。</summary>
        public string Banner
        {
            get;
            private set;
        }
        = "";
        /// <summary>读取当前横幅序号，由所属对象在状态变化时更新。</summary>
        public int BannerSerial
        {
            get;
            private set;
        }
        /// <summary>
        /// 大横幅（领主来袭、领主奖励）单独一条通道：击杀领主的同一步里往往还会升级、推小横幅，
        /// 如果和小横幅共用“只显示最新一条”，增益提示会被立刻盖掉。HUD 按 MajorBannerSerial 单独弹出奖励卡。
        /// </summary>
        public string MajorBanner
        {
            get;
            private set;
        }
        = "";
        /// <summary>读取当前主要横幅序号，由所属对象在状态变化时更新。</summary>
        public int MajorBannerSerial
        {
            get;
            private set;
        }
        /// <summary>大横幅正文颜色（#RRGGBB，来自 Excel；空串表示 HUD 默认金色）。</summary>
        public string MajorBannerColor
        {
            get;
            private set;
        }
        = "";
        /// <summary>领主来袭横幅的文字颜色（纯表现常量：警示红，不是战斗数值）。</summary>
        private const string BossBannerColor = "#FF5A5A";
        /// <summary>推一条小横幅（右上角，2.8 秒）。</summary>
        private void PushBanner(string text)
        {
            Banner = text;
            BannerSerial++;
        }
        /// <summary>推一条大横幅（右侧奖励卡，放大回弹弹入、停留更久）；color 为空用 HUD 默认金色。</summary>
        private void PushMajorBanner(string text, string color)
        {
            MajorBanner = text;
            MajorBannerColor = color ?? "";
            MajorBannerSerial++;
        }
        /// <summary>执行抽取选项，处理本次无尽对局操作。</summary>
        private void RollChoices()
        {
            int count = 0;
            for (int i = 0; i < _candidates.Length; i++)
            {
                if (LegalChoice(i))
                {
                    _candidates[count++] = i;
                }
            }
            for (int i = 0; i < Run.choices.Length; i++)
            {
                if (count == 0)
                {
                    Run.choices[i] = -1;
                    continue;
                }
                int at = Next(count);
                // 第一项优先已有路线升级/缺失辅印，另外两项保留转型自由。
                if (i == 0)
                {
                    for (int n = 0; n < count; n++)
                    {
                        int candidate = _candidates[n];
                        if (candidate < 12 && (Run.mains[candidate % 6] > 0 || candidate == Run.formation))
                        {
                            at = n;
                            break;
                        }
                    }
                }
                Run.choices[i] = _candidates[at];
                _candidates[at] = _candidates[--count];
            }
        }
        /// <summary>返回无尽对局的选项文字结果。</summary>
        public string ChoiceText(int id)
        {
            if (id < 0)
            {
                return Run.heart < V("HeartHp") ? "棋心补给\n回复 " + N("SupplyHeal") : "战绩补给\n积分 +" + N("SupplyScore");
            }
            int route = id % 6;
            if (id >= 12)
            {
                return RareText(id - 12);
            }
            var config = EndlessConfig.Route(route);
            if (id >= 6)
            {
                return config.Seal + " · Lv" + (Run.seals[route] + 1) + "\n" + config.Evolution + "的配方辅印";
            }
            return config.Blessing + " · Lv" + (Run.mains[route] + 1) + "\n" + config.Description;
        }
        /// <summary>提交有效的升级选择并回到战斗，随后请求检查点。返回值表示选择是否生效。</summary>
        public bool Choose(int index)
        {
            if (Run.phase != EndlessPhase.Upgrade || index < 0 || index >= Run.choices.Length)
            {
                return Reject("当前没有这项升级");
            }
            int choice = Run.choices[index];
            // 界面收到的候选可能已被状态变化淘汰，领取前重校验，避免对失效选项写进度。
            if (!LegalChoice(choice))
            {
                return Reject("此项已满或被放逐");
            }
            if (choice < 0)
            {
                if (Run.heart < V("HeartHp"))
                {
                    Run.heart = Mathf.Min(V("HeartHp"), Run.heart + V("SupplyHeal"));
                }
                else
                {
                    AddScore(N("SupplyScore"));
                }
            }
            else if (choice >= 12)
            {
                Run.rare[choice - 12] = true;
                if (choice == 14)
                {
                    for (int i = 0; i < Units.Count; i++)
                    {
                        if (Units[i].Piece.Side == GameSide.Player)
                        {
                            Units[i].Piece.SetRoundHealthScale(PlayerHealthScale());
                        }
                    }
                }
            }
            else if (choice >= 6)
            {
                Run.seals[choice % 6]++;
            }
            else
            {
                Run.mains[choice]++;
            }
            Run.pendingLevels--;
            Run.phase = EndlessPhase.Fighting;
            Run.upgradeStreak++;
            if (Run.upgradeStreak >= 2)
            {
                Run.nextChoiceAt = Run.seconds + V("ChoiceBreather");
                Run.upgradeStreak = 0;
            }
            RequestRunCheckpoint();
            return true;
        }
        /// <summary>返回无尽对局的重抽结果。</summary>
        public bool Reroll()
        {
            if (Run.phase != EndlessPhase.Upgrade || Run.rerolls <= 0)
            {
                return Reject("本局免费重抽已用完");
            }
            Run.rerolls--;
            RollChoices();
            return true;
        }
        /// <summary>返回无尽对局的放逐结果。</summary>
        public bool Banish(int index)
        {
            if (Run.phase != EndlessPhase.Upgrade || Run.banishes <= 0 || index < 0 || index >= 3 || Run.choices[index] < 0)
            {
                return Reject("当前不能放逐此项");
            }
            Run.banned[Run.choices[index]] = true;
            Run.banishes--;
            RollChoices();
            return true;
        }
        /// <summary>消耗核心并提交有效进化，随后请求检查点。非法配方不改动棋局。</summary>
        public bool Evolve(int route)
        {
            if (route < 0 || route >= 6 || Run.phase == EndlessPhase.Result || Run.mains[route] < N("MainMax") || Run.seals[route] == 0 || Run.cores == 0 || Run.evolved[route])
            {
                return Reject("需要满级主祝福、对应辅印和核心，且未进化");
            }
            Run.cores--;
            Run.evolved[route] = true;
            Impact(new Vector2(4, 4), new Vector2(4, 4), route, V("AreaLimit"));
            RequestRunCheckpoint();
            return true;
        }
        /// <summary>执行授予手牌，处理本次无尽对局操作。</summary>
        private void GiveCards(int count)
        {
            for (int i = 0; i < count && Run.hand.Count < N("HandLimit"); i++)
            {
                Run.hand.Add(Next(Enum.GetValues(typeof(PieceKind)).Length));
            }
        }
        /// <summary>旧按钮契约明确拒绝三合一；无尽升级只能消费一张同名手牌，不自动吃掉场上同名棋子。</summary>
        public bool MergeSelected()
        {
            return Reject("选择同名手牌打出即可升级一枚棋子，场上棋子不会自动融合");
        }
        /// <summary>返回无尽对局的拆解结果。</summary>
        public bool Disassemble()
        {
            if (!CanArrange() || Run.selectedCard < 0 || Run.selectedCard >= Run.hand.Count)
            {
                return Reject("先选择一张待分解手牌");
            }
            Run.hand.RemoveAt(Run.selectedCard);
            Run.selectedCard = -1;
            Run.disassemblyPoints++;
            return true;
        }
        /// <summary>选择事件。</summary>
        public bool SelectEvent(bool risk)
        {
            if (Run.phase != EndlessPhase.Event)
            {
                return Reject("当前没有事件选择");
            }
            if (risk)
            {
                if (Run.eventKind == 2)
                {
                    for (int i = 0; i < Run.seals.Length; i++)
                    {
                        if (Run.seals[i] > 0 && Run.seals[i] < N("SealMax") && Run.seals[(i + 1) % 6] == 0)
                        {
                            Run.seals[(i + 1) % 6] = Math.Max(1, Mathf.FloorToInt(Run.seals[i] * V("ReplacementRefund")));
                            Run.seals[i] = 0;
                            break;
                        }
                    }
                }
                else
                {
                    Run.riskKind = Run.eventKind;
                    Run.riskEnds = Run.seconds + V("RiskSeconds");
                    Run.riskKillsAt = Run.kills + Run.invaderKills;
                    Run.riskDamageAt = Run.heartDamageEvents;
                    // 敌人只从左右两侧来（见 NextLane），遗迹也只能放在这两个门点上，否则永远没人去打它。
                    Run.relicGate = Next(2);
                    Run.relicHp = V("RelicHp");
                    Run.riskObjectiveDone = false;
                    if (Run.eventKind == 1)
                    {
                        Run.riskUntil = Run.riskEnds;
                    }
                }
            }
            else
            {
                if (Run.eventKind == 0)
                {
                    GiveNamedCard();
                }
                else if (Run.eventKind == 1)
                {
                    Run.heart = Mathf.Min(V("HeartHp"), Run.heart + V("EventHeal"));
                }
                else if (Run.eventKind == 3)
                {
                    GiveCards(1);
                }
            }
            Run.phase = EndlessPhase.Fighting;
            return true;
        }
        /// <summary>应用本次巡回奖励后恢复战斗并请求检查点。返回值表示两项选择均已提交。</summary>
        public bool ContinueCircuit(int breakthrough, int affix)
        {
            if (Run.phase != EndlessPhase.Circuit || breakthrough < 0 || breakthrough >= 4 || affix < 0 || affix >= 4)
            {
                return Reject("当前不能继续巡回，或词条选择非法");
            }
            if (Run.breakthroughs.Count < N("SealSlots"))
            {
                Run.breakthroughs.Add(breakthrough);
            }
            else
            {
                GiveCards(1);
            }
            if (Run.affixes.Count >= N("SealSlots"))
            {
                Run.affixes.RemoveAt(0);
            }
            Run.affixes.Add(affix);
            Run.circuit++;
            Run.heart = Mathf.Min(V("HeartHp"), Run.heart + V("HeartHp") * V("CircuitHeal"));
            // 直接回到战斗：无尽全程不停顿。
            Run.phase = EndlessPhase.Fighting;
            RequestRunCheckpoint();
            return true;
        }
        /// <summary>当前结算存在尚未成功写入的文件，允许保留结算界面重试。</summary>
        public bool HasPendingResultSave => Run?.phase == EndlessPhase.Result && (RunSavePending || RecordSavePending);

        /// <summary>冻结成绩并执行一次结算；写档失败时由结算页重试该写入。</summary>
        public void Finish()
        {
            if (Run == null || Run.settled)
            {
                return;
            }
            Run.phase = EndlessPhase.Result;
            Run.settled = true;
            Run.bankedScore = Run.score;
            RecordProgress();
            Save();
        }

        /// <summary>重写本次结算失败的文件。成功的文件不重复写入，分数也不会再次记入。</summary>
        public bool RetryResultSave()
        {
            if (Run?.phase != EndlessPhase.Result)
            {
                return false;
            }
            if (RecordSavePending)
            {
                RecordProgress();
            }
            if (RunSavePending)
            {
                Save();
            }
            return !HasPendingResultSave;
        }
    }
}
