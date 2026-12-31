#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Revolution;

namespace RevGame.Bootstrap
{
    /// <summary>为已经审核的业务测试补 GM 登记，生命周期随游戏启动宿主。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>按玩法列出缺少 GM 的动作。新运行期动作需要明确加入，面板工具和已有等价命令沿原入口。</summary>
        private static readonly (string Group, string[] Actions)[] TestActionGroups =
        {
            ("远征", new[]
            {
                "board.magic.eye-fixture",
                "board.magic.state",
                "campaign.board",
                "campaign.boss-rotation",
                "campaign.card.legal",
                "campaign.fire-check",
                "campaign.fire-check-state",
                "campaign.ground-geometry-check",
            }),
            ("无尽", new[]
            {
                "endless.audio-rules",
                "endless.boss-reward",
                "endless.boss-rules",
                "endless.boss-spawn",
                "endless.card-rules",
                "endless.checkpoint-bench",
                "endless.drag-begin",
                "endless.drag-cancel",
                "endless.drag-end",
                "endless.drag-move",
                "endless.drag-state",
                "endless.durability-rules",
                "endless.ecs-benchmark",
                "endless.ecs-rules",
                "endless.effect-batches-check",
                "endless.extended-rules",
                "endless.feedback",
                "endless.fire-preview",
                "endless.fire-state",
                "endless.guard-rules",
                "endless.guard-selection-bench",
                "endless.guard-view-check",
                "endless.horde-presentation-check",
                "endless.horde-upload-mode",
                "endless.horde-vertex-mode",
                "endless.horde-vertex-state",
                "endless.march-blockers-check",
                "endless.music",
                "endless.music-seek",
                "endless.rules",
                "endless.save-recovery-check",
                "endless.snowball-rules",
                "endless.thrust-preview",
                "endless.upgrade-preview",
                "endless.visual-capture",
                "endless.visual-capture-state",
            }),
            ("性能", new[]
            {
                "game.device-optimization.android-pixels",
                "game.device-optimization.policy-check",
                "game.display.vsync-persistence-check",
                "game.performance.attack-presence-check",
                "game.performance.background",
                "game.performance.background-bake",
                "game.performance.background-flow",
                "game.performance.background-occlusion",
                "game.performance.background-visibility",
                "game.performance.board-visibility",
                "game.performance.class-cache-check",
                "game.performance.swamp-occlusion",
                "game.performance.cleanup",
                "game.performance.panel-state",
                "game.performance.prepare",
                "game.performance.prepare-normal",
            }),
            ("续篇", new[]
            {
                "game.gal.open",
            }),
            ("资源交接", new[]
            {
                "game.scene-handoff.performance",
                "game.scene-handoff.resources",
                "game.scope-check",
                "game.scoped-request-check",
            }),
            ("大厅", new[]
            {
                "game.background-quality.state",
                "lobby.presentation-preview",
                "lobby.yaya-state",
                "lobby.yaya-idle-cycle",
            }),
            ("对照验收", new[]
            {
                "mathab.cancel",
                "mathab.start",
                "mathab.state",
            }),
            ("收藏书", new[]
            {
                "memories.test-record-clear",
            }),
            ("项目书", new[]
            {
                "project-book.drag",
                "project-book.preview-links",
                "project-book.state",
            }),
            ("围棋", new[]
            {
                "pvp.action",
                "pvp.agent-check",
                "pvp.agent-fixture",
                "pvp.agent-live",
                "pvp.agent-long-fixture",
                "pvp.agent-schema-check",
                "pvp.agent-settings",
                "pvp.agent-storage-clear",
                "pvp.agent-storage-prepare",
                "pvp.agent-storage-verify",
                "pvp.analysis-fixture",
                "pvp.drop-socket",
                "pvp.enter",
                "pvp.expansion-agent-check",
                "pvp.expansion-fixture",
                "pvp.expansion-hint-fixture",
                "pvp.expansion-hint",
                "pvp.expansion-state",
                "pvp.force-score-local",
                "pvp.kcp-long-opponent",
                "pvp.kcp-opponent",
                "pvp.kcp-opponent-state",
                "pvp.lan-agent-begin",
                "pvp.lan-agent-long",
                "pvp.lan-analysis-begin",
                "pvp.lan-game-begin",
                "pvp.lan-game-state",
                "pvp.lan-list-state",
                "pvp.lan-scroll",
                "pvp.notice-check",
                "pvp.presentation",
                "pvp.presentation-fixture",
                "pvp.presentation-point",
                "pvp.room.fixture",
                "pvp.room.snapshot",
                "pvp.tactical-android-compare",
                "pvp.tactical-android-mode",
                "pvp.tactical-android-simulate",
                "pvp.tactical-android-state",
                "pvp.tactical-compare",
                "pvp.test-cleanup",
                "pvp.ui-cache-check",
                "pvp.ui-handoff-check",
                "pvp.ui-list-compare",
                "pvp.ui-list-fixture",
                "pvp.ui-popup-fixture",
                "pvp.ui-popup-state",
            }),
            ("决斗", new[]
            {
                "pvp.duel-arcade-combo",
                "pvp.duel-arcade-prepare",
                "pvp.duel-arcade-state",
                "pvp.duel-arena-check",
                "pvp.duel-arena-state",
                "pvp.duel-command-arm",
                "pvp.duel-command-case",
                "pvp.duel-command-cleanup",
                "pvp.duel-command-state",
                "pvp.duel-command-touch",
                "pvp.duel-command-trace",
                "pvp.duel-control-check",
                "pvp.duel-control-state",
                "pvp.duel-fixture",
                "pvp.duel-hud-input-check",
                "pvp.duel-hud-input-state",
                "pvp.duel-hud-layout",
                "pvp.duel-lan-check",
                "pvp.duel-lan-hash-check",
                "pvp.duel-lan-hash-mismatch-check",
                "pvp.duel-prediction-jump",
                "pvp.duel-prediction-view-check",
                "pvp.duel-prep-cancel",
#if UNITY_EDITOR
                "pvp.duel-pages-record",
                "pvp.duel-pages-state",
#endif
                "pvp.duel-prep-lan",
                "pvp.duel-prep-peer",
                "pvp.duel-prep-state",
                "pvp.duel-recovery-check",
                "pvp.duel-recovery-state",
                "pvp.duel-test-lan-check",
            }),
            ("剧情", new[]
            {
                "story.background-refs",
                "story.boss-last-hit-fixture",
                "story.campaign-preferences-check",
                "story.chapter-passage",
                "story.presentation-cleanup",
                "story.presentation-preview",
                "story.state",
                "story.yaya-state",
                "tutorial.card",
                "tutorial.cell",
                "tutorial.finish",
            }),
            ("界面", new[]
            {
                "ui.modal-backdrops",
                "ui.mobile-panels",
            }),
            ("鸦鸦", new[]
            {
                "yaya.evaluate-window",
                "yaya.portrait-bundles",
                "yaya.reaction-cleanup",
                "yaya.reaction-state",
                "yaya.test-campaign-activity",
            }),
        };

        /// <summary>当前由 GM 发起并等待完成的跨帧操作，同一时刻只持有一个。</summary>
        private static RevRuntimeOperation _testOperation;

        /// <summary>最近一次跨帧操作的接单或完成回执，退出 Play 时清空。</summary>
        private static Dictionary<string, object> _testOperationState;

        /// <summary>等待项目动作注册后补齐这一轮 GM 命令。参数从同一个实时 Schema 取得。</summary>
        internal static void RegisterTestActionCommands()
        {
            var capabilities = RevAutomationJson.Object(RevRuntimeAutomation.Capabilities());
            var actions = (Dictionary<string, object>[])capabilities["actions"];
            var catalog = actions.ToDictionary(action => (string)action["id"], StringComparer.Ordinal);
            foreach (var group in TestActionGroups)
            {
                foreach (string action in group.Actions)
                {
                    RegisterTestCommand($"测试/{group.Group}/{action}", action, catalog);
                }
            }

            RegisterTestCommand("围棋对战/决斗回放测试准备", "pvp.duel-replay-test-arm", catalog);
            RegisterTestCommand("围棋对战/决斗回放列表预览", "pvp.duel-replay-preview", catalog);
            RegisterTestCommand("围棋对战/决斗单KCP", "pvp.duel-link-primary", catalog);
            RegisterTestCommand("围棋对战/决斗双KCP", "pvp.duel-link-dual", catalog);
            RegisterTestCommand("围棋对战/决斗实时UDP", "pvp.duel-link-udp", catalog);
            RegisterTestCommand("围棋对战/决斗网络诊断", "pvp.duel-net-stats", catalog);
            RegisterTestCommand("围棋对战/决斗预测统计", "pvp.duel-net-prediction", catalog);
            RegisterTestCommand("围棋对战/决斗网络面板开启", "pvp.duel-net-show", catalog);
            RegisterTestCommand("围棋对战/决斗网络面板关闭", "pvp.duel-net-hide", catalog);
            RegisterTestCommand("围棋对战/决斗网络统计重置", "pvp.duel-net-reset", catalog);
            RegisterTestCommand("围棋对战/决斗回放测试状态", "pvp.duel-replay-state", catalog);
            RegisterTestCommand("围棋对战/决斗回放测试清理", "pvp.duel-replay-test-cleanup", catalog);
            RegisterTestCommand("围棋对战/返回大厅", "pvp.return", catalog);
            RegisterCommand("测试/跨帧状态", "查看由 GM 触发的最近一次跨帧测试，done=true 后读取 success 和 result",
                _ => RevAutomationJson.Write(_testOperationState ?? new Dictionary<string, object> { ["done"] = true }));
            RegisterCommand("测试/取消跨帧", "取消当前跨帧测试，等跨帧状态 done=true 确认完成收尾", _ => CancelTestOperation());
        }

        /// <summary>为一个明确的动作登记固定命令名。当前构建未提供该动作时不登记对应入口。</summary>
        private static void RegisterTestCommand(string command, string action, Dictionary<string, Dictionary<string, object>> catalog)
        {
            if (!catalog.TryGetValue(action, out var entry))
            {
                return;
            }

            var schema = RevAutomationJson.Object(entry["inputSchema"]);
            var required = schema.TryGetValue("required", out var names) ? (List<object>)names : new List<object>();
            var fields = schema.TryGetValue("properties", out var properties)
                ? RevAutomationJson.Object(properties).Select(pair => (Key: pair.Key,
                    Type: (string)RevAutomationJson.Object(pair.Value)["type"], Required: required.Contains(pair.Key)))
                    .OrderByDescending(field => field.Required).ToArray()
                : Array.Empty<(string Key, string Type, bool Required)>();
            var parameters = fields.Select(field => DescribeTestParameter(field.Key, field.Type, field.Required)).ToArray();

            // 只有框架明确要求确认或实际涉及联机副作用的测试指令要求二次确认。
            bool requiresConfirmation = entry["confirm"] is true || action is "pvp.agent-live" or "pvp.drop-socket" or "pvp.action";
            string description = (string)entry["description"];
            if (fields.Any(field => !field.Required))
            {
                description += "。可选参数可省略，或用 ~ 跳过中间一项。";
            }
            if (IsTestOperation(action))
            {
                description += "。执行后查询测试/跨帧状态。";
            }

            RegisterCommand(command, description, args =>
            {
                if (args.Count > fields.Length)
                {
                    throw new RevGMUsageException("参数数量超过指令说明。");
                }

                // 仅传已填写的字段，让原业务 Schema 保留必填、范围、枚举和缺省语义。
                var payload = new Dictionary<string, object>();
                for (int i = 0; i < args.Count; i++)
                {
                    var field = fields[i];
                    string value = args.Str(i);
                    if (field.Required || value != "~")
                    {
                        payload.Add(field.Key, ReadTestParameter(field.Key, field.Type, value));
                    }
                }
                return InvokeTestAction(action, payload, requiresConfirmation);
            }, requiresConfirmation ? RevGMFlags.HighRisk : RevGMFlags.None, parameters);
        }

        /// <summary>把 Schema 键和类型展示给用户。可选位置用文本容纳省略标记，具体类型由原动作校验。</summary>
        private static RevGMArg DescribeTestParameter(string name, string type, bool required)
        {
            if (required && type == "integer")
            {
                return RevGMArg.IntRequired(name);
            }
            string label = type switch
            {
                "boolean" => name + "（true/false）",
                "integer" => name + "（整数）",
                "number" => name + "（数字）",
                _ => name
            };
            return required ? RevGMArg.Str(label) : RevGMArg.Str(label, "");
        }

        /// <summary>把面板位置参数转换为已有 Schema 所用的标量。失败时显示实际字段名。</summary>
        private static object ReadTestParameter(string name, string type, string value)
        {
            switch (type)
            {
                case "string":
                    return value;
                case "integer" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer):
                    return integer;
                case "number" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                    && !double.IsInfinity(number) && !double.IsNaN(number):
                    return number;
                case "boolean" when bool.TryParse(value, out bool flag):
                    return flag;
                default:
                    throw new RevGMUsageException($"参数 {name} 的类型应为 {type}，请查看命令说明。");
            }
        }

        /// <summary>标记需要等待多个帧的已审核动作，避免同时启动两份由 GM 持有的跨帧测试。</summary>
        private static bool IsTestOperation(string action)
        {
            return action is "campaign.boss-rotation" or "game.scope-check" or "lobby.yaya-idle-cycle" or "pvp.ui-handoff-check" or "pvp.ui-list-compare"
                or "pvp.agent-storage-prepare" or "pvp.agent-storage-verify" or "pvp.agent-storage-clear";
        }

        /// <summary>GM 先回执接单，后续帧追踪同一个操作及从接单开始新增的错误。</summary>
        private static string TrackTestOperation(string action, RevRuntimeOperation operation, int errorsBefore)
        {
            _testOperation = operation;
            _testOperationState = new Dictionary<string, object> { ["action"] = action, ["accepted"] = true, ["done"] = false };
            string queued = RevAutomationJson.Write(_testOperationState);
            WaitForTestOperation(operation, errorsBefore).Forget();
            return queued;
        }

        /// <summary>每帧读取真实终态，完成时核对释放和 Unity 错误。退出后已释放的操作停止回写。</summary>
        private static async RevTask WaitForTestOperation(RevRuntimeOperation operation, int errorsBefore)
        {
            try
            {
                while (ReferenceEquals(_testOperation, operation) && !operation.Tick())
                {
                    await RevTask.Yield();
                }
                if (ReferenceEquals(_testOperation, operation))
                {
                    _testOperationState["done"] = true;
                    _testOperationState["success"] = operation.Success;
                    _testOperationState["message"] = operation.Message;
                    _testOperationState["result"] = operation.Result;
                }
            }
            catch (Exception error)
            {
                _testOperationState["done"] = true;
                _testOperationState["success"] = false;
                _testOperationState["message"] = error.Message;
                operation.Cancel();
            }
            finally
            {
                if (ReferenceEquals(_testOperation, operation))
                {
                    _testOperation = null;
                    try
                    {
                        operation.Dispose();
                    }
                    catch (Exception error)
                    {
                        _testOperationState["success"] = false;
                        _testOperationState["message"] = "跨帧测试释放失败：" + error.Message;
                    }
                    if (_testOperationState["success"] is true && RevRuntimeAutomation.ErrorCount > errorsBefore)
                    {
                        _testOperationState["success"] = false;
                        _testOperationState["message"] = "跨帧测试期间出现 Unity 错误，请查看控制台。";
                    }
                }
            }
        }

        /// <summary>向当前跨帧操作请求取消，由它完成清理再发布状态。</summary>
        private static string CancelTestOperation()
        {
            if (_testOperation == null)
            {
                return "当前没有进行中的跨帧测试。";
            }
            _testOperation.Cancel();
            return "已发出取消请求，请查询测试/跨帧状态。";
        }

        /// <summary>启动宿主退出前取消并释放仍持有的操作，随后允许注销动作与资源域。</summary>
        private static void ReleaseTestOperation()
        {
            var operation = _testOperation;
            _testOperation = null;
            _testOperationState = null;
            if (operation != null)
            {
                try
                {
                    operation.Cancel();
                }
                finally
                {
                    operation.Dispose();
                }
            }
        }
    }
}
#endif
