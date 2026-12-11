#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>开发态扩张验收沿用真实房间、点选和着色器，只在隔离局中设置固定开局。</summary>
    public static partial class PvpAutomation
    {
        /// <summary>登记画面夹具、可读断言和模型回执检查，GM 与 RevMCP 共用同一入口。</summary>
        private static void RegisterExpansionChecks()
        {
            RevRuntimeAutomation.Register("pvp.expansion-fixture", "隔离本地双人按真实规则下完 12 手，等待第 13 手扩张", Empty,
                _ => PrepareExpansionFixture(), owner: Owner);
            RevRuntimeAutomation.Register("pvp.expansion-state", "只读扩张手数、候选、棋面和当前融合进度", Empty,
                _ => ExpansionState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.expansion-agent-check", "人机扩张隔离验收，替换 HTTP 回执且不访问付费接口", Empty,
                _ =>
                {
                    if (!Ready(out string reason))
                    {
                        return Result(false, reason);
                    }
                    return PvpAgentChecks.RunExpansion(Service.Config);
                }, owner: Owner);
        }

        /// <summary>经普通落子入口准备两颗可被吞的白棋和一颗可融合的黑棋，避免伪造棋盘或动效。</summary>
        private static object PrepareExpansionFixture()
        {
            if (!Ready(out string reason))
            {
                return Result(false, reason);
            }
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                return Result(false, "请先开启隔离 Play");
            }
            Service.StartLocal();
            foreach (int point in new[] { 30, 31, 40, 39, 11, 60, 12, 61, 20, 69, 21, 70 })
            {
                if (!Service.Submit(GoAction.Play, point % GoCore.BoardSize, point / GoCore.BoardSize))
                {
                    return Result(false, Service.Status);
                }
            }
            return Result(Service.Core.Phase == GoPhase.Expanding && Service.Core.MoveNumber == 12, Service.Status);
        }

        /// <summary>读取候选位、最近提交方向与着色器进度。负的进度表示该席没有活动过渡。</summary>
        private static object ExpansionState()
        {
            GoCore core = Service.Core;
            PvpBoardView board = Object.FindObjectOfType<PvpBoardView>();
            IReadOnlyList<PvpMove> moves = Service.Moves;
            PvpMove latest = moves.Count == 0 ? null : moves[moves.Count - 1];
            return new Dictionary<string, object>
            {
                ["phase"] = core?.Phase.ToString() ?? "",
                ["hand"] = (core?.MoveNumber ?? 0) + 1,
                ["actor"] = core?.Turn.ToString() ?? "",
                ["placements"] = core?.PlacementCount ?? 0,
                ["selectedAnchor"] = Service.SelectedPoint,
                ["confirmedCorner"] = latest?.kind == (int)GoAction.Expand ? latest.y : -1,
                ["cornerMask"] = Service.ExpansionCornerMask,
                ["blackCaptures"] = core?.BlackCaptures ?? 0,
                ["blackOrigin"] = core?.LargeStoneOriginAt(40) ?? -1,
                ["whiteOrigin"] = core?.LargeStoneOriginAt(70) ?? -1,
                ["blackEffect"] = board?.ExpansionProgress(GoSide.Black) ?? -1,
                ["whiteEffect"] = board?.ExpansionProgress(GoSide.White) ?? -1,
                ["boardReady"] = board != null && board.ExpansionShaderReady,
                ["hash"] = core?.StateHash.ToString() ?? ""
            };
        }
    }
}
#endif
