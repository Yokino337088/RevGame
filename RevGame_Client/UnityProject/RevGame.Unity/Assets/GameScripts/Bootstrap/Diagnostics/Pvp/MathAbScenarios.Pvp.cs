#if UNITY_EDITOR
using System;
using System.Collections;
using RevGame.Pvp;
using Revolution;
using UnityEditor;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RevGame.Bootstrap
{
    /// <summary>本部分集中实现 MathAB 资源包测试场景中的对战相关逻辑，和同名的其他部分一起使用。</summary>
    internal static partial class MathAbScenarios
    {
        /// <summary>固定黑方输入的交叉点。数组下标是第几轮黑方落子，格号为 y×9+x。</summary>
        private static readonly int[] PvpBlackPoints = { 40, 16, 64, 24, 56, 30, 50, 10 };

        /// <summary>旧版同一组黑方输入的正式电脑回手，逐手检查预告和实际落点。</summary>
        private static readonly int[] PvpWhitePoints = { 20, 21, 33, 57, 60, 32, 66, 51 };

        /// <summary>旧版最后一轮白方提交后的完整棋规指纹。时钟延迟作为独立指标统计。</summary>
        private const ulong PvpExpectedFinalHash = 7650388126348682108UL;

        /// <summary>从本机动作到落子反馈的最长允许等待，单位秒。超时判定为失败，不纳入统计样本。</summary>
        private const int PvpDeadlineSeconds = 6;

        /// <summary>棋盘实际着色器上用于提示即将落子的格号。</summary>
        private static readonly int PvpPreviewProperty = Shader.PropertyToID("_ComputerPreview");

        /// <summary>棋盘实际着色器上用于触发棋子落下动画的格号。</summary>
        private static readonly int PvpLandingProperty = Shader.PropertyToID("_ComputerLand");

        /// <summary>在空白的隔离人机棋盘验证本地电脑。测试期间只在内存里关闭云端，退出时恢复调用前的配置。</summary>
        internal static IEnumerator Pvp(MathAbRun run)
        {
            var service = RevServices.GetRequired<PvpService>();
            var panel = RevUI.Get<PvpPanel>();
            var view = panel?.BoardForCheck;
            if (service.Mode != PvpConnectionMode.Local || !service.IsComputerGame ||
                service.Core?.Phase != GoPhase.Playing || service.Core.Sequence != 0 || service.Core.KomiHalfPoints != 15 ||
                panel?.BattleReady != true || view == null || !view.isActiveAndEnabled)
            {
                throw new InvalidOperationException("九路对照需要已打开的空白本地人机棋盘和七目半贴目");
            }

            // 已配置云对手的开发机也能测到本地试算。只调用内存配置入口，保持本机授权文件的原样。
            bool restoreCloud = service.AgentSettings.Enabled;
            string model = service.AgentSettings.Model;
            string key = restoreCloud ? service.AgentSettings.Key : string.Empty;
            try
            {
                if (restoreCloud && !service.ConfigureAgent(string.Empty, model, false))
                {
                    throw new InvalidOperationException("无法在隔离对照中切换到本地试算");
                }
                service.ReferenceSearchForCheck = run.ReferencePath;
                yield return MeasurePvp(run, service, view);
            }
            finally
            {
                service.ReferenceSearchForCheck = false;
                if (restoreCloud)
                {
                    service.ConfigureAgent(key, model, true);
                }
            }
        }

        /// <summary>用真实服务提交固定黑子，由游戏的轮询和棋盘渲染提交白棋预告与落点。</summary>
        private static IEnumerator MeasurePvp(MathAbRun run, PvpService service, PvpBoardView view)
        {
            // 在开始计时前取预制体真正绑定的渲染器，不在游戏画面添加额外控件。
            MeshRenderer renderer;
            using (var serialized = new SerializedObject(view))
            {
                renderer = serialized.FindProperty("boardRenderer")?.objectReferenceValue as MeshRenderer;
            }
            if (renderer == null || !renderer.enabled)
            {
                throw new InvalidOperationException("九路棋盘实际渲染器不可用");
            }
            var block = new MaterialPropertyBlock();

            // 让面板过场之后的第一帧结束，计时窗只覆盖已进入的对局。
            yield return null;
            run.BeginFrames();
            try
            {
                for (int i = 0; i < PvpBlackPoints.Length; i++)
                {
                    // 第十三手进入扩张阶段。黑方跳过，白方沿本地正式策略选择锚点和方向。
                    if (i == 6)
                    {
                        if (service.Core.Phase != GoPhase.Expanding || service.Core.Sequence != 12 ||
                            !service.Submit(GoAction.SkipExpansion))
                        {
                            throw new InvalidOperationException("黑方扩张手未按原棋谱提交");
                        }
                        long expansionDeadline = Stopwatch.GetTimestamp() + PvpDeadlineSeconds * Stopwatch.Frequency;
                        while (service.Core.Sequence == 13 && Stopwatch.GetTimestamp() < expansionDeadline)
                        {
                            yield return null;
                        }
                        if (service.Core.Sequence != 14 || service.Core.Phase != GoPhase.Playing ||
                            service.Core.StateHash != 3798743933939384259UL ||
                            service.Moves[13].x != 21 || service.Moves[13].y != 0)
                        {
                            throw new InvalidOperationException("第十四手扩张结果与基线不同");
                        }
                        run.RecordRule($"扩张{PvpMoveIdentity(service.Moves[12])}|{PvpMoveIdentity(service.Moves[13])}");
                    }
                    int black = PvpBlackPoints[i];
                    int white = PvpWhitePoints[i];
                    int blackSequence = i * 2 + 1 + (i >= 6 ? 2 : 0);
                    long started = Stopwatch.GetTimestamp();
                    if (service.Core.Turn != GoSide.Black ||
                        !service.Submit(GoAction.Play, black % GoCore.BoardSize, black / GoCore.BoardSize) ||
                        service.Core.Sequence != blackSequence)
                    {
                        throw new InvalidOperationException("九路固定黑子未被提交，轮次 " + i + " " + service.Status);
                    }

                    // 只从基线定义的白棋预告格收反馈，落子前的固定节奏继续由服务推进。
                    long deadline = started + PvpDeadlineSeconds * Stopwatch.Frequency;
                    while (service.ComputerPreviewPoint != white || !PvpRendererHasPoint(renderer, block, PvpPreviewProperty, white))
                    {
                        if (Stopwatch.GetTimestamp() >= deadline || service.Core?.Sequence != blackSequence)
                        {
                            throw new InvalidOperationException("九路电脑预告格或反馈等待不一致，轮次 " + i);
                        }
                        yield return null;
                    }
                    run.RecordFeedback("黑棋提交到白棋预告写入渲染器", started);
                    // 单手累计和最重一次轮询分开记录，分片跨过的帧间隔不计入计算时间。
                    run.RecordFeedback("电脑选点最重一次轮询", 0, service.SearchPeakTicks);
                    run.RecordFeedback("电脑选点累计", 0, service.SearchTotalTicks);
                    run.RecordRule($"调度{blackSequence}|轮询={service.SearchSlices}|分组={service.TacticalSearchPartitions}");

                    // 确认白棋已经按原节奏提交，并且棋盘实际读到了该格的落子动画参数。
                    while (service.ComputerLandingPoint != white || !PvpRendererHasPoint(renderer, block, PvpLandingProperty, white))
                    {
                        if (Stopwatch.GetTimestamp() >= deadline || service.Core?.Sequence > blackSequence + 1)
                        {
                            throw new InvalidOperationException("九路电脑落子或表现提交不一致，轮次 " + i);
                        }
                        yield return null;
                    }
                    run.RecordFeedback("黑棋提交到白棋落子写入渲染器", started);
                    if (service.Core.Sequence != blackSequence + 1 || service.Core.Turn != GoSide.Black ||
                        service.Moves.Count != blackSequence + 1)
                    {
                        throw new InvalidOperationException("九路棋谱序号、回合或招数不一致，轮次 " + i);
                    }

                    PvpMove blackMove = service.Moves[blackSequence - 1];
                    PvpMove whiteMove = service.Moves[blackSequence];
                    // 实际耗时不属于棋谱一致性。留存两手各自的动作及前后指纹，同时核对累计提子。
                    run.RecordRule($"九路{PvpMoveIdentity(blackMove)}|{PvpMoveIdentity(whiteMove)}|盘面={service.Core.PositionHash}|黑提={service.Core.BlackCaptures}|白提={service.Core.WhiteCaptures}");
                    yield return null;
                }
                if (service.Core.StateHash != PvpExpectedFinalHash)
                {
                    throw new InvalidOperationException("九路固定棋谱最后一手的棋规指纹与基线不一致");
                }
            }
            finally
            {
                run.EndFrames();
            }
        }

        /// <summary>复用一个属性块看棋盘渲染命令的参数，确认反馈已提交到 Unity 渲染器。</summary>
        private static bool PvpRendererHasPoint(MeshRenderer renderer, MaterialPropertyBlock block, int propertyId, int point)
        {
            if (renderer == null || !renderer.enabled)
            {
                return false;
            }
            renderer.GetPropertyBlock(block);
            return block.HasFloat(propertyId) && block.GetFloat(propertyId) == point;
        }

        /// <summary>构造稳定棋谱身份，保留决定规则结果的字段，排除每局实际经过的时间。</summary>
        private static string PvpMoveIdentity(PvpMove move)
        {
            return $"{move.sequence},{move.side},{move.kind},{move.x},{move.y},{move.before},{move.after}";
        }
    }
}
#endif
