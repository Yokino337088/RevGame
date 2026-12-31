#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    // 仅开发态控制隔离白方；可见席的点选和锁角仍使用正常 RevUI 按钮。
    public static partial class PvpAutomation
    {
        /// <summary>集中保存决斗客方参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable]
        private sealed class DuelGuestArgs
        {
            // 指定要预选或确认的白方角色；加载阶段仅使用 releaseLoad。
            public int role;
            /// <summary>跟踪诊断用例的确认是否成立。</summary>
            public bool confirm;
            /// <summary>跟踪诊断用例的释放加载是否成立。</summary>
            public bool releaseLoad;
        }

        // 复用真实 UTP 房间与 GameFlow，不直接调用场景激活或修改权威状态。
        private static void RegisterDuelPreparationAutomation()
        {
            RevRuntimeAutomation.Register("pvp.duel-prep-lan", "空棋盘建立可见 UTP 决斗，保留玩家真实选角与白方 37% 加载等待", Empty,
                _ => BeginLanGameCheck(duel: true, duelTestEntry: true, visibleDuel: true, manualPreparation: true), owner: Owner);
#if UNITY_EDITOR
            RevRuntimeAutomation.Register("pvp.duel-pages-record", "在手动准备的回环局录制选角至结算", Empty, _ => StartPages(), owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-pages-state", "读取白羽录制阶段与帧目录", Empty, _ => new Dictionary<string, object>
            {
                ["stage"] = _pagesStage, ["directory"] = _pagesDir, ["error"] = _pagesError
            }, readOnly: true, owner: Owner);
#endif
            const string schema = "{\"type\":\"object\",\"properties\":{\"role\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":2},\"confirm\":{\"type\":\"boolean\"},\"releaseLoad\":{\"type\":\"boolean\"}},\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("pvp.duel-prep-peer", "隔离白方经 UTP 预选、确认或完成加载，不改可见端状态", schema, json =>
            {
                var args = JsonUtility.FromJson<DuelGuestArgs>(json);
                bool accepted = args != null && _lanGameCheck?.ApplyGuestPreparation(Service, args.role, args.confirm, args.releaseLoad) == true;
                return Result(accepted, accepted ? "" : "当前不是可操作的隔离准备阶段");
            }, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-prep-state", "只读两席权威选角、加载百分比、可见面板与活动场景", Empty,
                _ => ObserveDuelPreparation(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("pvp.duel-prep-cancel", "幂等撤销本次准备，供验收失败时释放预加载队列", Empty, _ =>
            {
                Service.AbortDuelPreparation();
                return Result(true, "");
            }, owner: Owner);
        }

        // 场景名和面板是现场读回。阶段读权威副本，避免把 UI 动画当作业务通过。
        private static object ObserveDuelPreparation()
        {
            var service = Service;
            var state = service.DuelPrep;
            var select = RevUI.Get<DuelSelectPanel>();
            var loading = RevUI.Get<DuelLoadingPanel>();
            var panel = (DuelPrepPanelBase)loading ?? select;
            var background = panel == null ? null : panel.transform.Find("screenBackground")?.GetComponent<Image>();
            return new Dictionary<string, object>
            {
                ["phase"] = state?.phase.ToString() ?? "",
                ["seconds"] = service.DuelPickSeconds,
                ["black"] = service.DuelRoleFor(1).ToString(),
                ["white"] = service.DuelRoleFor(2).ToString(),
                ["locked"] = state?.locked ?? 0,
                ["blackLoad"] = state?.blackLoad ?? 0,
                ["whiteLoad"] = state?.whiteLoad ?? 0,
                ["canPick"] = service.DuelCanPick,
                ["guestCanPick"] = _lanGameCheck?.OwnsVisibleDuel(service) == true && _lanGameCheck.GuestCanPick,
                ["selectPanel"] = select != null,
                ["loadingPanel"] = loading != null,
                ["boardPanelVisible"] = RevUI.Get<PvpPanel>()?.gameObject.activeInHierarchy == true,
                ["backgroundReady"] = background != null && background.sprite != null && background.sprite.packed &&
                    background.rectTransform.rect.width > 1 && background.rectTransform.rect.height > 1,
                ["riftShader"] = background?.material.shader.isSupported == true ? background.material.shader.name : "",
                ["scene"] = RevScene.CurrentName,
                ["sceneLoading"] = RevScene.IsLoading,
                ["transitioning"] = Flow.IsTransitioning,
                ["ready"] = service.DuelBothReady,
                ["frame"] = service.DuelSnapshot.Frame,
                ["error"] = service.DuelError
            };
        }
#if UNITY_EDITOR
        /// <summary>只记录通过真实按钮操作的可见回环局，始终保存最后一次采集结果。</summary>
        private static string _pagesStage = "idle", _pagesDir = "", _pagesError = "";

        /// <summary>只允许从本机拥有的隔离选角页开始，避免误操作真实玩家。</summary>
        private static object StartPages()
        {
            if (_pagesStage == "running" || _lanGameCheck?.OwnsVisibleDuel(Service) != true ||
                !_lanGameCheck.GuestCanPick || !Service.DuelCanPick || RevUI.Get<DuelSelectPanel>() == null)
            {
                return Result(false, "需要可见的手动准备回环局");
            }
            _pagesDir = System.IO.Path.GetFullPath(System.IO.Path.Combine("../../../.codex/work/duel-six", Guid.NewGuid().ToString("N")));
            System.IO.Directory.CreateDirectory(_pagesDir);
            _pagesStage = "running";
            _pagesError = "";
            RevMono.StartCoroutine(RecordPages());
            return Result(true, "");
        }

        /// <summary>帧末按真实时间采样，不切场、不改血量。等待对端锁角后经原生输入打到终局。</summary>
        private static System.Collections.IEnumerator RecordPages()
        {
            var room = _lanGameCheck;
            var screen = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            var end = new WaitForEndOfFrame();
            var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { pointerId = 18 };
            double start = Time.realtimeSinceStartupAsDouble, next = 0, release = 0, finish = 0, attack = 0;
            bool picked = false, locked = false, loaded = false;
            GameObject stick = null;
            RevGame.View.PvpDuelView arena = null;
            try
            {
                while (true)
                {
                    yield return end;
                    try
                    {
                        double now = Time.realtimeSinceStartupAsDouble - start;
                        if (_lanGameCheck != room || now > 55 || Screen.width != screen.width || Screen.height != screen.height)
                        {
                            throw new InvalidOperationException("录制超时、尺寸或房间变化");
                        }
                        if (now < next)
                        {
                            continue;
                        }
                        next = now + .06;
                        screen.ReadPixels(new Rect(0, 0, screen.width, screen.height), 0, 0, false);
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(_pagesDir, $"{(int)(now * 1000):D6}.jpg"), screen.EncodeToJPG(96));
                        if (!picked && now > 1.2)
                        {
                            ClickDuelHudButton(RevUI.Get<DuelSelectPanel>().transform.Find("layout/confirm").gameObject, pointer);
                            picked = true;
                        }
                        if (!locked && now > 2.2)
                        {
                            locked = room.ApplyGuestPreparation(Service, 2, true, false);
                        }
                        if (!loaded && RevUI.Get<DuelLoadingPanel>() != null)
                        {
                            if (release == 0)
                            {
                                release = now + 1.35;
                            }
                            if (now > release)
                            {
                                loaded = room.ApplyGuestPreparation(Service, 2, false, true);
                            }
                        }
                        if (!loaded || !Service.DuelBothReady)
                        {
                            continue;
                        }
                        if (arena == null)
                        {
                            arena = UnityEngine.Object.FindObjectOfType<RevGame.View.PvpDuelView>();
                        }
                        if (arena == null || arena.HudPanel == null)
                        {
                            continue;
                        }
                        if (arena.HudPanel.ResultVisible)
                        {
                            if (finish == 0)
                            {
                                finish = now + 1.65;
                            }
                            if (now >= finish)
                            {
                                _pagesStage = "passed";
                                break;
                            }
                            continue;
                        }
                        var frame = Service.DuelSnapshot;
                        if (frame.Frame < 8 || frame.Result != 0)
                        {
                            continue;
                        }
                        if (stick == null)
                        {
                            stick = arena.HudPanel.MoveStick.gameObject;
                            PressDuelHudButton(stick, pointer, .82f);
                        }
                        if (now >= attack && frame.SecondX - frame.FirstX <= Duel.DuelConfig.ActionRange(true, 1))
                        {
                            ClickDuelHudButton(frame.FirstEnergy >= Duel.DuelConfig.UltimateCost && frame.FirstAction == 0 ?
                                arena.HudPanel.Ultimate.gameObject : arena.HudPanel.Jab.gameObject, pointer);
                            attack = now + .16;
                        }
                    }
                    catch (Exception error)
                    {
                        _pagesError = error.Message;
                        _pagesStage = "failed";
                        break;
                    }
                }
            }
            finally
            {
                if (stick != null)
                {
                    UnityEngine.EventSystems.ExecuteEvents.Execute(stick, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
                }
                UnityEngine.Object.Destroy(screen);
                if (_pagesStage == "running")
                {
                    _pagesStage = "cancelled";
                }
            }
        }
#endif
    }
}
#endif
