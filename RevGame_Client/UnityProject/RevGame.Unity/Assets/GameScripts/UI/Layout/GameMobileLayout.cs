// ============================================================
// GameMobileLayout.cs —— 以预制体的 1920×1080 锚点为基准，将整张面板等比放入设备安全区。
// 同一份布局适用于 PC 窗口、全屏和手机。旧版逐控件重排仍由 Inspector 单独控制。
// ============================================================
using UnityEngine;
using UnityEngine.UI;
using System;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
#endif

namespace RevGame.UI
{
    /// <summary>在本模块中保存或提交游戏移动端布局用到的数据。</summary>
    public sealed class GameMobileLayout : MonoBehaviour
    {
        /// <summary>保存面板名称，供本模块读取。</summary>
        [Tooltip("对应预制体名称，由编辑器装配工具填写；不依赖运行时 Clone 名称。")]
        [SerializeField] private string panelName;
        /// <summary>默认以预制体为唯一布局来源；旧算法只用于主动选择的旧版布局演示。</summary>
        [Tooltip("旧版代码重排（默认关闭）。开启后会覆盖预制体坐标，新建按钮也不会自动加入旧算法。正常界面请使用 RectTransform 锚点与 CanvasScaler 适配。")]
        [SerializeField] private bool useLegacyLayout;
        /// <summary>保存上次尺寸，供本模块读取。</summary>
        private Vector2 _lastSize;
        /// <summary>保存上次安全区，供本模块读取。</summary>
        private Rect _lastSafe;
        /// <summary>跟踪本模块的应用中是否成立。</summary>
        private bool _applying;
        /// <summary>跟踪本模块的棋盘帧是否成立。</summary>
        private bool _boardFrame;
        /// <summary>桌面联机局保留设计框四边的原始坐标，其余场景沿用可用安全空间。</summary>
        private bool _keepDesignEdges;

        /// <summary>棋局切换时立即从装配时记录的位置恢复，避免宽屏偏移叠加。</summary>
        public void KeepBoardDesignEdges(bool enabled)
        {
            if (_keepDesignEdges == enabled)
            {
                return;
            }
            _keepDesignEdges = enabled;
            _lastSize = Vector2.zero;
            ApplyLayout();
        }
        /// <summary>保存帧缩放比例，供本模块读取。</summary>
        private float _frameScale;
        /// <summary>附在拟合内容下的独立全屏底色，也用作原有的点击面。</summary>
        internal const string ViewportVeil = "ViewportVeil";
        /// <summary>宽屏上的左栏节点及其设计坐标。</summary>
        private EdgeNode[] _leftSidebar;
        /// <summary>宽屏上的右栏节点及其设计坐标。</summary>
        private EdgeNode[] _rightSidebar;
        /// <summary>在安全设计框上方有空间时贴向安全区顶部的控件。</summary>
        private EdgeNode[] _topAnchors;
        /// <summary>在安全设计框下方有空间时贴向安全区底部的控件。</summary>
        private EdgeNode[] _bottomAnchors;
        /// <summary>保存完整流血的一组值，由本模块按索引使用。</summary>
        private FullBleedNode[] _fullBleed;
        /// <summary>嵌在安全内容框内的输入面使用的根画布。未设置时沿用正常面板布局。</summary>
        private RectTransform _inputCanvas;
        /// <summary>保存场景局内信息栏的一组值，由本模块按索引使用。</summary>
        private SafeHudNode[] _sceneHud;
        /// <summary>复用的 Canvas 刷新回调，设备尺寸和界面事件共用。</summary>
        private Action _refresh;
        /// <summary>已启用布局的面板才加入共享低频检查。</summary>
        private bool _watching;
        /// <summary>检查当前是否已有棋盘帧。</summary>
        public bool HasBoardFrame => _boardFrame;

        /// <summary>保存控件绑定时的设计位置，换设备或改窗口时从原值重算。</summary>
        private struct EdgeNode
        {
            /// <summary>同一设计框内需要移动的控件。一个控件可同时参与横向和纵向适配。</summary>
            public RectTransform Transform;
            /// <summary>编辑态预制体的原始锚点偏移，单位为设计坐标。</summary>
            public Vector2 DesignPosition;
        }

        /// <summary>在本模块中保存或提交安全区局内信息栏节点用到的数据。</summary>
        private struct SafeHudNode
        {
            /// <summary>本模块场景或预制体中用于变换的节点。</summary>
            public RectTransform Transform;
            /// <summary>保存锚点下限，供本模块读取；保存锚点上限，供本模块读取；保存偏移下限，供本模块读取；保存偏移上限，供本模块读取。</summary>
            public Vector2 AnchorMin, AnchorMax, OffsetMin, OffsetMax;
        }

        /// <summary>全屏画面节点及装载前的图片信息，调整画幅时按源图比例重算。</summary>
        private struct FullBleedNode
        {
            /// <summary>从安全设计框反算整屏边界时要调整的节点。</summary>
            public RectTransform Transform;
            /// <summary>使用 UV 裁切过宽或过高的原图。</summary>
            public RawImage Artwork;
            /// <summary>使用等比外扩来铺满画面的单图 Sprite。</summary>
            public Image SpriteArtwork;
            /// <summary>预制体指定的原始 UV，保留图集或子区域。</summary>
            public Rect SourceUv;
            /// <summary>检测异步切图，避免每帧重写相同 UV。</summary>
            public Texture LastTexture;
            /// <summary>检测剧情等页面的异步 Sprite 切换。</summary>
            public Sprite LastSprite;
        }

        /// <summary>菜单、弹窗和全屏过场共用同一个设计框。指定的背景或遮罩穿过设计框，覆盖整个 UI 层。</summary>
        public static void EnableSafePanel(Transform panel, params string[] fullBleedPaths)
        {
            GameMobileLayout layout = GetLayout(panel);
            layout._boardFrame = true;
            layout._lastSize = Vector2.zero;
            layout._fullBleed = ReadFullBleed(panel, fullBleedPaths);
            layout.ActivateLayout();
        }

        /// <summary>背景等比铺满。装饰边框与翻书画布共用整屏边界，保留完整 UV，文字和按钮仍在安全框。</summary>
        internal static void EnableFramedPanel(Transform panel, string[] artwork, params string[] surfaces)
        {
            GameMobileLayout layout = GetLayout(panel);
            layout._boardFrame = true;
            layout._lastSize = Vector2.zero;
            layout._fullBleed = ReadFullBleed(panel, artwork);
            // 这些节点只参与锚点反算。若再按 Cover 裁图，书角和翻页着色器的触点就会错位。
            int start = layout._fullBleed.Length;
            System.Array.Resize(ref layout._fullBleed, start + surfaces.Length);
            for (int i = 0; i < surfaces.Length; i++)
            {
                layout._fullBleed[start + i].Transform = panel.Find(surfaces[i]) as RectTransform;
            }
            layout.ActivateLayout();
        }

        /// <summary>把全屏底色或点击面转移到子节点。小窗传 false，只保留框外的射线拦截。</summary>
        internal static void SeparateViewportVeil(Transform owner, bool showBackground = true)
        {
            if (owner == null || !owner.TryGetComponent(out Image original) || owner.Find(ViewportVeil) != null)
            {
                return;
            }

            // 主体缩进安全区时底色仍应覆盖整屏，CanvasGroup 与点击监听仍由原节点的层级管理。
            var surface = new GameObject(ViewportVeil, typeof(RectTransform), typeof(Image));
            surface.layer = owner.gameObject.layer;
            var veil = surface.GetComponent<Image>();
            veil.rectTransform.SetParent(owner, false);
            veil.rectTransform.SetAsFirstSibling();
            StretchToParent(veil.rectTransform);
            veil.color = original.color;
            veil.raycastTarget = original.raycastTarget;
            veil.raycastPadding = original.raycastPadding;
            veil.enabled = original.enabled;
            if (!showBackground)
            {
                ClearInputSurface(veil);
            }
            original.enabled = false;
        }

        /// <summary>关闭输入面的颜色输出，保留原射线设置和覆盖范围，透明网格由 Canvas 跳过绘制。</summary>
        internal static void ClearInputSurface(Graphic surface)
        {
            if (surface == null)
            {
                return;
            }
            surface.color = Color.clear;
            surface.canvasRenderer.cullTransparentMesh = true;
        }

        /// <summary>使用 Unity 默认 Image 的白纹理绘制不透明黑底，允许整个矩形同时拦截下层输入。</summary>
        internal static void UseBlackBackdrop(Image image)
        {
            // 清掉旧预制体可能带来的自定义图片和材质。纯色底没有图片宽高比约束。
            image.sprite = null;
            image.overrideSprite = null;
            image.material = null;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.black;
            image.raycastTarget = true;
        }

        /// <summary>让嵌在其它面板内的透明点击面覆盖根画布，跟随窗口变化同步尺寸。</summary>
        internal static void EnableRootCanvasInput(Graphic surface)
        {
            if (surface == null)
            {
                return;
            }
            ClearInputSurface(surface);
            Canvas canvas = surface.GetComponentInParent<Canvas>(true);
            if (canvas == null)
            {
                return;
            }
            GameMobileLayout layout = GetLayout(surface.transform);
            layout._inputCanvas = (RectTransform)canvas.rootCanvas.transform;
            layout.ActivateLayout();
        }

        /// <summary>场景 Canvas 保留全屏，决斗的按钮和状态条分别使用原始锚点映射到安全设计框。</summary>
        public static void EnableSceneHud(Transform canvas, params string[] paths)
        {
            GameMobileLayout layout = GetLayout(canvas);
            layout._lastSize = Vector2.zero;
            layout._sceneHud = new SafeHudNode[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                if (canvas.Find(paths[i]) is RectTransform node)
                {
                    layout._sceneHud[i] = new SafeHudNode
                    {
                        Transform = node, AnchorMin = node.anchorMin, AnchorMax = node.anchorMax,
                        OffsetMin = node.offsetMin, OffsetMax = node.offsetMax
                    };
                }
            }
            layout.ActivateLayout();
        }

        /// <summary>决斗仪表与触点锚定安全区，顶部和底部渐变及结算黑底延伸至完整视口。</summary>
        internal static void EnableDuelHud(RectTransform hud)
        {
            EnableBoardFrame(hud,
                new[] { "MoveStick", "Jump" },
                new[] { "Jab", "Skill", "SkillTwo", "Ultimate" },
                new[]
                {
                    "ClockPlate", "Clock", "Back", "Reconnect", "Banner", "BlackPlate", "WhitePlate",
                    "BlackStone", "WhiteStone", "BlackName", "BlackHealth", "BlackHp", "BlackEnergy", "BlackCombo", "BlackPortraitFrame", "BlackPortrait", "BlackPortraitBadge",
                    "WhiteName", "WhiteHealth", "WhiteHp", "WhiteEnergy", "WhiteCombo", "WhitePortraitFrame", "WhitePortrait", "WhitePortraitBadge"
                },
                new[] { "MoveStick", "Jump", "Jab", "Skill", "SkillTwo", "Ultimate", "KeyboardGuide", "InputFeedback", "FeedbackPlate" },
                "ResultBackdrop", "StageShade");
        }

        /// <summary>将指定背景或引导节点还原为覆盖父画布。</summary>
        public static void StretchToParent(RectTransform root)
        {
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
        }

        /// <summary>读取布局。</summary>
        private static GameMobileLayout GetLayout(Transform panel)
        {
            return panel.TryGetComponent(out GameMobileLayout layout) ? layout : panel.gameObject.AddComponent<GameMobileLayout>();
        }

        /// <summary>使用安全设计框和可选的左右侧栏，沿用只声明横向锚点的调用方式。</summary>
        public static void EnableBoardFrame(Transform panel, string[] leftNodes = null, string[] rightNodes = null, params string[] fullBleedPaths)
        {
            EnableBoardFrame(panel, leftNodes, rightNodes, null, null, fullBleedPaths);
        }

        /// <summary>在安全设计框内保持棋盘比例，把指定控件按各自的边缘移动。可同时指定覆盖全画幅的底图。</summary>
        public static void EnableBoardFrame(Transform panel, string[] leftNodes, string[] rightNodes,
            string[] topNodes, string[] bottomNodes, params string[] fullBleedPaths)
        {
            GameMobileLayout layout = GetLayout(panel);
            layout._boardFrame = true;
            layout._lastSize = Vector2.zero;
            layout._fullBleed = ReadFullBleed(panel, fullBleedPaths);
            layout._topAnchors = ReadEdgeNodes(panel, topNodes);
            layout._bottomAnchors = ReadEdgeNodes(panel, bottomNodes);
            // 装配时只读取一次预制体坐标，后续换设备都从设计原点重算，不累加偏移。
            if (leftNodes != null || rightNodes != null)
            {
                layout._leftSidebar = ReadEdgeNodes(panel, leftNodes);
                layout._rightSidebar = ReadEdgeNodes(panel, rightNodes);
            }
            else if (layout.panelName == "PreparePanel")
            {
                layout._leftSidebar = ReadEdgeNodes(panel, "cards", "hintPlate", "hintText");
                layout._rightSidebar = ReadEdgeNodes(panel, "btnReady", "btnRefresh", "btnEye", "btnSkip");
            }
            else if (layout.panelName == "BattleHudPanel")
            {
                // 让当前和较早的 AB 使用同一份按钮布局。记录基准坐标后，按钮与右栏一起适配安全区。
                if (panel.Find("btnRemovePiece") is RectTransform removePiece)
                {
                    Rect right = GameBattleLayout.Calculate(GameBattleLayout.DesignResolution, new Rect(0f, 0f, 1f, 1f)).Right;
                    removePiece.anchorMin = removePiece.anchorMax = Vector2.zero;
                    removePiece.pivot = Vector2.one * .5f;
                    // 右栏 56% 高度留在信息牌与准备操作之间，移除动作和开战、换牌各有自己的点击空间。
                    removePiece.anchoredPosition = new Vector2(right.center.x, right.yMin + right.height * .56f);
                    removePiece.sizeDelta = new Vector2(224f, 72f);
                }
                layout._leftSidebar = ReadEdgeNodes(panel, "scoreFrame", "assistPlate", "assistText");
                layout._rightSidebar = ReadEdgeNodes(panel, "infoPlate", "btnHome", "btnSettings", "btnRemovePiece");
            }
            layout.ActivateLayout();
        }

        // 记录全屏底图的原始 UV，窗口反复切换时由该值重算裁切。
        private static FullBleedNode[] ReadFullBleed(Transform panel, params string[] paths)
        {
            if (paths.Length == 0)
            {
                return null;
            }
            var nodes = new FullBleedNode[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                var node = panel.Find(paths[i]) as RectTransform;
                RawImage artwork = node == null ? null : node.GetComponent<RawImage>();
                nodes[i] = new FullBleedNode
                {
                    Transform = node, Artwork = artwork, SourceUv = artwork == null ? default : artwork.uvRect,
                    SpriteArtwork = node == null || artwork != null ? null : node.GetComponent<Image>()
                };
            }
            return nodes;
        }

        /// <summary>绑定时读取已存在的控件位置，兼容缺少个别节点的旧预制体。</summary>
        private static EdgeNode[] ReadEdgeNodes(Transform panel, params string[] names)
        {
            if (names == null)
            {
                return null;
            }
            var nodes = new EdgeNode[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (panel.Find(names[i]) is RectTransform node)
                {
                    nodes[i] = new EdgeNode { Transform = node, DesignPosition = node.anchoredPosition };
                }
            }
            return nodes;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>扫描当前画面中接近整屏的深色半透明图层和透明输入面，供弹窗与点击回归对照。</summary>
        internal static object InspectModalBackdrops()
        {
            var screen = new Rect(0f, 0f, UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height);
            var corners = new Vector3[4];
            var darkLayers = new List<string>();
            var inputLayers = new List<string>();
            foreach (Graphic graphic in FindObjectsOfType<Graphic>())
            {
                if (!graphic.isActiveAndEnabled || graphic.canvas == null || graphic.canvas.renderMode == RenderMode.WorldSpace)
                {
                    continue;
                }
                Color tint = graphic.color;
                bool dark = (graphic is Image || graphic is RawImage) && tint.a > 0f && tint.a < 1f &&
                    Mathf.Max(tint.r, Mathf.Max(tint.g, tint.b)) < .35f;
                bool input = graphic.raycastTarget && (tint.a == 0f ||
                    graphic.name.StartsWith("RevUIMask_", StringComparison.Ordinal));
                if (!dark && !input)
                {
                    continue;
                }

                // 卡片自身的深色纸底不算压暗层；只记录投影后覆盖绝大多数画面的控件。
                Rect bounds = ScreenBounds(graphic.rectTransform, corners);
                if (bounds.width < screen.width * .88f || bounds.height < screen.height * .88f)
                {
                    continue;
                }
                string path = graphic.name;
                for (Transform parent = graphic.transform.parent; parent != null; parent = parent.parent)
                {
                    path = parent.name + "/" + path;
                }
                (dark ? darkLayers : inputLayers).Add(path);
            }
            darkLayers.Sort(StringComparer.Ordinal);
            inputLayers.Sort(StringComparer.Ordinal);
            return new Dictionary<string, object>
            {
                ["darkLayers"] = darkLayers,
                ["transparentInputs"] = inputLayers
            };
        }

        /// <summary>读取正在显示的面板设计框和全屏遮罩，验证实际落屏边界。</summary>
        public static object InspectMobilePanels()
        {
            var panels = new Dictionary<string, object>();
            var screen = new Rect(0f, 0f, UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height);
            Rect safe = GameBattleLayout.SafeViewport();
            var safePixels = new Rect(Vector2.Scale(safe.position, screen.size), Vector2.Scale(safe.size, screen.size));
            var corners = new Vector3[4];
            foreach (var panel in FindObjectsOfType<Revolution.RevUIPanel>())
            {
                if (!panel.TryGetComponent(out GameMobileLayout layout) || !layout.HasBoardFrame)
                {
                    continue;
                }
                bool coversScreen = true;
                int covers = 0;
                bool keepsArtworkAspect = true;
                int activeArtworkCount = 0;
                if (layout._fullBleed != null)
                {
                    foreach (FullBleedNode backdrop in layout._fullBleed)
                    {
                        covers++;
                        Rect bounds = backdrop.Transform == null ? Rect.zero : ScreenBounds(backdrop.Transform, corners);
                        coversScreen &= backdrop.Transform != null && Contains(bounds, screen);
                        if (backdrop.Transform != null && backdrop.Transform.gameObject.activeInHierarchy &&
                            TryGetArtworkAspect(backdrop, out float imageAspect))
                        {
                            activeArtworkCount++;
                            keepsArtworkAspect &= bounds.height > 0f && Mathf.Abs(bounds.width / bounds.height / imageAspect - 1f) < .01f;
                        }
                    }
                }
                var rect = (RectTransform)panel.transform;
                Rect frame = ScreenBounds(rect, corners);
                panels[panel.GetType().Name] = new Dictionary<string, object>
                {
                    ["frameInSafeArea"] = Contains(safePixels, frame),
                    ["frameWidth"] = frame.width,
                    ["frameHeight"] = frame.height,
                    ["fullBleedCount"] = covers,
                    ["fullBleedCoversScreen"] = coversScreen,
                    ["activeBackgroundImages"] = activeArtworkCount,
                    ["backgroundImagesKeepAspect"] = keepsArtworkAspect
                };
            }
            foreach (GameMobileLayout layout in FindObjectsOfType<GameMobileLayout>())
            {
                if (layout._sceneHud == null)
                {
                    continue;
                }
                int checkedCount = 0;
                bool inSafeArea = true;
                foreach (SafeHudNode node in layout._sceneHud)
                {
                    if (node.Transform != null && node.Transform.gameObject.activeInHierarchy)
                    {
                        checkedCount++;
                        inSafeArea &= Contains(safePixels, ScreenBounds(node.Transform, corners));
                    }
                }
                panels[layout.name] = new Dictionary<string, object>
                {
                    ["frameInSafeArea"] = inSafeArea,
                    ["controlsChecked"] = checkedCount
                };
            }
            return panels;
        }

        /// <summary>读取实际采样区的宽高比。纯色遮罩和九宫格装饰不计入整图缩放检查。</summary>
        private static bool TryGetArtworkAspect(FullBleedNode backdrop, out float aspect)
        {
            aspect = 0f;
            if (backdrop.Artwork != null && backdrop.Artwork.enabled && backdrop.Artwork.texture != null)
            {
                Texture texture = backdrop.Artwork.texture;
                Rect uv = backdrop.Artwork.uvRect;
                aspect = texture.width * uv.width / (texture.height * uv.height);
            }
            else if (backdrop.SpriteArtwork != null && backdrop.SpriteArtwork.enabled &&
                backdrop.SpriteArtwork.type == Image.Type.Simple)
            {
                Sprite sprite = backdrop.SpriteArtwork.overrideSprite;
                if (sprite != null)
                {
                    // 使用 Unity 的对象比较，纯色遮罩可以持有空 Sprite 序列化引用。
                    aspect = sprite.rect.width / sprite.rect.height;
                }
            }
            return aspect > 0f;
        }

        /// <summary>将屏幕空间画布的矩形转为设备像素范围。</summary>
        internal static Rect ScreenBounds(RectTransform rect, Vector3[] corners)
        {
            rect.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>比较像素范围，容许浮点投影产生的一像素误差。</summary>
        internal static bool Contains(Rect outer, Rect inner)
        {
            const float Tolerance = 1f;
            return outer.xMin <= inner.xMin + Tolerance && outer.xMax >= inner.xMax - Tolerance &&
                outer.yMin <= inner.yMin + Tolerance && outer.yMax >= inner.yMax - Tolerance;
        }

        /// <summary>用实际控件角点、相机投影与设备安全区验收，不用布局公式替代落屏证据。</summary>
        public static object InspectBoardControls(Transform panel, Camera camera, Rect boardWorld, params string[] paths)
        {
            if (!(panel is RectTransform root) || camera == null || !panel.TryGetComponent(out GameMobileLayout layout) || !layout.HasBoardFrame)
            {
                return null;
            }

            const float Tolerance = 1f;
            Vector3 low = camera.WorldToScreenPoint(boardWorld.min);
            Vector3 high = camera.WorldToScreenPoint(boardWorld.max);
            Rect board = Rect.MinMaxRect(low.x + Tolerance, low.y + Tolerance, high.x - Tolerance, high.y - Tolerance);
            var pixels = new Vector2(camera.pixelWidth, camera.pixelHeight);
            Rect safe = GameBattleLayout.SafeViewport();
            Rect safePixels = new Rect(Vector2.Scale(safe.position, pixels), Vector2.Scale(safe.size, pixels));
            var collisions = new List<string>();
            var outside = new List<string>();
            var corners = new Vector3[4];
            int checkedCount = 0;
            foreach (string path in paths)
            {
                if (!(panel.Find(path) is RectTransform control) || !control.gameObject.activeInHierarchy)
                {
                    continue;
                }
                checkedCount++;
                control.GetWorldCorners(corners);
                Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
                Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
                Rect bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                if (board.Overlaps(bounds))
                {
                    collisions.Add(path);
                }
                if (bounds.xMin < safePixels.xMin - Tolerance || bounds.xMax > safePixels.xMax + Tolerance ||
                    bounds.yMin < safePixels.yMin - Tolerance || bounds.yMax > safePixels.yMax + Tolerance)
                {
                    outside.Add(path);
                }
            }
            return new Dictionary<string, object>
            {
                ["designWidth"] = root.rect.width,
                ["designHeight"] = root.rect.height,
                ["controlsChecked"] = checkedCount,
                ["controlOverlaps"] = collisions.ToArray(),
                ["outsideSafeArea"] = outside.ToArray(),
                ["sidebarOffset"] = GameBattleLayout.SidebarOffsets(safe, GameBattleLayout.BoardViewport(pixels)),
                ["mobilePreview"] = UnityEngine.Device.Application.isMobilePlatform
            };
        }
#endif

        /// <summary>设置编辑器生成的面板名并应用当前布局策略。</summary>
        public void Configure(string value)
        {
            panelName = value;
            _lastSize = Vector2.zero;
            ActivateLayout();
        }

        /// <summary>打开或回池重用时按当前画幅重新布局。</summary>
        private void OnEnable()
        {
            _lastSize = Vector2.zero;
            ActivateLayout();
        }

        /// <summary>停用后撤销排队请求，解除共享观察。</summary>
        private void OnDisable()
        {
            if (_watching)
            {
                Revolution.RevUILayoutScheduler.CheckForChanges -= RequestRefresh;
                _watching = false;
            }
            Revolution.RevUILayoutScheduler.CancelRefresh(_refresh);
        }

        /// <summary>Canvas 尺寸变化时合并运行时布局，编辑预览仍现场更新。</summary>
        private void OnRectTransformDimensionsChange()
        {
            if (Application.isPlaying)
            {
                RequestRefresh();
            }
            else
            {
                ApplyLayout();
            }
        }

        /// <summary>注册可用布局并立即应用，初次绑定保持真实按钮和背景可用。</summary>
        private void ActivateLayout()
        {
            if (Application.isPlaying && isActiveAndEnabled && !_watching &&
                (_boardFrame || _sceneHud != null || _inputCanvas != null || useLegacyLayout))
            {
                _refresh ??= ApplyLayout;
                _watching = true;
                Revolution.RevUILayoutScheduler.CheckForChanges += RequestRefresh;
            }
            ApplyLayout();
        }

        /// <summary>窗口通知、转场收尾或迟到的图片由同一个队列检查。</summary>
        private void RequestRefresh()
        {
            if (_watching && !_applying && isActiveAndEnabled)
            {
                Revolution.RevUILayoutScheduler.RequestRefresh(_refresh);
            }
        }
        /// <summary>只在尺寸变化时重排；防止设置子节点尺寸触发递归排版。</summary>
        private void ApplyLayout()
        {
            RectTransform root = transform as RectTransform;
            if (_inputCanvas != null)
            {
                ApplyRootCanvasInput(root);
                return;
            }
            if (_sceneHud != null)
            {
                ApplySceneHud(root);
                return;
            }
            if (_boardFrame)
            {
                ApplyBoardFrame(root);
                return;
            }

            // 不按节点名重新摆放：新增控件、字体行高与手工坐标必须一起来自预制体。
            // 画布等比缩放和预制体锚点仍正常生效；安全区布局需要在预制体中显式设计。
            if (!useLegacyLayout || _applying || root == null || string.IsNullOrEmpty(panelName))
            {
                return;
            }
            Vector2 size = root.rect.size;
            Rect safe = Revolution.RevUILayoutScheduler.GetScreenSafeArea();

            if (size.x < 10f || size.y < 10f || (size == _lastSize && safe == _lastSafe))
            {
                return;
            }
            _applying = true;
            _lastSize = size;
            _lastSafe = safe;

            // 两个战斗面板的预制体已按 1920×1080 无刘海布局保存；在设计分辨率下
            // 直接使用可编辑的预制体坐标，只有设备尺寸/安全区变化时才重新适配。
            if ((panelName == "PreparePanel" || panelName == "BattleHudPanel")
                && Mathf.Abs(size.x - GameBattleLayout.DesignResolution.x) < 0.01f
                && Mathf.Abs(size.y - GameBattleLayout.DesignResolution.y) < 0.01f
                && safe == new Rect(0f, 0f, 1f, 1f))
            {
                _applying = false;
                return;
            }
            float width = size.x;

            if (panelName == "PreparePanel")
            {
                LayoutHand(GameBattleLayout.Calculate(size, safe));
            }
            else

                if (panelName == "BattleHudPanel")
                {
                    LayoutHud(GameBattleLayout.Calculate(size, safe));
                }
                else

                    if (panelName == "HomePanel")
                    {
                        Place("contentPlate", 0.5f, 0.5f, 0, 0, 1140, 800);
                        Place("title", 0.5f, 0.5f, 0, 230, width * 0.85f, 130);
                        Place("subtitle", 0.5f, 0.5f, 0, 100, width * 0.8f, 90);
                        Place("btnPlay", 0.5f, 0.5f, 0, -70, 420, 130);
                        Place("hint", 0.5f, 0.5f, 0, -270, width * 0.75f, 110);
                    }
                    else

                        if (panelName == "LevelSelectPanel")
                        {
                            Place("contentPlate", 0.5f, 0.5f, 0, 0, 1660, 960);
                            Place("title", 0.5f, 0.5f, 0, 345, width * 0.8f, 100);
                            for (int i = 0; i < 6; i++)
                            {
                                float x = (i % 3 - 1) * 400;
                                float y = 130 - i / 3 * 220;
                                Place("chapter" + (i + 1), 0.5f, 0.5f, x, y, 350, 190);
                            }
                            Place("hint", 0.5f, 0.5f, 0, -290, width * 0.8f, 100);
                            Place("btnHome", 0.5f, 0.5f, 0, -385, 340, 100);
                        }
                        else

                            if (panelName == "SettlePanel")
                            {
                                Place("background", 0.5f, 0.5f, 0, 0, 1000, 670);
                                Place("titleText", 0.5f, 0.5f, 0, 160, 800, 100);
                                Place("detailText", 0.5f, 0.5f, 0, 20, 800, 150);
                                Place("btnContinue", 0.5f, 0.5f, 0, -180, 350, 110);
                            }
                            else

                                if (panelName == "RewardPanel")
                                {
                                    Place("background", 0.5f, 0.5f, 0, 0, 1380, 778);
                                    Place("heading", 0.5f, 0.5f, 0, 245, width * 0.85f, 100);
                                    for (int i = 0; i < 3; i++)
                                    {
                                        float cardWidth = 340f;
                                        Place("choice" + i, 0.5f, 0.5f, (i - 1) * (cardWidth + 20), -30, cardWidth, 350);
                                        Place("choice" + i + "/label", 0.5f, 0.5f, 0, -70, cardWidth - 26, 190);
                                    }
                                }

            _applying = false;
        }

        /// <summary>把根画布边界换算成输入面父节点的锚点。坐标稳定时复用已有矩形。</summary>
        private void ApplyRootCanvasInput(RectTransform input)
        {
            if (_applying || input == null || !(input.parent is RectTransform parent) ||
                parent.rect.width <= 0f || parent.rect.height <= 0f)
            {
                return;
            }

            // 父节点可能已经缩入安全框。直接投影画布两角，才能把两侧留白也交给输入层。
            Rect canvasBounds = _inputCanvas.rect;
            Rect parentBounds = parent.rect;
            Vector2 min = (Vector2)parent.InverseTransformPoint(_inputCanvas.TransformPoint(canvasBounds.min)) - parentBounds.min;
            Vector2 max = (Vector2)parent.InverseTransformPoint(_inputCanvas.TransformPoint(canvasBounds.max)) - parentBounds.min;
            var anchorMin = new Vector2(min.x / parentBounds.width, min.y / parentBounds.height);
            var anchorMax = new Vector2(max.x / parentBounds.width, max.y / parentBounds.height);
            if (input.anchorMin == anchorMin && input.anchorMax == anchorMax &&
                input.offsetMin == Vector2.zero && input.offsetMax == Vector2.zero)
            {
                return;
            }

            _applying = true;
            input.anchorMin = anchorMin;
            input.anchorMax = anchorMax;
            input.offsetMin = input.offsetMax = Vector2.zero;
            _applying = false;
        }

        /// <summary>等比缩放棋盘设计框，按安全区边缘重新定位控件。画幅稳定后跳过位置写入。</summary>
        private void ApplyBoardFrame(RectTransform root)
        {
            if (_applying || root == null || !(root.parent is RectTransform parent))
            {
                return;
            }
            Vector2 size = parent.rect.size;
            Rect safe = Revolution.RevUILayoutScheduler.GetScreenSafeArea();
            if (size.x <= 0f || size.y <= 0f)
            {
                return;
            }
            if (size == _lastSize && safe == _lastSafe && Mathf.Approximately(root.localScale.x, _frameScale))
            {
                // 共享低频检查只给有底图的面板比对迟到的图片。布局稳定时跳过坐标写入。
                if (_fullBleed != null && !Revolution.RevUIAnim.IsPlaying(this))
                {
                    FitFullBleedArtwork(size / _frameScale, force: false);
                }
                return;
            }
            // 弹窗转场会暂时改缩放。只在确实要写布局时查询并等待转场，保持动画对根节点的所有权。
            if (Revolution.RevUIAnim.IsPlaying(this))
            {
                return;
            }

            Rect frame = GameBattleLayout.FitBoardViewport(size, safe);
            _applying = true;
            _lastSize = size;
            _lastSafe = safe;
            root.pivot = Vector2.one * .5f;
            _frameScale = Revolution.RevUIViewport.ApplyDesignFrame(root, frame, GameBattleLayout.DesignResolution);
            Vector2 sidebar = _keepDesignEdges ? Vector2.zero : GameBattleLayout.SidebarOffsets(safe, frame);
            Vector2 vertical = _keepDesignEdges ? Vector2.zero : GameBattleLayout.VerticalEdgeOffsets(safe, frame);
            MoveEdgeNodes(_leftSidebar, sidebar.x, vertical: false);
            MoveEdgeNodes(_rightSidebar, sidebar.y, vertical: false);
            MoveEdgeNodes(_bottomAnchors, vertical.x, vertical: true);
            MoveEdgeNodes(_topAnchors, vertical.y, vertical: true);
            if (_fullBleed != null)
            {
                // 从全屏坐标反算设计框内锚点，背景仍覆盖刘海外侧与宽屏留边。
                Vector2 min = new Vector2(-frame.xMin / frame.width, -frame.yMin / frame.height);
                Vector2 max = new Vector2((1f - frame.xMin) / frame.width, (1f - frame.yMin) / frame.height);
                foreach (FullBleedNode backdrop in _fullBleed)
                {
                    if (backdrop.Transform != null)
                    {
                        backdrop.Transform.anchorMin = min;
                        backdrop.Transform.anchorMax = max;
                        backdrop.Transform.offsetMin = backdrop.Transform.offsetMax = Vector2.zero;
                    }
                }
                FitFullBleedArtwork(size / _frameScale, force: true);
            }
            _applying = false;
        }

        /// <summary>全屏底图换画幅或换图片时才根据源比例铺满，位置与图片稳定时跳过写入。</summary>
        private void FitFullBleedArtwork(Vector2 viewport, bool force)
        {
            if (_fullBleed == null)
            {
                return;
            }
            for (int i = 0; i < _fullBleed.Length; i++)
            {
                ref FullBleedNode backdrop = ref _fullBleed[i];
                Texture texture = backdrop.Artwork == null ? null : backdrop.Artwork.texture;
                if (texture != null && (force || texture != backdrop.LastTexture))
                {
                    CropArtwork(backdrop, texture, viewport);
                }
                backdrop.LastTexture = texture;
                Image image = backdrop.SpriteArtwork;
                if (image == null || image.type != Image.Type.Simple)
                {
                    continue;
                }
                Sprite sprite = image.overrideSprite;
                if (sprite == null && backdrop.LastSprite == null)
                {
                    continue;
                }
                if (force || sprite != backdrop.LastSprite)
                {
                    // 静态底色仍铺满原区域。有图的全屏节点按素材铺满，换图后从当前视口重算。
                    RectTransform rect = backdrop.Transform;
                    rect.pivot = Vector2.one * .5f;
                    rect.anchoredPosition = Vector2.zero;
                    image.preserveAspect = sprite != null;
                    rect.sizeDelta = sprite == null ? Vector2.zero
                        : Revolution.RevUIViewport.FitArtworkSize(viewport, sprite.rect.size, Revolution.RevUIArtworkFit.Cover) - viewport;
                    backdrop.LastSprite = sprite;
                }
            }
        }

        /// <summary>图片使用原始 UV 等比裁切，重复旋转时不会在已经裁过的范围上继续裁。</summary>
        private static void CropArtwork(FullBleedNode backdrop, Texture texture, Vector2 viewport)
        {
            Rect uv = backdrop.SourceUv;
            if (uv.width <= 0f || uv.height <= 0f)
            {
                return;
            }
            float aspect = texture.width * uv.width / (texture.height * uv.height);
            backdrop.Artwork.uvRect = Revolution.RevUIViewport.CoverArtworkUv(viewport, aspect, uv);
        }

        /// <summary>应用场景局内信息栏。</summary>
        private void ApplySceneHud(RectTransform root)
        {
            if (_applying || root == null)
            {
                return;
            }
            Vector2 size = root.rect.size;
            Rect safe = Revolution.RevUILayoutScheduler.GetScreenSafeArea();
            if (size.x <= 0f || size.y <= 0f || (size == _lastSize && safe == _lastSafe))
            {
                return;
            }

            Rect frame = GameBattleLayout.FitBoardViewport(size, safe);
            float scale = frame.height * size.y / GameBattleLayout.DesignResolution.y;
            _applying = true;
            _lastSize = size;
            _lastSafe = safe;
            foreach (SafeHudNode node in _sceneHud)
            {
                if (node.Transform == null)
                {
                    continue;
                }
                node.Transform.anchorMin = frame.position + Vector2.Scale(node.AnchorMin, frame.size);
                node.Transform.anchorMax = frame.position + Vector2.Scale(node.AnchorMax, frame.size);
                node.Transform.offsetMin = node.OffsetMin * scale;
                node.Transform.offsetMax = node.OffsetMax * scale;
            }
            _applying = false;
        }

        /// <summary>只改指定轴，角落控件可以同时应用两个安全区偏移。位置始终由设计预设加本次偏移得出。</summary>
        private static void MoveEdgeNodes(EdgeNode[] nodes, float offset, bool vertical)
        {
            if (nodes == null)
            {
                return;
            }
            foreach (EdgeNode node in nodes)
            {
                if (node.Transform != null)
                {
                    Vector2 position = node.Transform.anchoredPosition;
                    if (vertical)
                    {
                        position.y = node.DesignPosition.y + offset;
                    }
                    else
                    {
                        position.x = node.DesignPosition.x + offset;
                    }
                    node.Transform.anchoredPosition = position;
                }
            }
        }
        /// <summary>执行布局手牌，处理本次本模块操作。</summary>
        private void LayoutHand(GameBattleLayout.Regions areas)
        {
            Transform row = transform.Find("cards");

            if (row != null)
            {
                // 自己计算每个槽位，避免 HorizontalLayoutGroup 在横屏侧栏里又把牌挤回一行。
                HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();

                if (layout != null)
                {
                    layout.enabled = false;
                }
                Rect hand = GameBattleLayout.InRegion(areas.Left, 0.50f, 1f, 0.65f);
                PlaceAbsolute("cards", hand);
                for (int i = 0; i < row.childCount; i++)
                {
                    Rect card = GameBattleLayout.HandCard(hand, areas.Safe.height, i);
                    // HandCard 返回面板坐标，子节点却以 cards 左下角为原点，因此减去手牌区域起点。
                    // 每次从区域重新计算，不能在上一次位置上追加间距，否则缩放窗口后两列会不断向外漂。
                    Vector2 center = card.center - hand.position;
                    Place("cards/" + row.GetChild(i).name, 0f, 0f, center.x, center.y, card.width, card.height);
                }
            }

            InRegion("hintText", areas.Left, 0.92f, 0.94f, 0.12f);
            InRegion("hintPlate", areas.Left, 0.92f, 1f, 0.15f);
            InRegion("btnReady", areas.Right, 0.06f, 0.94f, 0.10f);
            InRegion("btnRefresh", areas.Right, 0.18f, 0.94f, 0.10f);
            InRegion("btnEye", areas.Right, 0.30f, 0.88f, 0.095f);
            InRegion("btnSkip", areas.Right, 0.42f, 0.88f, 0.095f);
        }
        /// <summary>执行布局局内信息栏，处理本次本模块操作。</summary>
        private void LayoutHud(GameBattleLayout.Regions areas)
        {
            Rect header = areas.Header;
            InRegion("roundText", header, 0.66f, 0.94f, 0.52f);
            InRegion("btnHome", areas.Right, 0.95f, 0.94f, 0.08f);
            // 加成文字和主将血条现在以信息牌为父级，重排时随牌整体移动。
            InRegion("infoPlate", areas.Right, 0.78f, 1f, 0.22f);
            InRegion("assistText", areas.Left, 0.065f, 0.94f, 0.10f);
            InRegion("assistPlate", areas.Left, 0.065f, 1f, 0.125f);
            // 计分板只在战斗/结算显示；准备阶段左栏留给六张手牌。统一坐标避免挤进棋盘。
            Place("scoreFrame", 0f, 0f, areas.Left.center.x, areas.Left.yMin + areas.Left.height * .51f, 330f, 310f);
        }
        /// <summary>把入区域操作交给 PlaceAbsolute，复用本模块的原有处理。</summary>
        private void InRegion(string path, Rect area, float y, float width, float height)
        {
            PlaceAbsolute(path, GameBattleLayout.InRegion(area, y, width, height));
        }
        /// <summary>每次由原始区域计算绝对位置，不在上次位置上继续加偏移，反复缩放不会越移越远。</summary>
        private void PlaceAbsolute(string path, Rect area)
        {
            Place(path, 0f, 0f, area.center.x, area.center.y, area.width, area.height);
            Transform node = transform.Find(path);
            Text text = node == null ? null : node.GetComponent<Text>();

            if (text != null)
            {
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 14;
                text.resizeTextMaxSize = text.fontSize;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Truncate;
            }
        }

        /// <summary>统一设置锚点和中心坐标；不改字体/美术引用，换屏幕后仍可复用同一预制体。</summary>
        private void Place(string path, float ax, float ay, float x, float y, float width, float height)
        {
            RectTransform rect = transform.Find(path) as RectTransform;

            if (rect == null)
            {
                return;
            }
            rect.anchorMin = rect.anchorMax = new Vector2(ax, ay);
            rect.pivot = Vector2.one * 0.5f;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
