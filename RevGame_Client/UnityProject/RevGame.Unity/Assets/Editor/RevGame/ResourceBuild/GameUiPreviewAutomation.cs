// ============================================================
// GameUiPreviewAutomation.cs —— 编辑态 UI 预制体离屏截图（新手先读这段）
//
// 用途：在“预览场景”（EditorSceneManager.NewPreviewScene，不出现在层级面板、不改用户打开的场景）里
// 实例化一个 UI 预制体，用独立相机渲染到 1920×1080 的 RenderTexture 再存 PNG。
// 得到的画面就是编辑器里看到的样子，用来确认/验证“预制体显示成白块”这类编辑态问题，不靠人眼猜。
// 只读：不保存预制体，结束时关闭预览场景并销毁临时对象。
// ============================================================
using System;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RevGame.Editor
{
    public static class GameUiPreviewAutomation
    {
        /// <summary>暂存本次宽屏预览前的尺寸选项，跨 Play 域重载后仍能恢复。</summary>
        private const string PreviousView = "RevGame.UI.WidePreview.Previous";

        /// <summary>在真实 Game View 验证宽屏边界；重复准备时保留首次进入前的设置。</summary>
        [RevAutomationAction("game.ui.wide-preview", Environment = "edit", Keys = new string[0], Description = "临时切换 Game View 到 2640×1200，退出后调用 game.ui.wide-restore")]
        public static object WidePreview(RevAutomationRequest request)
        {
            return ChangeWideView(false);
        }

        /// <summary>退出预览并恢复此前的 Game View 选项，不改项目分辨率。</summary>
        [RevAutomationAction("game.ui.wide-restore", Environment = "edit", Keys = new string[0], Description = "恢复宽屏预览前的 Game View")]
        public static object WideRestore(RevAutomationRequest request)
        {
            return ChangeWideView(true);
        }

        /// <summary>按原选项索引恢复，避免把自由比例窗口固化成像素尺寸。模拟器有自己的安全区，保持原样。</summary>
        private static object ChangeWideView(bool restore)
        {
            if (PlayModeWindow.GetViewType() != PlayModeWindow.PlayModeViewTypes.GameView)
            {
                throw new InvalidOperationException("宽屏预览只支持 Game View");
            }
            var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.PlayModeView", true);
            var getter = type.GetMethod("GetMainPlayModeView", System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var view = getter?.Invoke(null, null) as EditorWindow;
            var index = view?.GetType().GetProperty("selectedSizeIndex", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (index == null || !index.CanWrite)
            {
                throw new InvalidOperationException("当前版本无法恢复 Game View 尺寸");
            }
            int previous = SessionState.GetInt(PreviousView, -1);
            if (restore && previous >= 0)
            {
                index.SetValue(view, previous);
                SessionState.EraseInt(PreviousView);
                view.Repaint();
            }
            else if (!restore && previous < 0)
            {
                SessionState.SetInt(PreviousView, (int)index.GetValue(view));
                try
                {
                    PlayModeWindow.SetCustomRenderingResolution(2640, 1200, "RevGame Wide");
                }
                catch
                {
                    ChangeWideView(true);
                    throw;
                }
            }
            PlayModeWindow.GetRenderingResolution(out uint width, out uint height);
            return new RevAutomationActions.RevAutomationText($"{width}x{height}");
        }

        [Serializable] private sealed class Args
        {
            public string prefab;
            public string output;
            public bool plain;
            // 棋盘用 challenge 或 scoring，局域网用 go 或 duel 显示对应示例行，留空看初始布局。
            public string boardState;
            /// <summary>仅大厅预览使用，展示额外的网页入口和未读示例。</summary>
            public bool lobbyExtras;
            /// <summary>在静态大厅上预览退出确认，不调用退出服务。</summary>
            public bool quit;
            /// <summary>选关离屏预览时展示两章通关、第三章可玩及其余章节锁定。</summary>
            public bool chapterProgress;
            /// <summary>选填一至六章，在选关预览上展示对应的确认弹窗。</summary>
            public int entryChapter;
            /// <summary>示例回合，零表示无存档，负一表示损坏。</summary>
            public int entryRound;
        }
        [Serializable] private sealed class Result
        {
            public string output;
            public int width, height;
        }

        private static Type PreviewType => Type.GetType("RevGame.Editor.GameUiPrefabPreview, Assembly-CSharp-Editor", true);

        [RevAutomationAction("game.ui.prefab-preview-state", Environment = "edit", Keys = new string[0], Description = "查询 Prefab Mode 的临时 UI 预览和场景脏标记")]
        public static object InspectPrefabPreview(RevAutomationRequest request)
        {
            return PreviewType.GetMethod("InspectStage").Invoke(null, null);
        }

        [RevAutomationAction("game.ui.prefab-audit", Environment = "edit", Keys = new string[0], Description = "扫描 Assets 下全部 UI 预制体的空白占位和实际贴图绑定")]
        public static object AuditPrefabs(RevAutomationRequest request)
        {
            return PreviewType.GetMethod("Audit").Invoke(null, null);
        }

        /// <summary>离屏预览保留设计分辨率。局域网可用 boardState 选择围棋或决斗示例，不启动联机。</summary>
        [RevAutomationAction("game.ui.preview-capture", Environment = "edit", Keys = new[] { "prefab", "output", "plain", "boardState", "lobbyExtras", "quit", "chapterProgress", "entryChapter", "entryRound" }, Description = "离屏渲染 UI 预制体；plain=true 看原图，boardState 可选 challenge 或 scoring，lobbyExtras=true 看网页入口和未读点，chapterProgress=true 看部分通关，entryChapter=1 和 entryRound=0 看入场确认")]
        public static object Capture(RevAutomationRequest request)
        {
            Args args = JsonUtility.FromJson<Args>(request.payloadJson);
            // 大厅使用离屏副本执行运行时布局。保留 plain 原始预制体视图，不在 Prefab Stage 修改对象。
            Action<GameObject> prepare = null;
            if (!args.plain && args.prefab == "Assets/GameRes/UI/Panel/HomePanel.prefab")
            {
                prepare = home => PreviewType.GetMethod("PrepareHome").Invoke(null, new object[] { home, args.lobbyExtras, args.quit });
            }
            else if (!args.plain && args.boardState == "reading" &&
                (args.prefab == "Assets/GameRes/UI/Panel/YayaMemories/YayaMemoryBookPanel.prefab" ||
                args.prefab == "Assets/GameRes/UI/Panel/ProjectOpenSource/ProjectOpenSourcePanel.prefab"))
            {
                // 只有明确查看阅读页时才隐藏封面，默认预览保持原状。
                prepare = book => PreviewType.GetMethod("PrepareReadingPage").Invoke(null, new object[] { book });
            }
            else if (!args.plain && (args.prefab == "Assets/GameRes/UI/Panel/PreparePanel.prefab" ||
                args.prefab == "Assets/GameRes/UI/Panel/Endless/EndlessHudPanel.prefab"))
            {
                // 原始预制体仍可通过 plain 查看，默认呈现实际分段后的底图。
                prepare = root => PreviewType.GetMethod("PrepareBattleButtons").Invoke(null, new object[] { root });
            }
            else if (!args.plain && args.prefab == GameResourceBuild.ChapterSelectPrefab)
            {
                prepare = levels => PreviewType.GetMethod("PrepareChapters").Invoke(null, new object[] { levels, args.chapterProgress, args.entryChapter, args.entryRound });
            }
            else if (!args.plain && args.prefab == "Assets/GameRes/UI/Panel/Pvp/Menu/PvpEntryPanel.prefab")
            {
                string method = args.boardState == "tutorial" ? "PrepareTutorialChoice" : "PreparePvpEntry";
                prepare = entry => PreviewType.GetMethod(method).Invoke(null, new object[] { entry });
            }
            else if (!args.plain && (args.prefab == "Assets/GameRes/UI/Panel/Pvp/DuelPrep/DuelSelectPanel.prefab" ||
                args.prefab == "Assets/GameRes/UI/Panel/Pvp/DuelPrep/DuelLoadingPanel.prefab"))
            {
                // 与选角面板绑定时相同，离屏副本不接收房间状态。
                prepare = select => PreviewType.GetMethod("PrepareDuelFrames").Invoke(null, new object[] { select });
            }
            else if (!args.plain && args.prefab == "Assets/GameRes/UI/Panel/Pvp/Menu/PvpLanPanel.prefab")
            {
                prepare = lan => PreviewType.GetMethod("PrepareLan").Invoke(null, new object[] { lan, args.boardState });
            }
            else if (!args.plain && args.prefab == "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab" && args.boardState == "chat")
            {
                prepare = board => PreviewType.GetMethod("PrepareChatFrames").Invoke(null, new object[] { board });
            }
            else if (!args.plain && args.prefab == "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab" &&
                (args.boardState == "challenge" || args.boardState == "scoring" || args.boardState == "invite"))
            {
                // 两种状态互斥。这里不启动对局，也不修改真实房间的挑战资格或数子结果。
                prepare = board =>
                {
                    bool scoring = args.boardState == "scoring";
                    PreviewType.GetMethod("PrepareBoardButtons").Invoke(null, new object[] { board, args.boardState == "invite" });
                    board.transform.Find("controls/DuelChallenge").gameObject.SetActive(args.boardState == "challenge");
                    board.transform.Find("scoring").gameObject.SetActive(scoring);
                };
            }
            else if (!args.plain && args.prefab == "Assets/GameRes/UI/Panel/RewardPanel.prefab")
            {
                // 新奖励袋必须在未连接的临时副本上重排原按钮。stone 和 receipt 分别预览长文案和开袋。
                prepare = root => PreviewType.GetMethod("PrepareRewardBags").Invoke(null, new object[] { root, args.boardState });
            }
            return CapturePrefab(args.prefab, args.output, 1920, 1080, args.plain, prepare);
        }

        /// <summary>复用隔离相机和画布。专用配方只能在预览副本上摆放示例状态，结束后关闭临时场景。</summary>
        internal static object CapturePrefab(string path, string output, int width, int height, bool plain, Action<GameObject> prepare)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                throw new InvalidOperationException("预制体不存在：" + path);
            }
            Scene scene = EditorSceneManager.NewPreviewScene();
            var texture = new RenderTexture(width, height, 24);
            RenderTexture previous = RenderTexture.active;
            Texture2D pixels = null;
            try
            {
                var cameraObject = new GameObject("预览相机", typeof(Camera));
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                Camera camera = cameraObject.GetComponent<Camera>();
                camera.scene = scene;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.13f, .2f, .3f);
                camera.targetTexture = texture;
                var canvasObject = new GameObject("预览画布", typeof(RectTransform), typeof(Canvas));
                SceneManager.MoveGameObjectToScene(canvasObject, scene);
                Canvas canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 10;
                // 选关的悬停框会把图片挂到等大裁切节点下。离屏实例使用与运行时相同的普通克隆，
                // 避免编辑器禁止调整已连接预制体的子层级。其他面板仍按原路径保留预制体连接。
                GameObject instance;
                if (!plain && (path == GameResourceBuild.ChapterSelectPrefab || path == "Assets/GameRes/UI/Panel/RewardPanel.prefab"))
                {
                    instance = UnityEngine.Object.Instantiate(prefab, canvasObject.transform, false);
                }
                else
                {
                    instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                    instance.transform.SetParent(canvasObject.transform, false);
                }
                using IDisposable preview = plain ? null : (IDisposable)PreviewType.GetMethod("Attach").Invoke(null, new object[] { path, instance });
                var rect = instance.transform as RectTransform;
                if (rect != null)
                {
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                }
                if (prepare != null)
                {
                    Canvas.ForceUpdateCanvases();
                    prepare(instance);
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = texture;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllBytes(output, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                if (pixels != null)
                {
                    UnityEngine.Object.DestroyImmediate(pixels);
                }
                EditorSceneManager.ClosePreviewScene(scene);
                UnityEngine.Object.DestroyImmediate(texture);
            }
            return new Result { output = output, width = width, height = height };
        }
    }
}
