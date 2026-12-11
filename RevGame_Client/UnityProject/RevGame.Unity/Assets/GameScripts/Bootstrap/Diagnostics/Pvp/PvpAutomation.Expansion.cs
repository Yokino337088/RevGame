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
            RevRuntimeAutomation.Register("pvp.expansion-hint-fixture", "准备隔离扩张棋局，并用固定回复验证金色建议和鸦鸦提示", Empty,
                _ => PrepareExpansionFixture(withHint: true), owner: Owner);
            RevRuntimeAutomation.Register("pvp.expansion-hint", "请求当前扩张手的建议，结果通过 pvp.expansion-state 读回",
                Empty, _ =>
                {
                    if (!Ready(out string reason) || Service.Core?.Phase != GoPhase.Expanding ||
                        !RevServices.GetRequired<StoryProgress>().IsIsolated || !Service.CanRequestHint || Service.HintPending ||
                        Service.AgentRequestFactory == Agent.DeepSeekGoRequest.Start)
                    {
                        return Result(false, reason.Length != 0 ? reason : "请先准备隔离扩张建议夹具");
                    }
                    Service.RequestHint();
                    return Result(true, Service.HintSource);
                }, owner: Owner);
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

        /// <summary>通过普通落子准备可吞噬和融合的扩张局面。建议用例另接固定响应，避免读取真实凭据。</summary>
        private static object PrepareExpansionFixture(bool withHint = false)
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
            if (withHint)
            {
                PvpAgentChecks.InstallExpansionAdvice(Service);
            }
            return Result(Service.Core.Phase == GoPhase.Expanding && Service.Core.MoveNumber == 12, Service.Status);
        }

        /// <summary>读取候选、最近提交方向、着色器参数以及鸦鸦当前显示的建议。</summary>
        private static object ExpansionState()
        {
            GoCore core = Service.Core;
            PvpBoardView board = Object.FindObjectOfType<PvpBoardView>();
            PvpPanel panel = RevUI.Get<PvpPanel>();
            GoExpansion? hint = Service.ExpansionHint;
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
                ["hintSource"] = Service.HintSource,
                ["hintAnchor"] = hint?.Anchor ?? -1,
                ["hintOrigin"] = hint?.Origin ?? -1,
                ["hintDirection"] = Service.ExpansionHintDirection,
                ["visibleHintAnchor"] = board?.VisibleExpansionAdviceAnchor ?? -1,
                ["hintSpeech"] = panel?.VisibleSpeech ?? "",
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
