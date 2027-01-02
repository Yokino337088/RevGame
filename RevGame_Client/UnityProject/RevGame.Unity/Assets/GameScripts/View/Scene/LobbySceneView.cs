// StartScene直接摆放的小屋与鸦鸦，HomePanel仅保留交互。资源通过Rev门面按场景寿命租用，不初始化第二份框架。
using System;
using System.Collections.Generic;
using RevGame.Endless;
using RevGame.Pvp;
using RevGame.UI;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>大厅场景画面所有者；背景MeshRenderer和角色SpriteRenderer/Animator均为场景对象，无Canvas或Image。</summary>
    [ExecuteAlways]
    public sealed class LobbySceneView : MonoBehaviour
    {
        /// <summary>StartScene固定相机和画面节点，由Editor配方绑定；显示位置在原画圆台上。</summary>
        [SerializeField] private Camera lobbyCamera;
        /// <summary>保存小屋渲染器，供场景表现读取。</summary>
        [SerializeField] private MeshRenderer cottageRenderer;
        /// <summary>保存鸦鸦渲染器，供场景表现读取。</summary>
        [SerializeField] private SpriteRenderer yayaRenderer;
        /// <summary>保存鸦鸦 Animator，供场景表现读取。</summary>
        [SerializeField] private Animator yayaAnimator;
        /// <summary>独立的人工位移节点；相机适配只移动其子Sprite，保留用户用移动工具调整的Transform。</summary>
        [SerializeField] private Transform yayaPlacement;
#if UNITY_EDITOR
        /// <summary>只供编辑态构图预览，由配方设置；正式Play由Rev资源句柄替换，不初始化框架或改剧情。</summary>
        [HideInInspector][SerializeField] private Material editorBackdrop;
        /// <summary>保存编辑器立绘，供场景表现读取。</summary>
        [HideInInspector][SerializeField] private Sprite editorPortrait;
#endif
        /// <summary>原画中的脚底锚点，范围0～1，左下角为原点。属于美术构图而非玩法数值。</summary>
        [Header("看板娘构图（可在运行时调整）")]
        [InspectorName("脚底原画锚点")][SerializeField] private Vector2 yayaFootAnchor = new Vector2(.255f, .195f);
        /// <summary>人物全身高度，单位为场景世界单位；与相机半高6搭配，默认帽顶完整可见。</summary>
        [InspectorName("人物高度")][Range(1f, 12f)][SerializeField] private float yayaHeight = 9.2f;
        /// <summary>缓存构图输入。Inspector改变后下一次布局刷新，不每帧重新求Sprite边界。</summary>
        private Vector2 _lastFootAnchor;
        /// <summary>保存上次高度，供场景表现读取。</summary>
        private float _lastHeight;
        /// <summary>本场景加载的材质和正式控制器，销毁前先停止使用，再成对Release。</summary>
        private RevResHandle _materialHandle, _controllerHandle;
        /// <summary>待机图集独立租约，不能归还故事表情图集；离场Dispose。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _atlas;
        /// <summary>加载版本与生命周期，迟到结果不提交到已经销毁的场景。</summary>
        private int _generation;
        /// <summary>Released表示对象销毁，Preparing合并重复进入请求；普通菜单切换不重开资源加载。</summary>
        private bool _released, _preparing;
        /// <summary>仅在视口变化时重新摆放场景对象，普通动画帧不改背景Transform。</summary>
        private Vector2Int _pixels;
        /// <summary>同样的像素尺寸也可能替换安全区，构图要跟随大厅控件一起刷新。</summary>
        private Rect _lastSafeArea;
        /// <summary>上次确认已完全遮住大厅的面板。页面停留期间直接复查这一项，避免重复搜索。</summary>
        private RevUIPanel _coveringPanel;
        /// <summary>已确认被不透明弹层盖住的大厅。只在遮挡关系变化时改一次透明度。</summary>
        private HomePanel _hiddenMenu;
        /// <summary>材质、图集和首帧都可画后为true，过场据此等待。</summary>
        public bool Ready
        {
            get;
            private set;
        }
        /// <summary>从编辑态进入Play先撤静帧预览，实际资源可画之前不能拿编辑器直读图片冒充冷AB已就绪。</summary>
        private void OnEnable()
        {
            if (!Application.isPlaying)
            {
                return;
            }
            if (cottageRenderer != null)
            {
                cottageRenderer.enabled = false;
                cottageRenderer.sharedMaterial = null;
            }
            if (yayaRenderer != null)
            {
                yayaRenderer.enabled = false;
                yayaRenderer.sprite = null;
            }
#if UNITY_EDITOR
            // 只清本次Play实例的编辑预览引用，退出Play由Unity恢复保存的场景字段；不写资产。
            editorBackdrop = null;
            editorPortrait = null;
#endif
        }
        /// <summary>等待大厅材质、图集和动画控制器可画。全屏菜单切换共用同一次场景租约。</summary>
        public async RevTask PrepareAsync()
        {
            // 快速切大厅/选关时共用本次在途加载，不重新Load或丢失原句柄，避免多租约泄漏。
            if (_preparing)
            {
                while (_preparing && !_released)
                {
                    await RevTask.Yield();
                }
                if (!Ready)
                {
                    throw new InvalidOperationException("大厅场景加载失败或已经退出");
                }
                RefreshVisibility();
                return;
            }
            if (Ready)
            {
                RefreshVisibility();
                return;
            }
            if (lobbyCamera == null || cottageRenderer == null || yayaRenderer == null || yayaAnimator == null)
            {
                throw new InvalidOperationException("StartScene大厅场景节点未装配");
            }
            int generation = ++_generation;
            _preparing = true;
            try
            {
                // Unity 场景视图可能先于大厅域激活，它自己持有并成对归还这两份资源。
                _materialHandle = RevResManager.LoadAsync("Material/Lobby", "MagicCottageMaterial", typeof(Material), null, RevResGroup.Scene, lifetime: RevResLifetime.Manual);
                _controllerHandle = RevResManager.LoadAsync("Characters/Yaya", "YayaIdle24Controller", typeof(RuntimeAnimatorController), null, RevResGroup.Scene, lifetime: RevResLifetime.Manual);
                _atlas = RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas("YayaIdle24");
                await _atlas.WaitReadyAsync();
                while (!_released && generation == _generation && (_materialHandle.IsLoading || _controllerHandle.IsLoading))
                {
                    await RevTask.Yield();
                }
                if (_released || generation != _generation)
                {
                    return;
                }
                Material material = _materialHandle.Content as Material;
                RuntimeAnimatorController controller = _controllerHandle.Content as RuntimeAnimatorController;
                if (material == null || controller == null || material.shader.name != "RevGame/Background/LobbyMagicCottage")
                {
                    throw new InvalidOperationException("大厅小屋/动画加载失败：" + _materialHandle.ErrorReason + " / " + _controllerHandle.ErrorReason);
                }
                cottageRenderer.sharedMaterial = material;
                yayaAnimator.runtimeAnimatorController = controller;
                yayaAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
                yayaAnimator.enabled = true;
                // 刚装入控制器时，重新建立 SpriteRenderer 的动画绑定，再采样待机首帧。
                yayaAnimator.Rebind();
                yayaAnimator.Play(0, 0, 0);
                yayaAnimator.Update(0);
                // 图集注册与 Animator 求值不一定在同一个 Unity 更新阶段。
                float spriteDeadline = Time.realtimeSinceStartup + 2f;
                while (!_released && generation == _generation &&
                    (yayaRenderer.sprite == null || yayaRenderer.sprite.texture == null) &&
                    Time.realtimeSinceStartup < spriteDeadline)
                {
                    await RevTask.Yield();
                }
                if (_released || generation != _generation)
                {
                    return;
                }
                if (yayaRenderer.sprite == null || yayaRenderer.sprite.texture == null)
                {
                    throw new InvalidOperationException("鸦鸦大厅待机没有可画Sprite");
                }
                Ready = true;
                _pixels = Vector2Int.zero;
                RefreshVisibility();
                FitCamera();
            }
            catch
            {
                // 某个依赖失败时归还本次已成功的引用；下一次重试不能叠加旧资源句柄。
                ReleaseResources();
                throw;
            }
            finally
            {
                _preparing = false;
            }
        }
        /// <summary>相机剔除前同步场景与大厅控件。全屏页入场结束才停绘，退场第一帧就归还。</summary>
        internal void RefreshVisibility()
        {
            if (!Ready)
            {
                return;
            }
            if (CoversLobby(_coveringPanel))
            {
                // 同一全屏页面落稳后，不再逐帧查菜单、读三个原生组件或重复写透明度。
                return;
            }
            _coveringPanel = FindCoveringPanel();
            bool visible = _coveringPanel == null;
            if (visible)
            {
                RestoreMenu();
            }
            else if (_hiddenMenu == null && _coveringPanel.Layer == RevUILayer.Popup)
            {
                HomePanel menu = RevUI.Get<HomePanel>();
                if (menu != null && menu.SuspendCoveredInk())
                {
                    _hiddenMenu = menu;
                }
            }
            if (cottageRenderer.enabled != visible)
            {
                cottageRenderer.enabled = visible;
            }
            if (yayaRenderer.enabled != visible)
            {
                yayaRenderer.enabled = visible;
            }
            if (yayaAnimator.enabled != visible)
            {
                yayaAnimator.enabled = visible;
            }
        }

        /// <summary>场景释放和遮挡撤销共用同一路径。面板已自行回池时允许重复归还。</summary>
        private void RestoreMenu()
        {
            if (_hiddenMenu != null)
            {
                _hiddenMenu.ResumeCoveredInk();
                _hiddenMenu = null;
            }
        }

        /// <summary>普通大厅先看图层栈，省掉每帧拼面板路径。多层叠放时保留原来的完整遮挡检查。</summary>
        internal static RevUIPanel FindCoveringPanel()
        {
            if (RevUI.TopOf(RevUILayer.Normal) is HomePanel home && home.IsOpened &&
                RevUI.TopOf(RevUILayer.Top) == null && RevUI.TopOf(RevUILayer.Popup) == null)
            {
                return null;
            }
            RevUIPanel panel = RevUI.Get<LevelSelectPanel>();
            if (CoversLobby(panel))
            {
                return panel;
            }
            panel = RevUI.Get<LoadingPanel>();
            if (CoversLobby(panel))
            {
                return panel;
            }
            if (RevUI.TopOf(RevUILayer.Popup) == null)
            {
                return null;
            }
            // 全屏页上还可能有透明提示。查已打开的全屏页，避免只看最上层提示而重新绘制大厅。
            return OpenCover<EndlessEntryPanel>() ?? OpenCover<PvpEntryPanel>() ?? OpenCover<PvpServerPanel>() ??
                OpenCover<PvpLanPanel>() ?? OpenCover<PvpAgentSettingsPanel>() ?? OpenCover<ProjectOpenSourcePanel>() ??
                OpenCover<YayaMemoryBookPanel>();
        }

        /// <summary>仅从框架已发布的实例中选取实际完成开窗的全屏页。</summary>
        private static RevUIPanel OpenCover<TPanel>() where TPanel : RevUIPanel
        {
            TPanel panel = RevUI.Get<TPanel>();
            return CoversLobby(panel) ? panel : null;
        }

        /// <summary>等入场和首屏提交完成再隐藏，开始退场就恢复，避免淡入淡出过程中露出空背景。</summary>
        private static bool CoversLobby(RevUIPanel panel)
        {
            return panel != null && panel.IsOpened && panel.isActiveAndEnabled &&
                (panel is not LoadingPanel loading || loading.IsOpaque);
        }

        /// <summary>取立绘旁的实际投影坐标，兼容大厅镜头与角色站位调整。</summary>
        public bool TryGetYayaSpeechPoint(out Vector2 point)
        {
            point = default;
            if (!Ready || lobbyCamera == null || yayaRenderer == null || !yayaRenderer.enabled)
            {
                return false;
            }
            Bounds bounds = yayaRenderer.bounds;
            point = lobbyCamera.WorldToScreenPoint(new Vector3(bounds.center.x + bounds.size.x * .39f,
                bounds.max.y - bounds.size.y * .19f, bounds.center.z));
            return true;
        }

        /// <summary>只在动态背景开关变化时覆盖大厅环境时钟，保留其它材质参数和角色待机。</summary>
        private MaterialPropertyBlock _motionBlock;
        /// <summary>记录上一次已提交的环境开关。</summary>
        private bool? _motionEnabled;

        /// <summary>可见时才计算原画和角色布局。隐藏期间改分辨率，恢复的第一帧按最新视口定位。</summary>
        public void FitCamera()
        {
            if ((Application.isPlaying && (!Ready || _coveringPanel != null || !cottageRenderer.enabled)) ||
                lobbyCamera == null || cottageRenderer.sharedMaterial == null || yayaRenderer.sprite == null)
            {
                return;
            }
            bool moving = RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Background);
            if (Application.isPlaying && _motionEnabled != moving)
            {
                _motionBlock ??= new MaterialPropertyBlock();
                cottageRenderer.GetPropertyBlock(_motionBlock);
                _motionBlock.SetFloat("_StaticBackdrop", moving ? 0f : 1f);
                cottageRenderer.SetPropertyBlock(_motionBlock);
                _motionEnabled = moving;
            }
            var pixels = new Vector2Int(lobbyCamera.pixelWidth, lobbyCamera.pixelHeight);
            Rect safeArea = GameBattleLayout.SafeViewport();
            if (pixels.x == 0 || pixels.y == 0 ||
                (_pixels == pixels && _lastSafeArea == safeArea && _lastFootAnchor == yayaFootAnchor && _lastHeight == yayaHeight))
            {
                return;
            }
            _pixels = pixels;
            _lastSafeArea = safeArea;
            _lastFootAnchor = yayaFootAnchor;
            _lastHeight = yayaHeight;
            lobbyCamera.orthographic = true;
            lobbyCamera.orthographicSize = 6f;
            lobbyCamera.transform.position = new Vector3(0, 0, -10);
            Texture texture = cottageRenderer.sharedMaterial.GetTexture("_ChapterTex");
            const float cameraHeight = 12f;
            Vector2 cover = RevUIViewport.FitArtworkSize(new Vector2(cameraHeight * lobbyCamera.aspect, cameraHeight),
                new Vector2(texture.width, texture.height), RevUIArtworkFit.Cover);
            cottageRenderer.transform.localScale = new Vector3(cover.x, cover.y, 1f);
            cottageRenderer.transform.position = new Vector3(0, 0, 5);
            FitYaya(cover.x, cover.y, GameLobbyLayout.PortraitViewport(pixels, safeArea));
        }

        /// <summary>保持美术的脚底锚点和人工位移，再把相机里的完整立绘限制到左栏。</summary>
        private void FitYaya(float artworkWidth, float artworkHeight, Rect viewport)
        {
            Vector2 low = lobbyCamera.ViewportToWorldPoint(new Vector3(viewport.xMin, viewport.yMin, 10f));
            Vector2 high = lobbyCamera.ViewportToWorldPoint(new Vector3(viewport.xMax, viewport.yMax, 10f));
            Transform sprite = yayaRenderer.transform;
            Transform placement = sprite.parent;
            Bounds bounds = yayaRenderer.sprite.bounds;
            Vector3 parentScale = placement.lossyScale;
            var unscaledWorld = new Vector2(bounds.size.x * Mathf.Abs(parentScale.x), bounds.size.y * Mathf.Abs(parentScale.y));
            float scale = Mathf.Min(yayaHeight / bounds.size.y, (high.x - low.x) / unscaledWorld.x);
            scale = Mathf.Min(scale, (high.y - low.y) / unscaledWorld.y);
            sprite.localScale = Vector3.one * scale;

            // 左栏在窄屏先给下方入口留空间。只校正子节点，Inspector 的站位输入留在父节点。
            Vector2 half = unscaledWorld * (scale * .5f);
            Vector3 center = placement.TransformPoint(artworkWidth * (yayaFootAnchor.x - .5f),
                artworkHeight * (yayaFootAnchor.y - .5f) + bounds.extents.y * scale, 0f);
            center.x = Mathf.Clamp(center.x, low.x + half.x, high.x - half.x);
            center.y = Mathf.Clamp(center.y, low.y + half.y, high.y - half.y);
            sprite.position = center - sprite.TransformVector(bounds.center);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>借用当前实际播放的大厅 Animator 和绘制者，仅供逐帧检查，离开大厅后调用方应结束采样。</summary>
        internal bool TryGetYayaIdleForCheck(out Animator animator, out SpriteRenderer renderer)
        {
            animator = yayaAnimator;
            renderer = yayaRenderer;
            return Ready && animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null
                && renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy;
        }

        /// <summary>返回实际绘制的立绘边界，供自动化核对 UI 覆盖和安全区。</summary>
        internal bool TryGetYayaScreenBounds(out Rect rect)
        {
            rect = default;
            if (!Ready || lobbyCamera == null || yayaRenderer == null || !yayaRenderer.enabled)
            {
                return false;
            }
            Bounds bounds = yayaRenderer.bounds;
            Vector3 min = lobbyCamera.WorldToScreenPoint(bounds.min);
            Vector3 max = lobbyCamera.WorldToScreenPoint(bounds.max);
            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
        }
#endif
#if UNITY_EDITOR
        /// <summary>编辑态仅显示固定预览图片并复用正式构图；不播放业务、不调RevInitialize，不克隆材质。</summary>
        private void Update()
        {
            if (Application.isPlaying || editorBackdrop == null || editorPortrait == null || cottageRenderer == null || yayaRenderer == null)
            {
                return;
            }
            if (cottageRenderer.sharedMaterial != editorBackdrop || yayaRenderer.sprite != editorPortrait)
            {
                cottageRenderer.sharedMaterial = editorBackdrop;
                yayaRenderer.sprite = editorPortrait;
                _pixels = Vector2Int.zero;
            }
            cottageRenderer.enabled = true;
            yayaRenderer.enabled = true;
            FitCamera();
        }
#endif
        /// <summary>读取真实渲染和动画开关、遮挡来源，以及大厅原画和角色的构图数据。</summary>
        public object Snapshot()
        {
            Material material = cottageRenderer.sharedMaterial;
            Texture artwork = material == null ? null : material.GetTexture("_ChapterTex");
            Bounds photo = cottageRenderer.bounds;
            Vector2 viewportMin = lobbyCamera.WorldToViewportPoint(photo.min);
            Vector2 viewportMax = lobbyCamera.WorldToViewportPoint(photo.max);
            return new Dictionary<string, object>
            {
                ["ready"] = Ready,
                ["scene"] = gameObject.scene.name,
                ["coveringPanel"] = _coveringPanel == null ? "" : _coveringPanel.GetType().Name,
                ["backgroundDrawing"] = cottageRenderer.enabled && cottageRenderer.gameObject.activeInHierarchy,
                ["yayaDrawing"] = yayaRenderer.enabled && yayaRenderer.gameObject.activeInHierarchy,
                ["sceneObjects"] = GetComponentInChildren<Canvas>(true) == null,
                ["backgroundShader"] = cottageRenderer.sharedMaterial == null ? "" : cottageRenderer.sharedMaterial.shader.name,
                ["artworkWidth"] = artwork == null ? 0 : artwork.width,
                ["artworkHeight"] = artwork == null ? 0 : artwork.height,
                ["artworkFormat"] = artwork is Texture2D texture ? texture.format.ToString() : "",
                ["backgroundCoversViewport"] = cottageRenderer.enabled && viewportMin.x <= .001f && viewportMin.y <= .001f &&
                    viewportMax.x >= .999f && viewportMax.y >= .999f,
                ["backgroundKeepsAspect"] = artwork != null && photo.size.y > 0f &&
                    Mathf.Abs(photo.size.x / photo.size.y / ((float)artwork.width / artwork.height) - 1f) < .001f,
                ["maskUsed"] = cottageRenderer.sharedMaterial != null && cottageRenderer.sharedMaterial.GetTexture("_RegionMask") != null,
                ["sprite"] = yayaRenderer.sprite == null ? "" : yayaRenderer.sprite.name,
                ["animatorPlaying"] = yayaAnimator.isActiveAndEnabled && yayaAnimator.runtimeAnimatorController != null,
                ["visible"] = cottageRenderer.enabled && yayaRenderer.enabled,
                ["placementOffset"] = yayaPlacement == null ? Vector3.zero : yayaPlacement.localPosition,
                ["footAnchor"] = yayaFootAnchor,
                ["characterHeight"] = yayaHeight,
                ["windMaskUsed"] = cottageRenderer.sharedMaterial != null && cottageRenderer.sharedMaterial.GetTexture("_NatureMask") != null,
                ["waterAmount"] = material == null ? 0 : material.GetFloat("_WaterAmount"),
                ["waterLight"] = material == null ? 0 : material.GetFloat("_WaterLight"),
                ["windAmount"] = material == null ? 0 : material.GetFloat("_WindAmount"),
                ["magicGlow"] = material == null ? 0 : material.GetFloat("_MagicGlow"),
                ["cottageMagic"] = material == null ? 0 : material.GetFloat("_CottageMagic"),
                ["portraitFullyVisible"] = yayaRenderer.bounds.max.y <= lobbyCamera.orthographicSize && yayaRenderer.bounds.min.y >= -lobbyCamera.orthographicSize
            };
        }
#if UNITY_EDITOR
        /// <summary>仅开发态固定时钟与构图夹具，复用正式布局；PropertyBlock保持共享材质资产不变。</summary>
        public void ApplyPreview(Vector3 offset, float effectTime)
        {
            if (!Ready || yayaPlacement == null)
            {
                throw new InvalidOperationException("大厅画面未就绪");
            }
            yayaPlacement.localPosition = offset;
            var block = new MaterialPropertyBlock();
            cottageRenderer.GetPropertyBlock(block);
            block.SetFloat("_EffectTime", effectTime);
            cottageRenderer.SetPropertyBlock(block);
            _pixels = Vector2Int.zero;
            FitCamera();
        }
#endif
        /// <summary>场景销毁先解除Renderer/Animator引用，再释放资源和图集；不会清其它游戏域。</summary>
        private void OnDestroy()
        {
            _released = true;
            _generation++;
            Ready = false;
            ReleaseResources();
        }
        /// <summary>成功销毁和失败重试共用成对清理，先解绑原生组件再释放句柄，不卸其它场景资源。</summary>
        private void ReleaseResources()
        {
            // 先关闭场景就绪状态和正在使用资源的组件，再归还动画、背景材质和图集租约。
            Ready = false;
            RestoreMenu();
            _coveringPanel = null;
            if (yayaAnimator != null)
            {
                yayaAnimator.enabled = false;
                yayaAnimator.runtimeAnimatorController = null;
            }
            if (yayaRenderer != null)
            {
                yayaRenderer.sprite = null;
            }
            if (cottageRenderer != null)
            {
                cottageRenderer.sharedMaterial = null;
            }
            if (_materialHandle != null)
            {
                RevResManager.Release("Material/Lobby", "MagicCottageMaterial", RevResLifetime.Manual);
                _materialHandle = null;
            }
            if (_controllerHandle != null)
            {
                RevResManager.Release("Characters/Yaya", "YayaIdle24Controller", RevResLifetime.Manual);
                _controllerHandle = null;
            }
            _atlas?.Dispose();
            _atlas = null;
        }
    }
}
