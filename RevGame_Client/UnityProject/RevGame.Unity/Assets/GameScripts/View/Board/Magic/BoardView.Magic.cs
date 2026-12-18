using System;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>棋盘章节表现租约。只加载当前章，异步过期结果必归还；不改棋盘占格、AI或伤害规则。</summary>
    public sealed partial class BoardView
    {
        /// <summary>保存表面名称的一组值，由棋盘表现按索引使用。</summary>
        private static readonly string[] SurfaceNames = { "Chapter01_Tutorial", "Chapter02_Village", "Chapter03_Lake", "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Temple" };
        /// <summary>表面根节点使用的固定文字或标识。</summary>
        private const string SurfaceRoot = "Material/Board";
        /// <summary>章节格面的 Sprite 图集采样槽。保留共享材质的显式贴图，供渲染器未提交覆盖值时使用。</summary>
        private static readonly int SurfaceMainTexture = Shader.PropertyToID("_MainTex");
        /// <summary>第四章常驻泥流亮纹的倍率。设置为零时保留独立的格子边线和 Boss 实例脉冲。</summary>
        private static readonly int SwampMudHighlightStrength = Shader.PropertyToID("_MudStrength");
        /// <summary>第四章环境泥涡出现比例，零让片元着色器跳过泥涡分支。</summary>
        private static readonly int SwampEddyDensity = Shader.PropertyToID("_EddyDensity");
        /// <summary>第四章环境气泡出现比例，零让片元着色器跳过气泡分支。</summary>
        private static readonly int SwampBubbleDensity = Shader.PropertyToID("_BubbleDensity");
        /// <summary>第四章实战只编译在场使用的格面装饰。旧包没有此关键字时仍保留原有零值配置。</summary>
        private const string SwampBaseSurfaceKeyword = "REVGAME_SWAMP_BOARD_BASE";
        /// <summary>当前 81 格共用的章节材质，由棋盘管理纹理绑定。</summary>
        private Material _surfaceMaterial;
        /// <summary>每章持有一份运行时材质，格子解绑后随棋盘销毁。</summary>
        private Material _ownedSurfaceMaterial;
        /// <summary>实际格面 Sprite 的图集页。由本章材质借用，切章和退场时清空。</summary>
        private Texture _surfaceTexture;
        /// <summary>保存表面名称，供棋盘表现读取。</summary>
        private string _surfaceName;
        /// <summary>保存表面版本，供棋盘表现读取。</summary>
        private int _surfaceVersion;
        /// <summary>保存表面 Requested 章节，供棋盘表现读取。</summary>
        private int _surfaceRequestedChapter;
        /// <summary>跟踪棋盘表现的表面就绪是否成立。</summary>
        private bool _surfaceReady;
        /// <summary>棋盘表现用来判定下一个眼位帧时刻的时间点。</summary>
        private float _nextEyeFrameAt;
        /// <summary>读取当前表面章节，由所属对象在状态变化时更新。</summary>
        public int SurfaceChapter
        {
            get; private set;
        }
        /// <summary>棋盘表现为表面材质使用的材质。</summary>
        public Material SurfaceMaterial
        {
            get
            {
                return _surfaceMaterial;
            }
        }
        /// <summary>初始化和准备阶段使用；同章只加载一次。新材质就绪后统一替换，再释放旧材质及租约。</summary>
        private async void RequestBoardSurface()
        {
            int chapter = RevServices.GetRequired<IBattleService>().Chapter;

            if (_released || chapter == _surfaceRequestedChapter)
            {
                return;
            }
            _surfaceRequestedChapter = chapter;
            _surfaceReady = false;
            int version = ++_surfaceVersion;
            string name = null;
            bool requested = false;
            bool adopted = false;
            Material nextOwned = null;
            Material previousOwned = null;
            string previousName = null;
            try
            {
                if (chapter < 1 || chapter > SurfaceNames.Length)
                {
                    throw new InvalidOperationException("棋盘章节超出美术配置范围");
                }
                name = SurfaceNames[chapter - 1] + "_Surface";
                requested = true;
                // 材质由棋盘视图的版本和释放钩子持有，可以随场景对象先于业务域销毁。
                var handle = RevResManager.LoadAsync(SurfaceRoot, name, typeof(Material), null, RevResGroup.Scene, lifetime: RevResLifetime.Manual);
                float deadline = Time.realtimeSinceStartup + 30f;
                while (handle.IsLoading && !_released && version == _surfaceVersion)
                {
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        throw new TimeoutException("章节棋盘材质加载超时：" + name);
                    }
                    await RevTask.Yield();
                }
                if (_released || this == null || version != _surfaceVersion)
                {
                    return;
                }
                Material material = handle.Content as Material;

                if (!handle.IsLoaded || material == null || !material.shader.isSupported || material.shader.name != "RevGame/Board/" + SurfaceNames[chapter - 1])
                {
                    throw new InvalidOperationException("章节棋盘材质或Shader不可用：" + name + " / " + handle.ErrorReason);
                }
                // 整盘只复制一次。显式保留底格图集页，同时让资源包内的母材质留给其他使用方。
                nextOwned = CreateChapterSurfaceMaterial(material, chapter);
                previousName = _surfaceName;
                previousOwned = _ownedSurfaceMaterial;
                _surfaceName = name;
                _ownedSurfaceMaterial = nextOwned;
                _surfaceMaterial = nextOwned;
                _surfaceTexture = null;
                adopted = true;
                foreach (BoardCellView cell in _cells)
                {
                    ApplyBoardSurface(cell);
                }
                SurfaceChapter = chapter;
                _surfaceReady = true;
                TryPrepareBackgroundDepth();
            }
            catch (Exception error)
            {
                if (_released || version != _surfaceVersion)
                {
                    return;
                }
                LoadError = "棋盘魔法格面加载失败：" + error.Message;
                RevLog.Exception(error, LoadError, "RevGame");
                var flow = RevServices.Get<RevGame.Flow.GameFlow>();

                if (flow != null && !flow.IsTransitioning)
                {
                    flow.ShowChapterBackgroundFailure(LoadError);
                }
            }
            finally
            {
                // 本请求没有被当前棋盘接管时，自行归还引用；防止离场或快速换章造成泄漏。
                if (previousOwned != null)
                {
                    Destroy(previousOwned);
                }
                if (previousName != null)
                {
                    RevResManager.Release(SurfaceRoot, previousName, RevResLifetime.Manual);
                }
                if (!adopted && nextOwned != null)
                {
                    Destroy(nextOwned);
                }
                if (requested && !adopted)
                {
                    RevResManager.Release(SurfaceRoot, name, RevResLifetime.Manual);
                }
            }
        }
        /// <summary>为实际棋盘复制一份表面材质。保留第四章正式优化使用的参数和关键字。</summary>
        internal static Material CreateChapterSurfaceMaterial(Material material, int chapter)
        {
            var nextOwned = new Material(material);
            // 双帧图由章节材质和背景包持有。旧包或缺图沿用程序纹样，不额外持有纹理租约。
            if (material.HasProperty("_BoardFrames") && material.GetTexture("_BoardFrames") != null)
            {
                nextOwned.EnableKeyword("REVGAME_BOARD_LITE");
            }
            if (chapter == 4)
            {
                // 格线也使用材质的整体发光倍率。只关泥流亮纹、泥涡和气泡，保留格线、底色起伏与 Boss 脉冲。
                nextOwned.SetFloat(SwampMudHighlightStrength, 0f);
                nextOwned.SetFloat(SwampEddyDensity, 0f);
                nextOwned.SetFloat(SwampBubbleDensity, 0f);
                var baseSurface = material.shader.keywordSpace.FindKeyword(SwampBaseSurfaceKeyword);
                if (baseSurface.isValid)
                {
                    nextOwned.EnableKeyword(baseSurface);
                }
            }
            return nextOwned;
        }

        /// <summary>切章之前取一次真实格面列表，供转场记录网格和临时隐藏底格，不在每帧查找。</summary>
        internal SpriteRenderer[] PassageSurfaces()
        {
            var surfaces = new SpriteRenderer[_cells.Count];
            for (int i = 0; i < _cells.Count; i++)
            {
                surfaces[i] = _cells[i].SurfaceRenderer;
            }
            return surfaces;
        }

        /// <summary>借用指定章的格面模板，保证切章过程中旧章的 Shader 和依赖继续可用。</summary>
        internal static RevResLease BorrowPassageSurface(int chapter)
        {
            return RevResManager.LoadOwnedAsync(SurfaceRoot, SurfaceNames[chapter - 1] + "_Surface",
                typeof(Material), nameof(ChapterPassage), group: RevResGroup.Scene);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>临时给格子的 Renderer 换显示材质。传空时恢复本回合实际素材，棋盘模型和正式材质始终由原来的流程持有。</summary>
        internal void DisplayPreviewSurface(Material material)
        {
            if (_released)
            {
                return;
            }
            if (material != null)
            {
                material.SetTexture(SurfaceMainTexture, _surfaceTexture);
            }
            foreach (BoardCellView cell in _cells)
            {
                cell.ApplySurface(material ?? _surfaceMaterial);
            }
        }
#endif

        /// <summary>给已建好的格子接上章节材质。材质或格子先就绪均可，首个有效格子提供整盘共用的贴图。</summary>
        private void ApplyBoardSurface(BoardCellView cell)
        {
            cell.ApplySurface(_surfaceMaterial);
            if (_surfaceTexture == null && cell.SurfaceRenderer.sprite != null)
            {
                // 直接借用 Sprite 实际绑定的图集页，UV 仍由 SpriteRenderer 提供。
                // 开战后其他特效提交纹理时，章节材质仍有自己的底格贴图，避免采到默认白图。
                _surfaceTexture = cell.SurfaceRenderer.sprite.texture;
                _surfaceMaterial.SetTexture(SurfaceMainTexture, _surfaceTexture);
            }
        }
        /// <summary>最多每秒采样 20 次。棋盘刷新时已整理可见眼位，平时只推进这些格子的眨眼。</summary>
        private void AnimateBoardEyes()
        {
            if (_released || _visibleEyeCells.Count == 0)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (now < _nextEyeFrameAt)
            {
                return;
            }

            _nextEyeFrameAt = now + .05f;
            foreach (BoardCellView cell in _visibleEyeCells)
            {
                cell.AnimateEye(now);
            }
        }
        /// <summary>格子摘掉引用后销毁自有材质并归还资源；在途加载用版本检查自行收尾。</summary>
        private void ReleaseBoardSurface()
        {
            ++_surfaceVersion;

            if (_ownedSurfaceMaterial != null)
            {
                Destroy(_ownedSurfaceMaterial);
                _ownedSurfaceMaterial = null;
            }
            if (_surfaceName != null)
            {
                RevResManager.Release(SurfaceRoot, _surfaceName, RevResLifetime.Manual);
            }
            _surfaceName = null;
            _surfaceMaterial = null;
            _surfaceTexture = null;
            SurfaceChapter = 0;
            _surfaceRequestedChapter = 0;
            _surfaceReady = false;
        }
    }
}
