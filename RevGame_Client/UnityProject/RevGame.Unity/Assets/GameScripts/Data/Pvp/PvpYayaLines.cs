using System;
using System.Collections.Generic;
using RevGame.Data;
using Revolution;

namespace RevGame.Pvp
{
    /// <summary>对局台词只从导表读取。Cue由业务事实选择，供应商原文不会进入游戏UI。</summary>
    internal sealed class PvpYayaLines
    {
        /// <summary>保存行的键值映射，供配置装配按键重复查询。</summary>
        private readonly Dictionary<string, List<PvpYayaLine>> _lines = new Dictionary<string, List<PvpYayaLine>>(StringComparer.Ordinal);
        /// <summary>保存下一个的键值映射，供配置装配按键重复查询。</summary>
        private readonly Dictionary<string, int> _next = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>旧资源包只有无前缀事件。新版一旦分组，就必须逐组配齐，避免串词。</summary>
        internal bool HasRoleLines { get; }

        /// <summary>由对局面板入场装配，加载并校验台词、表情与落点占位符。</summary>
        public PvpYayaLines(YayaExpressionCatalog catalog)
        {
            foreach (var row in RevDataTableManager.Get<PvpYayaLineTable>().All)
            {
                if (string.IsNullOrWhiteSpace(row.Cue) || string.IsNullOrWhiteSpace(row.Line) ||
                    float.IsNaN(row.Seconds) || float.IsInfinity(row.Seconds) || row.Seconds <= 0)
                {
                    throw new InvalidOperationException("九路围棋鸦鸦台词的事件、文本或秒数非法，编号 " + row.Id);
                }
                if (!_lines.TryGetValue(row.Cue, out var entries))
                {
                    entries = new List<PvpYayaLine>();
                    _lines.Add(row.Cue, entries);
                }
                // 入场校验Excel表情，缺图在转场时就能发现。
                catalog.Find(row.Expression);
                if (row.Cue.StartsWith("Cast.", StringComparison.Ordinal) && row.Cue != "Cast.Opening" &&
                    (!row.Line.Contains("{side}") || !row.Line.Contains("{model}") || !row.Line.Contains("{hand}")))
                {
                    throw new InvalidOperationException("模型赛播报缺少棋色、棋手或手数 " + row.Id);
                }
                int separator = row.Cue.IndexOf('.');
                string cue = row.Cue.Substring(separator + 1);
                bool expansion = cue == "HintExpansionCloud" || cue == "HintExpansionLocal";
                if (expansion && !row.Line.Contains("{direction}"))
                {
                    throw new InvalidOperationException("扩张台词缺少 {direction}，编号 " + row.Id);
                }
                bool needsPoint = expansion || cue == "OpponentPlay" || cue.StartsWith("Analysis", StringComparison.Ordinal) ||
                    cue == "HintCloud" || cue == "HintLocal" || cue == "HintBait";
                if (needsPoint && !row.Line.Contains("{point}"))
                {
                    throw new InvalidOperationException("九路围棋落点台词缺少 {point}，编号 " + row.Id);
                }
                entries.Add(row);
            }

            HasRoleLines = !_lines.ContainsKey("Opening");
            foreach (string cue in new[] { "Opening", "HintThinking", "HintCloud", "HintLocal", "HintPass",
                "OpponentThinking", "OpponentPlay", "OpponentPass", "OpponentFallback",
                "HintExpansionThinking", "HintExpansionCloud", "HintExpansionLocal", "HintExpansionSkip",
                "AnalysisAttack", "AnalysisDefend", "AnalysisConnect", "AnalysisTerritory", "AnalysisReduce", "AnalysisEndgame", "AnalysisBalance" })
            {
                RequireCue(cue, true);
                if (HasRoleLines)
                {
                    RequireCue(cue, false);
                }
            }
            RequireCue("Taunt", true);
            RequireCue("HintBait", true);
        }

        /// <summary>人机由鸦鸦执棋，局域网、自定义服务器和本地双人都由她给真人支招。</summary>
        private string MatchKey(string cue, bool computer)
        {
            return HasRoleLines ? (computer ? "Computer." : "Human.") + cue : cue;
        }

        /// <summary>入场时直接指出缺失的角色与事件，避免下到一半才发现缺词。</summary>
        private void RequireCue(string cue, bool computer)
        {
            string key = MatchKey(cue, computer);
            if (!_lines.ContainsKey(key))
            {
                throw new InvalidOperationException("九路围棋鸦鸦台词缺少事件 " + key);
            }
        }

        /// <summary>用带角色的完整键轮换对局台词，教程仍按独立教学事件读取。</summary>
        public PvpYayaLine TakeMatch(string cue, bool computer)
        {
            return Take(MatchKey(cue, computer));
        }

        /// <summary>老包没有解说表时保持安静，避免误用电脑棋手的第一人称台词。</summary>
        internal PvpYayaLine Commentary(string cue)
        {
            string key = "Cast." + cue;
            return _lines.ContainsKey(key) ? Take(key) : default;
        }

        /// <summary>相同事件轮换整行配置，台词与表情总是成对。</summary>
        public PvpYayaLine Take(string cue)
        {
            var entries = _lines[cue];
            _next.TryGetValue(cue, out int index);
            _next[cue] = (index + 1) % entries.Count;
            return entries[index];
        }
    }
}
