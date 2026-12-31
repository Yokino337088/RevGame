#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Flow;
using RevGame.Pvp.Duel;
using RevGame.Services;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RevGame.Pvp
{
    /// <summary>隔离技巧试验使用玩家实际触点和权威帧。确定性方向向量使用独立识别器。</summary>
    public static partial class PvpAutomation
    {
        // 记录入口成功、真正观察到的动作和清理终态，查询不会推进用例。
        private static string _commandStage = "idle";
        // 第一项未满足的实测条件。
        private static string _commandError = "";
        // 本次隔离练习选择，建房后由服务冻结。
        private static string _commandProfile = "classic";
        // lan 使用隔离回环双端，local 使用正式本机人机权威。
        private static string _commandMode = "lan";
        // 本机训练保留自己创建的局号。清理前复核，防止旧测试关闭新房间。
        private static string _commandLocalId;
        // 当前训练的业务服务。模式和状态查询不得重绑定到别的对局。
        private static PvpService _commandTestService;
        // 当前触控用例的运行序号。重入时旧协程只能释放自己的触点。
        private static int _commandRunId;
        // 命令是否拥有本次隔离对局。清理勿接管普通玩家房间。
        private static bool _commandTestOwnsRoom;
        // 本轮观察到的动作、封帧和命中，仅在确认到达后更新。
        private static readonly Dictionary<string, object> CommandObserved = new Dictionary<string, object>();

        /// <summary>有限的隔离入口参数，禁止传入任意轨迹或战斗数值。</summary>
        [Serializable]
        private sealed class CommandArgs
        {
            // classic 或 technique。
            public string profile;
            // 默认 lan，可选 local 验证另一条真实服务提交路径。
            public string mode;
            // A01 至 A26，或 B01 至 B10。
            public string caseId;
            // 白名单触点路线。
            public string route;
            // 单次导出最近 1 至 128 项，零表示未指定。
            public int count;
        }

        /// <summary>注册显式的隔离入口和只读查询，GM 面板经现有受控动作表调用相同入口。</summary>
        private static void RegisterDuelCommandAutomation()
        {
            const string profileSchema = "{\"type\":\"object\",\"required\":[\"profile\"],\"properties\":{\"profile\":{\"type\":\"string\",\"enum\":[\"classic\",\"technique\"]},\"mode\":{\"type\":\"string\",\"enum\":[\"lan\",\"local\"],\"default\":\"lan\"}}}";
            const string caseSchema = "{\"type\":\"object\",\"required\":[\"caseId\"],\"properties\":{\"caseId\":{\"type\":\"string\"}}}";
            const string routeSchema = "{\"type\":\"object\",\"required\":[\"route\"],\"properties\":{\"route\":{\"type\":\"string\",\"enum\":[\"direct\",\"qcf\",\"qcb\",\"double\",\"six\",\"interrupt\",\"sink\",\"rising\",\"rising-long\"]}}}";
            const string traceSchema = "{\"type\":\"object\",\"properties\":{\"count\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":128,\"default\":32}}}";
            RevRuntimeAutomation.Register("pvp.duel-command-arm", "从隔离空闲对战页为一次可见训练局启动所选控制方案",
                profileSchema, json => ArmDuelCommands(JsonUtility.FromJson<CommandArgs>(json)), owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-command-case", "执行 A01 至 A26 或 B01 至 B10 的固定方向匹配样本",
                caseSchema, json => RunDuelCommandVector(JsonUtility.FromJson<CommandArgs>(json)?.caseId), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-command-touch", "用真实白羽摇杆和攻击按键验证指定路线，接单后查询状态",
                routeSchema, json => StartDuelCommandTouch(JsonUtility.FromJson<CommandArgs>(json)?.route), owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-command-state", "只读本次训练方案、命中、两端同帧和清理状态",
                Empty, _ => ReadDuelCommandState(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-command-trace", "只读当前隔离训练局的方向、按钮、回执和权威帧",
                traceSchema, json => ReadDuelCommandTrace(JsonUtility.FromJson<CommandArgs>(json)?.count ?? 0), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-command-cleanup", "取消本次独占的触点和训练夹具，正常房间不会被关闭",
                Empty, _ =>
                {
                    ClearDuelCommandCheck(stopRoom: true);
                    return new Dictionary<string, object> { ["cleaned"] = !_commandTestOwnsRoom, ["stage"] = _commandStage };
                }, owner: Owner);
        }

        /// <summary>在空闲隔离页组建本机或回环练习。只在夹具建局前使用一次临时控制方案。</summary>
        private static object ArmDuelCommands(CommandArgs args)
        {
            string profile = args?.profile;
            string mode = string.IsNullOrEmpty(args?.mode) ? "lan" : args.mode;
            if (profile is not ("classic" or "technique"))
            {
                return Result(false, "控制方案只接受 classic 或 technique。");
            }
            if (mode is not ("lan" or "local"))
            {
                return Result(false, "训练路径只接受 lan 或 local。");
            }
            if (RevServices.Get<StoryProgress>()?.IsIsolated != true || _commandTestOwnsRoom || !Ready(out _) ||
                Service.Core != null || Service.DuelId.Length != 0 || Service.Connected || Service.Lan != null ||
                Service.ServerHandshakePending || Service.Queued || _gameCheckRunning)
            {
                return Result(false, "请进入隔离 Play 的空闲对战页，上一轮先执行清理。");
            }
            PvpService service = Service;
            bool technique = profile == "technique";
            _commandProfile = profile;
            _commandMode = mode;
            _commandTestService = service;
            _commandTestOwnsRoom = true;
            if (mode == "local")
            {
                service.StartComputer();
                if (!service.OpenComputerDuelSelection(technique))
                {
                    string failure = string.IsNullOrEmpty(service.DuelError) ? service.Status : service.DuelError;
                    service.LeaveRoom();
                    ClearDuelCommandCheck(stopRoom: false);
                    return Result(false, "本机训练局未能建立：" + failure);
                }
                _commandLocalId = service.DuelId;
                if (!service.TrySetDuelComputerAiPaused(true))
                {
                    ClearDuelCommandCheck(stopRoom: true);
                    return Result(false, "本机训练对手未能准备。");
                }
            }
            else
            {
                // 夹具启动时先清上一局，技巧选择必须在原连接初始化之后设置。
                _commandTestOwnsRoom = false;
                object result = BeginLanGameCheck(duel: true, duelTestEntry: true, visibleDuel: true);
                if (result is not Dictionary<string, object> started || started["accepted"] is not true)
                {
                    _commandTestService = null;
                    StopLanGameCheck();
                    return result;
                }
                _commandTestOwnsRoom = true;
                if (!service.TryArmDuelTechnique(technique))
                {
                    ClearDuelCommandCheck(stopRoom: true);
                    return Result(false, "训练房间已开始，无法改写已冻结的方案。");
                }
            }
            _commandStage = "armed";
            _commandError = "";
            CommandObserved.Clear();
            return new Dictionary<string, object> { ["accepted"] = true, ["profile"] = profile, ["mode"] = mode,
                ["generation"] = service.DuelGeneration,
                ["reason"] = mode == "local" ? "请先在正式选角页确认鸦鸦。" : "等待隔离回环双方进入决斗。" };
        }

        /// <summary>执行纯识别用例。结果明确标记为方向样本，不计入实战起手或命中。</summary>
        private static object RunDuelCommandVector(string caseId)
        {
            bool known = DuelCommandVectors.TryRun(caseId, out string expected, out string actual);
            return new Dictionary<string, object> { ["accepted"] = known, ["passed"] = known && expected == actual,
                ["caseId"] = caseId, ["expected"] = expected, ["actual"] = actual, ["scope"] = "recognizer" };
        }

        /// <summary>从真实训练局接纳单次触点流程。每条路线使用新对局，避免旧动作及印记污染断言。</summary>
        private static object StartDuelCommandTouch(string route)
        {
            if (route is not ("direct" or "qcf" or "qcb" or "double" or "six" or "interrupt" or "sink" or "rising" or "rising-long"))
            {
                return Result(false, "未登记的决斗触控路线。");
            }
            var view = UnityEngine.Object.FindObjectOfType<PvpDuelView>();
            if (!_commandTestOwnsRoom || _commandStage != "armed" || !Ready(out _) || view == null || view.HudPanel == null ||
                view.IsReplay || EventSystem.current == null || !OwnsDuelCommandRoom(Service) ||
                PvpDuelView.DuelInputIsBackground || !Service.DuelBothReady || Service.DuelSnapshot.Result != 0 ||
                ((route is "qcf" or "qcb" or "double" or "six" or "rising-long") && !Service.DuelUsesTechnique))
            {
                return Result(false, "请等待当前隔离训练局双席就绪，并为该路线启用匹配的控制方案。");
            }
            PvpService service = Service;
            _commandStage = "running";
            ++_commandRunId;
            RunDuelCommandTouch(view, service, route, _commandRunId).Forget();
            return new Dictionary<string, object> { ["accepted"] = true, ["runId"] = _commandRunId, ["route"] = route };
        }

        /// <summary>等待真实权威结果，核对攻击槽、原生动作、命中和对席指纹。取消或失败后释放两个指针。</summary>
        private static async RevTask RunDuelCommandTouch(PvpDuelView view, PvpService service, string route, int runId)
        {
            string duelId = service.DuelId;
            bool local = service.Mode == PvpConnectionMode.Local;
            var stick = view.HudPanel.MoveStick.gameObject;
            var move = new PointerEventData(EventSystem.current) { pointerId = 1000 + 2 * runId };
            // 每轮使用独立指针号，旧协程的 finally 不会松开下一轮的手指。
            var attack = new PointerEventData(EventSystem.current) { pointerId = move.pointerId + 1 };
            bool ravenButton = route is "direct" or "rising" or "rising-long";
            GameObject actionButton = ravenButton ? view.HudPanel.Skill.gameObject : view.HudPanel.Jab.gameObject;
            try
            {
                // Ready 与过场结束之间，最后一张遮罩或布局仍可能在这一渲染帧拦截射线。
                await WaitForCommandCheck(service, runId, duelId, () => CanReachCommandStick(stick), "摇杆实际可接收触点");
                if (service.DuelSnapshot.FirstHealth != DuelConfig.Health || service.DuelSnapshot.SecondHealth != DuelConfig.Health)
                {
                    throw new InvalidOperationException("请在双方仍满血的独立训练局运行触控路线。");
                }
                await PrepareCommandTarget(service, runId, duelId, stick, move);
                int expectedAction = route switch
                {
                    "interrupt" => 1,
                    "double" or "six" => 3,
                    "qcb" => 4,
                    "sink" => DuelCorePipe.SinkKickAction,
                    "rising" or "rising-long" => DuelCorePipe.RisingFeatherAction,
                    _ => 2
                };
                int expectedHealth = route switch
                {
                    "interrupt" => 291,
                    "qcb" => 282,
                    "double" => 268,
                    "six" => 193,
                    "sink" => 270,
                    "rising" or "rising-long" => 283,
                    _ => 285
                };
                int start = service.DuelSnapshot.Frame;
                int hudBefore = view.HudPressCountForCheck;
                string expectedRules = route switch
                {
                    "qcf" => "M01",
                    "qcb" => "M02",
                    "double" => "M03",
                    "six" => "M01,M02",
                    "sink" => "B05",
                    "rising" => "B06Down",
                    "rising-long" => "B06",
                    _ => "Direct"
                };
                if (route == "six")
                {
                    await RunDuelCommandSix(view, service, runId, duelId, stick, move, attack);
                }
                else if (route == "sink")
                {
                    // 二段踢已经实际起手时重新下压并提前按 J。头两次命中和沉踢分别由原生确认。
                    ClickDuelHudButton(actionButton, attack);
                    await WaitForCommandCheck(service, runId, duelId, () => service.DuelSnapshot.FirstCombo == 1, "低扫命中");
                    ClickDuelHudButton(actionButton, attack);
                    await WaitForCommandCheck(service, runId, duelId, () => service.DuelSnapshot.FirstAction == 5, "确认二段踢起手");
                    await GestureDuelStick(view, service, runId, duelId, stick, move, "2");
                    ClickDuelHudButton(actionButton, attack);
                }
                else
                {
                    if (route != "direct")
                    {
                        string path = route switch
                        {
                            "qcb" => "214",
                            "double" => "236236",
                            "rising" => "2",
                            "rising-long" => "623",
                            _ => "236"
                        };
                        await GestureDuelStick(view, service, runId, duelId, stick, move, path,
                            interrupt: route == "interrupt", holdLast: route == "qcf");
                    }
                    if (route == "qcf")
                    {
                        // 异指经过左杆和松手时，原 owner 仍可同时保有前向和发动招式。
                        PressDuelHudButton(stick, attack, -.72f);
                        ReleaseCommandStick(stick, attack);
                        if (view.HudPanel.MoveStick.Direction != service.DuelSnapshot.FirstFacing)
                        {
                            throw new InvalidOperationException("非 owner 的触点改变了左杆方向。");
                        }
                        // 同指 PointerDown 重投与随后的正常 PointerClick 都只能产生一次逻辑边沿。
                        PressDuelHudButton(actionButton, attack);
                        PressDuelHudButton(actionButton, attack);
                        ExecuteEvents.Execute(actionButton, attack, ExecuteEvents.pointerUpHandler);
                        ExecuteEvents.Execute(actionButton, attack, ExecuteEvents.pointerClickHandler);
                    }
                    else
                    {
                        ClickDuelHudButton(actionButton, attack);
                    }
                }
                ReleaseCommandStick(stick, move);

                int hits = route == "six" ? 6 : route == "sink" ? 3 : 1;
                DuelSnapshot confirmed = default;
                await WaitForCommandCheck(service, runId, duelId, () =>
                {
                    DuelSnapshot snapshot = service.DuelSnapshot;
                    if (snapshot.FirstAction != expectedAction || snapshot.FirstCombo != hits || snapshot.SecondHealth != expectedHealth)
                    {
                        return false;
                    }
                    confirmed = snapshot;
                    return true;
                }, "确认动作和目标生命");
                int hitFrame = confirmed.Frame - confirmed.FirstAge + DuelConfig.ActionHitFrame(expectedAction);
                DuelSnapshot contact = service.DuelDisplay.Get(hitFrame);
                int expectedDamage = route switch
                {
                    "six" or "double" => 32,
                    "sink" => 11,
                    _ => DuelConfig.Health - expectedHealth
                };
                if (contact.FirstHit != expectedDamage || view.HudPressCountForCheck - hudBefore != hits)
                {
                    throw new InvalidOperationException("权威接触伤害或真实按钮提交次数不一致。");
                }
                string actualRules = ReadCommandRules(service, start, hits);
                if (actualRules != expectedRules)
                {
                    throw new InvalidOperationException("手势期望 " + expectedRules + "，实际 " + actualRules);
                }

                DuelSnapshot peer = default;
                if (!local)
                {
                    await WaitForCommandCheck(service, runId, duelId,
                        () => _lanGameCheck?.TryReadVisibleOpponent(service, hitFrame, out peer) == true, "客端收到同一命中帧");
                    if (peer.Hash != contact.Hash || peer.FirstHit != contact.FirstHit || peer.SecondHealth != contact.SecondHealth)
                    {
                        throw new InvalidOperationException("双方同帧指纹、伤害或生命不一致。");
                    }
                }
                int actionBit = 1 << (expectedAction - 1);
                // 动作位与既有特效分类位使用不同编码。末击必须同时通过这两条实际表现证据。
                int visualBit = expectedAction switch
                {
                    2 or 4 => 8,
                    3 => 16,
                    _ => actionBit
                };
                await WaitForCommandCheck(service, runId, duelId, () => view.Effects.ImpactsForCheck >= hits &&
                    (view.ContactActionsForCheck & actionBit) != 0 && (view.Effects.ContactMaskForCheck & visualBit) != 0, "真实画面接触反馈");
                int expectedMark = expectedAction == 2 ? DuelConfig.RavenMarkFrames : 0;
                if (contact.SecondMark != expectedMark || service.DuelHashMismatchFrame != 0)
                {
                    throw new InvalidOperationException("鸦印状态或现有权威对账结果不一致。");
                }
                CommandObserved["route"] = route;
                CommandObserved["expected"] = expectedRules;
                CommandObserved["actual"] = actualRules;
                CommandObserved["action"] = expectedAction;
                CommandObserved["slot"] = expectedAction == DuelCorePipe.SinkKickAction ? DuelCorePipe.SinkKickRequest :
                    expectedAction == DuelCorePipe.RisingFeatherAction ? DuelCorePipe.RisingFeatherRequest : expectedAction;
                CommandObserved["rawButton"] = route == "six" ? "Feast" : ravenButton ? "Raven" : "Jab";
                CommandObserved["frame"] = hitFrame;
                CommandObserved["hit"] = contact.FirstHit;
                CommandObserved["hash"] = contact.Hash;
                CommandObserved["peerHash"] = local ? null : (object)peer.Hash;
                CommandObserved["health"] = contact.SecondHealth;
                CommandObserved["energy"] = contact.FirstEnergy;
                CommandObserved["mark"] = contact.SecondMark;
                CommandObserved["hudPresses"] = hits;
                CommandObserved["contactMask"] = view.Effects.ContactMaskForCheck;
                CommandObserved["predicted"] = false;
                _commandStage = "passed";
            }
            catch (Exception error)
            {
                if (_commandRunId == runId)
                {
                    _commandError = error.Message;
                    _commandStage = "failed";
                }
            }
            finally
            {
                ReleaseCommandStick(stick, move);
                if (actionButton != null)
                {
                    ExecuteEvents.Execute(actionButton, attack, ExecuteEvents.pointerUpHandler);
                }
            }
        }

        /// <summary>仅在隔离触控用例的短等待阶段，从实际 EventSystem 检查左杆出场后能否接收指针。</summary>
        private static bool CanReachCommandStick(GameObject stick)
        {
            if (stick == null || !stick.activeInHierarchy || EventSystem.current == null)
            {
                return false;
            }
            var rect = (RectTransform)stick.transform;
            Canvas canvas = stick.GetComponentInParent<Canvas>().rootCanvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center))
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            return hits.Count > 0 && (hits[0].gameObject == stick || hits[0].gameObject.transform.IsChildOf(stick.transform));
        }

        /// <summary>用真实左杆把目标留在全套路射程内，等待蓄能。前进接近与攻击共用正常输入路径。</summary>
        private static async RevTask PrepareCommandTarget(PvpService service, int runId, string id, GameObject stick, PointerEventData pointer)
        {
            PressDuelHudButton(stick, pointer, .72f);
            await WaitForCommandCheck(service, runId, id, () => service.DuelSnapshot.SecondX - service.DuelSnapshot.FirstX <= 1250, "进入连招射程");
            ReleaseCommandStick(stick, pointer);
            await WaitForCommandCheck(service, runId, id, () => service.DuelSnapshot.FirstEnergy >= 92 &&
                service.DuelSnapshot.Frame > 0 && service.DuelSnapshot.FirstAction == 0, "充足能量与中立状态");
        }

        /// <summary>三段真实普攻后提前向左杆输入两条方向指令，沿原窗口取消，最后直按鸦宴。</summary>
        private static async RevTask RunDuelCommandSix(PvpDuelView view, PvpService service, int runId, string id,
            GameObject stick, PointerEventData move, PointerEventData attack)
        {
            GameObject jab = view.HudPanel.Jab.gameObject;
            for (int combo = 1; combo <= 3; combo++)
            {
                ClickDuelHudButton(jab, attack);
                int expectedCombo = combo;
                await WaitForCommandCheck(service, runId, id, () => service.DuelSnapshot.FirstCombo == expectedCombo, "三段普攻");
            }
            await GestureDuelStick(view, service, runId, id, stick, move, "236");
            ClickDuelHudButton(jab, attack);
            ReleaseCommandStick(stick, move);
            await WaitForCommandCheck(service, runId, id, () => service.DuelSnapshot.FirstAction == 2, "确认鸦袭起手");
            await GestureDuelStick(view, service, runId, id, stick, move, "214");
            await WaitForCommandCheck(service, runId, id, () => service.DuelSnapshot.SecondMark > 0, "鸦袭真实施印");
            ClickDuelHudButton(jab, attack);
            ReleaseCommandStick(stick, move);
            await WaitForCommandCheck(service, runId, id, () => service.DuelSnapshot.FirstAction == 4 &&
                service.DuelSnapshot.FirstCombo == 5 && service.DuelSnapshot.SecondMark == 0, "掠羽破印");
            ClickDuelHudButton(view.HudPanel.Ultimate.gameObject, attack);
        }

        /// <summary>实际 Canvas 射线选中摇杆后，沿 owner 的拖拽路径逐项采样。结束时回中测试尾键。</summary>
        private static async RevTask GestureDuelStick(PvpDuelView view, PvpService service, int runId, string id,
            GameObject stick, PointerEventData pointer, string path, bool interrupt = false, bool holdLast = false)
        {
            PressDuelHudButton(stick, pointer);
            int facing = service.DuelSnapshot.FirstFacing;
            for (int i = 0; i < path.Length; i++)
            {
                RequireCommandCheck(service, runId, id);
                int direction = path[i] - '1';
                var axis = new Vector2((direction % 3 - 1) * .65f * facing, (direction / 3 - 1) * .65f);
                var rect = (RectTransform)stick.transform;
                Vector2 local = rect.rect.center + axis * (rect.rect.width * .5f);
                pointer.position = RectTransformUtility.WorldToScreenPoint(pointer.pressEventCamera, rect.TransformPoint(local));
                ExecuteEvents.Execute(stick, pointer, ExecuteEvents.dragHandler);
                if (interrupt && i == 1)
                {
                    // 复用失焦清理。旧触点的剩余拖动在控件层被丢弃。
                    view.ClearHeldControls();
                }
                if (i + 1 < path.Length)
                {
                    await RevTask.Delay(DuelConfig.FrameMs);
                }
            }
            if (!holdLast)
            {
                ReleaseCommandStick(stick, pointer);
            }
        }

        /// <summary>只有原主机、局号和测试轮次仍有效时才等待或注入下一事件。</summary>
        private static void RequireCommandCheck(PvpService service, int runId, string id)
        {
            if (!_commandTestOwnsRoom || _commandRunId != runId || _commandStage != "running" ||
                service.DuelId != id || !service.DuelBothReady || service.DuelError.Length != 0 ||
                PvpDuelView.DuelInputIsBackground || !OwnsDuelCommandRoom(service) ||
                (service.Mode != PvpConnectionMode.Local && !service.Connected))
            {
                throw new InvalidOperationException("当前隔离技巧局已结束或取消。");
            }
        }

        /// <summary>在有限时间内轮询只读证据。超时记录原先期待的业务状态。</summary>
        private static async RevTask WaitForCommandCheck(PvpService service, int runId, string id, Func<bool> condition, string message)
        {
            float end = Time.realtimeSinceStartup + 6;
            do
            {
                RequireCommandCheck(service, runId, id);
                if (condition())
                {
                    return;
                }
                await RevTask.Yield();
            }
            while (Time.realtimeSinceStartup < end);
            throw new InvalidOperationException("等待超时：" + message);
        }

        /// <summary>直接给本轮持有或已清理的摇杆松手。重复清理只会释放该轮自己的指针 ID。</summary>
        private static void ReleaseCommandStick(GameObject stick, PointerEventData pointer)
        {
            if (stick != null)
            {
                ExecuteEvents.Execute(stick, pointer, ExecuteEvents.pointerUpHandler);
            }
        }

        /// <summary>从隔离局记录核对提交和匹配顺序，经典短指令与技巧均走同一查询。</summary>
        private static string ReadCommandRules(PvpService service, int fromFrame, int expectedPresses)
        {
            int accepted = 0;
            var rules = new List<string>();
            foreach (DuelCommandRecord entry in service.DuelCommandsTrace.Read(DuelCommandTrace.Capacity))
            {
                if (entry.Frame >= fromFrame && entry.Stage == DuelCommandStage.Press &&
                    entry.Submission is DuelCommandSubmission.NetQueued or DuelCommandSubmission.LocalBuffered)
                {
                    accepted++;
                    if (entry.Press.Rule != DuelMotionRule.Direct)
                    {
                        rules.Add(entry.Press.Rule.ToString());
                    }
                }
            }
            if (accepted != expectedPresses)
            {
                throw new InvalidOperationException("实际训练触点接纳数与路线不符。");
            }
            return rules.Count == 0 ? "Direct" : string.Join(",", rules);
        }

        /// <summary>隔离回环和本机训练统一复核业务服务、模式及当前局号。</summary>
        private static bool OwnsDuelCommandRoom(PvpService service)
        {
            return _commandTestOwnsRoom && service != null && _commandTestService == service && service.DuelId.Length != 0 &&
                (_commandMode == "local" ? _commandLocalId == service.DuelId : _lanGameCheck?.OwnsVisibleDuel(service) == true);
        }

        /// <summary>只撤销当前命令拥有的训练场景。退出回环沿现有夹具关房，本机走正常退房。</summary>
        private static void ClearDuelCommandCheck(bool stopRoom)
        {
            if (!_commandTestOwnsRoom)
            {
                return;
            }
            PvpService service = _commandTestService;
            bool owned = OwnsDuelCommandRoom(service);
            bool lan = _commandMode == "lan";
            _commandTestOwnsRoom = false;
            _commandTestService = null;
            _commandLocalId = null;
            _commandRunId++;
            if (_commandStage is "armed" or "running")
            {
                _commandStage = "cancelled";
            }
            if (owned)
            {
                UnityEngine.Object.FindObjectOfType<PvpDuelView>()?.ClearHeldControls();
            }
            if (stopRoom && lan)
            {
                StopLanGameCheck();
            }
            else if (stopRoom && owned)
            {
                service.LeaveRoom();
            }
        }

        /// <summary>返回当前试验和规则版本。只有明确读到确认帧才提供动作与命中字段。</summary>
        private static object ReadDuelCommandState()
        {
            return new Dictionary<string, object>(CommandObserved) { ["stage"] = _commandStage, ["runId"] = _commandRunId,
                ["profile"] = _commandProfile, ["ruleVersion"] = DuelMotionRecognizer.RuleVersion, ["error"] = _commandError,
                ["mode"] = _commandMode, ["ownsRoom"] = _commandTestOwnsRoom,
                ["ready"] = OwnsDuelCommandRoom(Service) && Service.DuelBothReady && !Flow.IsTransitioning &&
                    RevUI.Get<DuelLoadingPanel>() == null && RevUI.Get<DuelSelectPanel>() == null };
        }

        /// <summary>只给当前隔离训练房间导出诊断，不暴露帐户、全局键盘或位置数据。</summary>
        private static object ReadDuelCommandTrace(int count)
        {
            if (!OwnsDuelCommandRoom(Service) ||
                !Service.DuelTracesCommands || count < 0 || count > DuelCommandTrace.Capacity)
            {
                return Result(false, "仅当前隔离技巧局可查 1 至 128 项记录。");
            }
            var trace = Service.DuelCommandsTrace;
            var view = UnityEngine.Object.FindObjectOfType<PvpDuelView>();
            bool black = Service.MySide == GoSide.Black;
            var entries = new List<Dictionary<string, object>>();
            foreach (DuelCommandRecord record in trace.Read(count == 0 ? 32 : count))
            {
                bool sampled = record.Stage == DuelCommandStage.Sampled;
                bool hasPress = record.Press.Sequence > 0;
                bool confirmed = record.Stage is DuelCommandStage.Started or DuelCommandStage.Hit;
                entries.Add(new Dictionary<string, object>
                {
                    ["stage"] = record.Stage.ToString(), ["frame"] = record.Frame, ["reason"] = record.Reason.ToString(),
                    ["eventSeq"] = sampled ? record.Sample.Sequence : hasPress ? record.Press.Sequence : (long?)null,
                    ["timeMs"] = sampled ? record.Sample.TimeMs : hasPress ? record.Press.TimeMs : (long?)null,
                    ["epoch"] = sampled ? record.Sample.Epoch : hasPress ? record.Press.Epoch : (long?)null,
                    ["source"] = sampled ? record.Sample.Source.ToString() : hasPress ? record.Press.Source.ToString() : null,
                    ["directionSource"] = hasPress && record.Press.DirectionSource != DuelInputSource.None ?
                        record.Press.DirectionSource.ToString() : null,
                    ["startedMs"] = hasPress && record.Press.Rule != DuelMotionRule.Direct ? record.Press.StartedMs : (long?)null,
                    ["world"] = sampled ? record.Sample.World : (int?)null, ["relative"] = sampled ? record.Sample.Relative : (int?)null,
                    ["facing"] = sampled ? record.Sample.Facing : (int?)null,
                    ["rawButton"] = hasPress ? record.Press.Button.ToString() : record.Stage == DuelCommandStage.Suppressed ?
                        record.SuppressedButton.ToString() : null,
                    ["ruleId"] = hasPress ? record.Press.Rule.ToString() : null,
                    ["slot"] = hasPress ? (int)record.Press.Slot : record.Stage == DuelCommandStage.Sealed ?
                        DuelCorePipe.ReadActionInput(record.Input) : (int?)null,
                    ["submission"] = record.Stage == DuelCommandStage.Press ? record.Submission.ToString() : null,
                    ["jump"] = hasPress ? record.Press.Jump : (bool?)null,
                    ["input"] = record.Stage is DuelCommandStage.Committed or DuelCommandStage.Sealed ? record.Input : (int?)null,
                    ["inputSequence"] = record.InputSequence > 0 ? record.InputSequence : (int?)null,
                    ["confirmedSequence"] = record.Stage == DuelCommandStage.Receipt ? record.ConfirmedSequence : (int?)null,
                    ["pendingActionSequence"] = record.PendingActionSequence > 0 ? record.PendingActionSequence : (int?)null,
                    ["actualAction"] = record.Action > 0 ? record.Action : (int?)null, ["hit"] = record.Damage > 0 ? record.Damage : (int?)null,
                    ["health"] = confirmed ? (black ? record.Snapshot.SecondHealth : record.Snapshot.FirstHealth) : (int?)null,
                    ["energy"] = confirmed ? (black ? record.Snapshot.FirstEnergy : record.Snapshot.SecondEnergy) : (int?)null,
                    ["mark"] = confirmed ? (black ? record.Snapshot.SecondMark : record.Snapshot.FirstMark) : (int?)null,
                    ["attribution"] = hasPress ? "Local" : confirmed ? "Unattributed" : null
                });
            }
            return new Dictionary<string, object> { ["accepted"] = true, ["seat"] = (int)Service.MySide,
                ["generation"] = Service.DuelGeneration, ["overwritten"] = trace.Overwritten,
                ["directionOverwrites"] = view?.CommandDirectionOverwritesForCheck,
                ["last"] = Service.DuelInputs.Last, ["received"] = Service.DuelInputs.ReceivedThrough,
                ["pending"] = Service.DuelInputs.Pending, ["dropped"] = Service.DuelInputs.Dropped, ["events"] = entries };
        }
    }
}
#endif
