using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace RevGame.Pvp.Agent
{
    /// <summary>可选的只读传输观测，不包含认证信息或响应正文；固定响应测试无需实现。</summary>
    internal interface IGoAgentMetrics
    {
        /// <summary>执行观测进度，处理本次 AI 对战接入操作。</summary>
        void ObserveProgress();
        /// <summary>提供 AI 对战接入中 HTTP 状态的当前值。</summary>
        long HttpStatus { get; }
        /// <summary>提供 AI 对战接入中响应字节的当前值。</summary>
        ulong ResponseBytes { get; }
        /// <summary>首次字节，单位为秒。</summary>
        double FirstByteSeconds { get; }
        /// <summary>提供 AI 对战接入中数据结构 JSON 的当前值。</summary>
        string SchemaJson { get; }
    }

    /// <summary>仅携带本地白名单原因，不保存响应正文、标头或Key，日志可安全输出。</summary>
    internal sealed class GoAgentRequestException : Exception
    {
        /// <summary>用给定的原因建立围棋 AI 助手请求异常的初始状态。</summary>
        internal GoAgentRequestException(string reason) : base(reason)
        {
        }
    }

    /// <summary>模型只选择候选ID。动作身份、棋谱序号、用时和结果指纹全部由本地规则生成。</summary>
    public sealed class GoAgentAction
    {
        /// <summary>保存标识，供 AI 对战接入读取。</summary>
        public string Id;
        /// <summary>记录围棋 AI 助手操作采用的分类，供后续分支选择。</summary>
        public GoAction Kind;
        /// <summary>AI 对战接入使用的 X 轴坐标；AI 对战接入使用的 Y 轴坐标。</summary>
        public int X = -1, Y = -1;
    }

    /// <summary>一次决策拥有独立快照与候选；完整Clone保留劫历史，避免只凭81格误判合法性。</summary>
    public sealed class GoAgentPosition
    {
        /// <summary>读取当前提示词，由所属对象在状态变化时更新。</summary>
        public string Prompt
        {
            get;
            private set;
        }
        /// <summary>保存时序，供 AI 对战接入读取。</summary>
        private int _sequence;
        /// <summary>保存哈希，供 AI 对战接入读取。</summary>
        private ulong _hash;
        /// <summary>收集 AI 对战接入当前使用的操作条目。</summary>
        private readonly List<GoAgentAction> _actions = new List<GoAgentAction>();
        // 正式限时对弈可直接生成动作，仍由模型自主选择。
        internal bool DirectDecision { get; set; }

        /// <summary>记录真正发给模型的候选数，含停一手或跳过扩张。</summary>
        internal int ActionCount => _actions.Count;

        /// <summary>集中处理选择态，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Selection
        {
            /// <summary>保存操作标识，供 AI 对战接入读取。</summary>
            public string actionId;
        }

        /// <summary>返回 AI 对战接入的匹配结果。</summary>
        public bool Matches(GoCore core)
        {
            return core != null && core.Sequence == _sequence && core.StateHash == _hash;
        }

        /// <summary>从一次只读棋面生成候选与请求。复用试盘时每个候选仍校验完整劫历史和执棋方。</summary>
        public static GoAgentPosition Create(GoCore core, GoSide side, bool advice = false, bool analysis = false, string history = null)
        {
            var result = new GoAgentPosition { _sequence = core.Sequence, _hash = core.StateHash };
            GoCore snapshot = core.Clone();
            var text = new StringBuilder(1100);
            text.Append("9路，阶段=").Append(snapshot.Phase).Append("，你执").Append(side == GoSide.Black ? "黑" : "白")
                .Append("，第").Append(snapshot.MoveNumber + 1).Append("手。子+独占空，白贴").Append(snapshot.KomiHalfPoints)
                .Append("半目。双停或满额计分。\n");
            if (!string.IsNullOrEmpty(history))
            {
                text.Append("近期棋谱：").Append(history).Append('\n');
            }
            if (snapshot.NextExpansionMove != 0)
            {
                text.Append("下一扩张手=").Append(snapshot.NextExpansionMove).Append("，2×2融合吞子，不占落子额度。\n");
            }
            if (snapshot.Phase != GoPhase.Playing)
            {
                text.Append("棋盘自下而上，0空1黑2白：\n");
                for (int y = 0; y < GoCore.BoardSize; y++)
                {
                    for (int x = 0; x < GoCore.BoardSize; x++)
                    {
                        text.Append((int)snapshot.GetStone(x, y));
                    }
                    text.Append('\n');
                }
            }
            if (snapshot.ExpansionEnabled)
            {
                AppendLargeStones(text, snapshot);
            }
            if (core.ConsecutivePasses > 0)
            {
                text.Append("上手停一手。\n");
            }
            if (snapshot.PlacementLimit > 0)
            {
                text.Append("剩余落子预算=").Append(snapshot.PlacementLimit - snapshot.PlacementCount).Append('\n');
            }
            var liberties = new int[GoCore.PointCount];
            if (snapshot.Phase == GoPhase.Playing || snapshot.Phase == GoPhase.Expanding)
            {
                AppendTacticalGroups(text, snapshot, liberties);
            }
            if (core.Phase == GoPhase.Playing)
            {
                // 合法名单按行扫描，同一次请求复用私有试盘，绝不与异步返回的候选共享可变对象。
                GoCore trial = snapshot.Clone();
                // 使用同一合法试盘记录事实，按行列顺序列出，避免暗含本地评分或优先级。
                // 数字直接标在对应空点，合并棋面和候选表。只额外标注提子或一气的变化。
                text.Append("左下(0,0)，x向右。B黑 W白 -禁入，数字=可落索引，+n提n子，!落子后仅一气。\n");
                for (int y = 0; y < GoCore.BoardSize; y++)
                {
                    text.Append("y=").Append(y).Append(':');
                    for (int x = 0; x < GoCore.BoardSize; x++)
                    {
                        int point = y * GoCore.BoardSize + x;
                        GoSide stone = snapshot.GetStone(point);
                        if (stone != GoSide.Empty)
                        {
                            text.Append(stone == GoSide.Black ? "B " : "W ");
                            continue;
                        }
                        if (side != snapshot.Turn || !trial.TryAlternativePlayFrom(snapshot, point, out GoPlayResult outcome))
                        {
                            text.Append("- ");
                            continue;
                        }
                        text.Append(result._actions.Count);
                        if (outcome.CapturedCount > 0)
                        {
                            text.Append('+').Append(outcome.CapturedCount);
                        }
                        if (trial.CopyLiberties(point, liberties) == 1)
                        {
                            text.Append('!');
                        }
                        text.Append(' ');
                        result._actions.Add(new GoAgentAction { Id = "play_" + x + "_" + y, Kind = GoAction.Play, X = x, Y = y });
                    }
                    text.Append('\n');
                }
                text.Append(result._actions.Count).Append("=pass");
                result._actions.Add(new GoAgentAction { Id = "pass", Kind = GoAction.Pass });
                // 认输由玩家明确决定，首版不让付费模型意外替玩家结束整局。
            }
            else if (core.Phase == GoPhase.Scoring && !core.HasConfirmed(side))
            {
                // 首版接受当前死子方案；不让模型反复切死子造成无界请求。玩家仍可恢复对弈提出分歧。
                result._actions.Add(new GoAgentAction { Id = "confirm", Kind = GoAction.ConfirmScore });
                text.Append("数子阶段：接受当前双方可见方案；死活争议由玩家恢复对弈。\n");
            }
            else if (core.Phase == GoPhase.Expanding && core.Turn == side)
            {
                AppendExpansionActions(text, snapshot, side, result._actions);
            }
            if (snapshot.Phase == GoPhase.Scoring)
            {
                text.Append("合法候选：");
                for (int i = 0; i < result._actions.Count; i++)
                {
                    text.Append(i).Append('=').Append(result._actions[i].Id).Append(' ');
                }
            }
            text.Append(analysis ? "\n请按要求返回胜率估计和本次候选索引。" : "\n调用choose_go_action工具，actionIndex选本次候选的索引。");
            if (advice)
            {
                text.Append(snapshot.Phase == GoPhase.Expanding
                    ? "\n这是给玩家的扩张建议。比较能吞掉的敌棋、融合后的气和对手可能的反击，独立选择扩张方向或跳过。"
                    : "\n这是给玩家的落子建议。优先指出当下最值得考虑的一手；有意义的着手尚存时不要停一手。");
            }
            result.Prompt = text.ToString();
            return result;
        }

        /// <summary>棋色矩阵上补充不可被覆盖的大棋位置，坐标表示 2×2 左下角。</summary>
        private static void AppendLargeStones(StringBuilder text, GoCore snapshot)
        {
            text.Append("现存大棋左下坐标：");
            for (int origin = 0; origin < GoCore.PointCount; origin++)
            {
                if (snapshot.LargeStoneOriginAt(origin) == origin)
                {
                    text.Append('(').Append(origin % GoCore.BoardSize).Append(',').Append(origin / GoCore.BoardSize).Append(") ");
                }
            }
            text.Append('\n');
        }

        /// <summary>列出合法扩张范围、吞子数和气数。建议、对手和托管都可选择跳过。</summary>
        private static void AppendExpansionActions(StringBuilder text, GoCore snapshot, GoSide side, List<GoAgentAction> actions)
        {
            text.Append("扩张阶段：选已有普通棋并覆盖2×2。范围内敌棋全部移除，己棋融合，已有大棋不可覆盖。").Append('\n');
            for (int anchor = 0; anchor < GoCore.PointCount; anchor++)
            {
                if (snapshot.GetStone(anchor) != side || snapshot.LargeStoneOriginAt(anchor) >= 0)
                {
                    continue;
                }
                for (int corner = 0; corner < 4; corner++)
                {
                    if (!snapshot.TryPreviewExpansion(side, anchor, corner, out GoExpansion expansion, out _))
                    {
                        continue;
                    }
                    text.Append(actions.Count).Append(" 锚(").Append(anchor % GoCore.BoardSize).Append(',').Append(anchor / GoCore.BoardSize)
                        .Append(") 左下(").Append(expansion.Origin % GoCore.BoardSize).Append(',').Append(expansion.Origin / GoCore.BoardSize)
                        .Append(") 吞").Append(expansion.SwallowedCount).Append(" 气").Append(expansion.Liberties).Append('\n');
                    actions.Add(new GoAgentAction { Id = "expand_" + anchor + "_" + corner, Kind = GoAction.Expand, X = anchor, Y = corner });
                }
            }
            text.Append(actions.Count).Append("=skip_expansion");
            actions.Add(new GoAgentAction { Id = "skip_expansion", Kind = GoAction.SkipExpansion, X = -1, Y = -1 });
        }

        /// <summary>用独立棋面快照列出双方一气、两气棋块的气口。这里给的是可核对的几何事实，读棋仍需考虑应手。</summary>
        private static void AppendTacticalGroups(StringBuilder text, GoCore snapshot, int[] liberties)
        {
            var analysis = new GoBoardAnalysis();
            snapshot.Analyze(analysis);
            var score = analysis.Score;
            text.Append("即时数子：黑子").Append(score.BlackStones)
                .Append(" 空").Append(score.BlackTerritory).Append("，白子").Append(score.WhiteStones)
                .Append(" 空").Append(score.WhiteTerritory).Append("，中立").Append(score.Neutral)
                .Append("，含贴目黑减白（半目单位）").Append(score.DifferenceHalfPoints).Append('\n');
            text.Append("紧气块（1黑2白）：");
            bool found = false;
            for (int index = 0; index < GoCore.PointCount; index++)
            {
                if (analysis.Group[index] != index || analysis.Liberties[index] > 2)
                {
                    continue;
                }
                found = true;
                int x = index % GoCore.BoardSize;
                int y = index / GoCore.BoardSize;
                text.Append('\n').Append((int)snapshot.GetStone(x, y)).Append("块(").Append(x).Append(',').Append(y).Append(")的气=");
                int count = snapshot.CopyLiberties(index, liberties);
                for (int i = 0; i < count; i++)
                {
                    int point = liberties[i];
                    text.Append('(').Append(point % GoCore.BoardSize).Append(',').Append(point / GoCore.BoardSize).Append(')');
                }
            }
            if (!found)
            {
                text.Append("无");
            }
            text.Append('\n');
        }

        /// <summary>为本手严格工具Schema复制全部合法ID，不把候选缩成启发式前三手。</summary>
        public string[] CopyActionIds()
        {
            var ids = new string[_actions.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = _actions[i].Id;
            }
            return ids;
        }

        /// <summary>失败诊断仅返回受控形状/坐标，绝不返回任意模型正文。</summary>
        public string RejectionReason(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return "模型JSON为空白";
            }
            if (content.Contains("actionIndex"))
            {
                return "模型动作索引越界或格式不符";
            }
            try
            {
                string id = JsonUtility.FromJson<Selection>(content)?.actionId;
                if (string.IsNullOrEmpty(id))
                {
                    return "模型JSON缺少actionId";
                }
                if (System.Text.RegularExpressions.Regex.IsMatch(id, "^play_[0-8]_[0-8]$"))
                {
                    return "模型选择了非合法候选:" + id;
                }
                return "模型actionId类型或格式不符";
            }
            catch (Exception)
            {
                return "模型JSON解析失败";
            }
        }

        /// <summary>尝试读取操作，并通过输出参数带回本次判断所需的结果。</summary>
        public bool TryReadAction(string content, out GoAgentAction action)
        {
            action = null;
            if (string.IsNullOrWhiteSpace(content) || content.Length > 4096)
            {
                return false;
            }
            // 整数协议是生产工具调用；旧actionId仅兼容既有离线夹具，两个协议都严格校验成员。
            var match = System.Text.RegularExpressions.Regex.Match(content, "^\\s*\\{\\s*\"actionIndex\"\\s*:\\s*(\\d+)\\s*\\}\\s*$");
            if (match.Success)
            {
                return int.TryParse(match.Groups[1].Value, out int index) && TryGetAction(index, out action);
            }
            Selection selected;
            try
            {
                selected = JsonUtility.FromJson<Selection>(content);
            }
            catch (Exception)
            {
                return false;
            }
            foreach (GoAgentAction candidate in _actions)
            {
                if (candidate.Id == selected?.actionId)
                {
                    action = candidate;
                    return true;
                }
            }
            return false;
        }

        /// <summary>只解析当前快照的索引。调用方还要确认此快照仍与实盘一致。</summary>
        internal bool TryGetAction(int index, out GoAgentAction action)
        {
            action = index >= 0 && index < _actions.Count ? _actions[index] : null;
            return action != null;
        }
    }
}
