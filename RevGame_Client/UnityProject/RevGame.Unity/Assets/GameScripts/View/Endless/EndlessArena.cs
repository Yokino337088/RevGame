#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
#define REV_HORDE_RENDER_CHECKS
#endif
using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using Unity.Profiling;
namespace RevGame.Endless
{
    /// <summary>
    /// 无尽棋盘表现根，整块经RevPool租用。盘内复用PieceView，外围只用一个动态网格，
    /// 弹道、飘字、出生/死亡等战斗反馈全部复用六章资源（见 EndlessArena.CombatFx），落子提示见 EndlessArena.Placement。
    /// 外围敌人的位置在表现帧插值，伤害和存档由 Service 持有。退出先使回调过期再归还棋子。
    /// </summary>
    [RevPoolPrefab("Endless", "EndlessArena", Group = RevResGroup.Battle)]
    public sealed partial class EndlessArena : MonoBehaviour, IRevPoolable
    {
        /// <summary>保存插画，供无尽场地表现读取。</summary>
        [SerializeField] private PieceArtConfig art;
        /// <summary>保存敌群渲染器，供无尽场地表现读取。</summary>
        [SerializeField] private MeshRenderer hordeRenderer;
        /// <summary>保存网格渲染器，供无尽场地表现读取。</summary>
        [SerializeField] private MeshRenderer gridRenderer;
        /// <summary>保存背景渲染器，供无尽场地表现读取。</summary>
        [SerializeField] private MeshRenderer backgroundRenderer;
        /// <summary>背景与棋格共用的平滑表现时钟，暂停时冻结。</summary>
        private static readonly int BackgroundTimeId = Shader.PropertyToID("_EffectTime");
        /// <summary>背景 Shader 读取的屏幕归一化棋盘矩形，宽高不含棋盘外的敌潮。</summary>
        private static readonly int BackgroundBoardId = Shader.PropertyToID("_BoardRect");
        /// <summary>保存棋子的键值映射，供无尽场地表现按键重复查询。</summary>
        private readonly Dictionary<int, PieceView> _pieces = new Dictionary<int, PieceView>(81);
        /// <summary>上次核对退场的演员集合及版本。换局即使版本相同也重新核对，回池解除引用。</summary>
        private (EndlessActorComponents actors, uint version) _syncedRoster;
        /// <summary>把待处理存为去重集合，供无尽场地表现检查是否已经包含该项。</summary>
        private readonly HashSet<int> _pending = new HashSet<int>();
        /// <summary>收集无尽场地表现当前使用的移除条目。</summary>
        private readonly List<int> _remove = new List<int>(81);
        /// <summary>外围敌人的连续绘制缓冲。保留最大容量，但只向 GPU 提交需要该网格画出的敌人。</summary>
        private EndlessQuadBatch _hordeBatch;
        /// <summary>本局敌潮的显示样本。只在世界提交变化时读取组件，渲染帧在样本上插值。</summary>
        private EndlessHordePresentation _hordePresentation;
        /// <summary>上次提交网格时的插值比例。静止时保持 1，可跳过重复位置提交。</summary>
        private float _hordeDrawBlend;
        /// <summary>上次提交敌潮时使用的图集绑定版本，-1 表示没有可画的纹理。</summary>
        private int _hordeDrawAtlas;
        /// <summary>最近构建的敌人身体方块数。表现帧按这段紧凑范围写位置。</summary>
        private int _hordeQuadCount;
        /// <summary>出生视图接管或归还槽位时置位，通知身体和血条同时重建紧凑绘制顺序。</summary>
        private bool _hordeLayoutDirty;
        /// <summary>身体与血条着色器的局部关键字。运行时只开在竞技场自有材质，正式资源保持 CPU 变体。</summary>
        private const string HordeGpuKeyword = "REVGAME_HORDE_GPU_INTERPOLATION";
        /// <summary>身体和血条共同使用的 0～1 插值比例。属性存在也用于识别实际装入的新版 Shader。</summary>
        private static readonly int HordeBlendId = Shader.PropertyToID("_HordeBlend");
        /// <summary>两份 CPU 材质来自预制体和资源包。切回原路径时恢复，资源所有权仍归预制体。</summary>
        private Material _hordeCpuMaterial;
        /// <summary>该竞技场的血条原材质。身体换路径时血条一起恢复，保证两者同一坐标约定。</summary>
        private Material _barCpuMaterial;
        /// <summary>竞技场自建的 GPU 身体变体，回池保留以供复用，真正销毁时释放。</summary>
        private Material _hordeGpuMaterial;
        /// <summary>竞技场自建的 GPU 血条变体，寿命和 GPU 身体材质一致。</summary>
        private Material _barGpuMaterial;
        /// <summary>GPU 血条的插值属性块。血条没有图集参数，与身体独立写回各自渲染器。</summary>
        private MaterialPropertyBlock _barGpuProperties;
        /// <summary>上一批次正在使用哪种顶点约定。开始或回池时均恢复 CPU 材质。</summary>
        private bool _hordeInterpolatesOnGpu;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        /// <summary>Windows 确需重写的位置达到该数量才开启作业，避免小批次的调度开销。</summary>
        private const int MinParallelHordeQuads = 512;
#endif
#if REV_HORDE_RENDER_CHECKS
        /// <summary>隔离回归可以强制选择有能力的 GPU 或 CPU。回池归零。</summary>
        private bool? _forceHordeGpuInterpolation;
        /// <summary>隔离局可独立比较串行与并行的 CPU 顶点准备，退出清除覆盖。</summary>
        private bool? _forceHordeCpuJobs;
        /// <summary>本局从并行缓冲提交的身体位置流次数，包含采样窗口以外的帧。</summary>
        private int _hordeCpuJobSubmissions;
        /// <summary>实测窗口中确实选到 GPU 端点方案的呈现帧数。</summary>
        private int _hordeGpuFrames;
        /// <summary>采样窗口中实际提交的位置字节数。</summary>
        private long _hordePositionBytes;
        /// <summary>采样窗口中实际提交的颜色及 UV 字节数。</summary>
        private long _hordeAppearanceBytes;
        /// <summary>用相同可见方块数按旧布局每帧整批上传推算的字节数，仅用于等工作量对照。</summary>
        private long _hordeWholeVertexBytes;
        /// <summary>采样窗口中存在中间位置的表现帧数，用于检查插值真正参加绘制。</summary>
        private int _hordeInterpolatedFrames;
        /// <summary>采样窗口中读到的敌潮提交数，供验证采样与表现的频率差异。</summary>
        private int _hordeCaptures;
#endif
#if UNITY_EDITOR
        /// <summary>剑气、环绕盾牌、护盾泡泡和突刺在采样期间交给 Unity 的动态顶点字节。</summary>
        private long _effectUploadBytes;
        /// <summary>同样帧数按旧四批满容量写入的字节，不含固定纹理坐标或索引。</summary>
        private long _effectWholeBytes;
        /// <summary>四批每帧实际参与绘制的方块数之和，用来核对缩小的索引范围。</summary>
        private long _effectDrawnQuads;
        /// <summary>四批都没上传动态顶点的表现帧数。</summary>
        private int _effectNoUploadFrames;
#endif
        /// <summary>图集当前绑定的纹理页。使用同一页的帧只更新顶点 UV，不重复提交材质参数块。</summary>
        private Texture _hordeTexture;
        /// <summary>外围敌人 Shader 的主图集采样属性。</summary>
        private static readonly int HordeTextureId = Shader.PropertyToID("_MainTex");
        /// <summary>保存帧的一组值，由无尽场地表现按索引使用。</summary>
        private Sprite[] _frames;
        /// <summary>保存帧纹理坐标的一组值，由无尽场地表现按索引使用。</summary>
        private Vector4[] _frameUvs;
        /// <summary>身体网格的本场材质参数，保留已绑定图集页及 GPU 插值比例，回池清空。</summary>
        private MaterialPropertyBlock _hordeProperties;
        /// <summary>棋盘上的局内时钟、棋心生命和门口预警，每帧从当前无尽局更新。</summary>
        private MaterialPropertyBlock _gridProperties;
        /// <summary>本竞技场背景的材质参数，在表现更新中写入，不修改共享材质资产。</summary>
        private MaterialPropertyBlock _backgroundProperties;
        /// <summary>保存代次，供无尽场地表现读取；保存绑定版本，供无尽场地表现读取。</summary>
        private int _generation, _bindingVersion = -1;
        /// <summary>跟踪无尽场地表现的生效是否成立。</summary>
        private bool _active;
        /// <summary>保存相机，供无尽场地表现读取。</summary>
        private Camera _camera;
        /// <summary>已计算布局的相机缓冲像素。相机缩放、网页窗口变化时重新计算。</summary>
        private Vector2Int _arenaLayoutPixels;
        /// <summary>该布局使用的归一化安全区。相同像素下旋转刘海也会使布局失效。</summary>
        private Rect _arenaLayoutSafe;
        /// <summary>最近布局的相机宽高比。借用池对象时用 NaN 标记尚未计算。</summary>
        private float _arenaLayoutAspect;
        /// <summary>原构图的基础正交半高，单位棋格。</summary>
        private float _arenaLayoutSize;
        /// <summary>正交画面宽度，单位棋格，用于把屏幕震动换成背景保护区的归一化位移。</summary>
        private float _arenaLayoutWidth;
        /// <summary>未叠加震动的相机世界中心。安全区变化时重新求值。</summary>
        private Vector2 _arenaLayoutCenter;
        /// <summary>画幅覆盖原画所需的同一份等比缩放。</summary>
        private Vector3 _arenaLayoutBackgroundScale;
        /// <summary>未震动时的背景棋盘保护区，取值为屏幕归一化坐标。</summary>
        private Vector4 _arenaLayoutBoard;
        /// <summary>实际写入背景参数块的保护区，含实时震动。</summary>
        private Vector4 _arenaSubmittedBoard;
#if REV_HORDE_RENDER_CHECKS
        /// <summary>本次租用中实际评估镜头的次数，作为旧版每帧布局计算的等量口径。</summary>
        private int _arenaCameraFrames;
        /// <summary>本次租用重算安全布局的次数，不含震动值变化。</summary>
        private int _arenaLayoutBuilds;
#endif
        // 开发机观测窗口：预分配30秒左右样本，统计时才复制/排序，热帧不格式化报告。
        private readonly float[] _frameSamples = new float[1800];
        /// <summary>保存帧数量，供无尽场地表现读取。</summary>
        private int _frameCount;
        /// <summary>保存垃圾回收字节，供无尽场地表现读取。</summary>
        private long _gcBytes;
        /// <summary>跟踪无尽场地表现的垃圾回收观测值是否成立。</summary>
        private bool _gcObserved;
        /// <summary>保存垃圾回收 Recorder，供无尽场地表现读取。</summary>
        private ProfilerRecorder _gcRecorder;
        /// <summary>保存抖动偏移，供无尽场地表现读取。</summary>
        private float _shakeOffset;
        /// <summary>技能命中时的额外震屏幅度，随时间衰减到 0。</summary>
        private float _shakeBoost;
        /// <summary>已经绑定过 Boss 外观的棋子编号，避免每帧重复绑定。</summary>
        private int _bossArtBound = -1;
        /// <summary>跟踪无尽场地表现的就绪是否成立。</summary>
        public bool Ready
        {
            get;
            private set;
        }
        /// <summary>读取当前错误，由所属对象在状态变化时更新。</summary>
        public string Error
        {
            get;
            private set;
        }
        /// <summary>过场读取实际已绑定的棋子数量；首屏门禁完成前棋局保持静止。</summary>
        internal int ReadyPieceCount => _pieces.Count;
        /// <summary>外围棋子需要的图集已实际绑定纹理；随图集绑定版本变化失效。</summary>
        internal bool IsPieceAtlasReady => _bindingVersion == GameSpriteAtlasService.BindingVersion;
        /// <summary>保存 Palette 的一组值，由无尽场地表现按索引使用。</summary>
        private static readonly Color[] Palette =
        {
            new Color(0.2f, 1, 1), new Color(1, 0.22f, 0.03f), new Color(1, 0.85f, 0.25f),
            new Color(0.75f, 0.3f, 1), new Color(0.3f, 0.7f, 1), new Color(0.2f, 1, 0.45f), new Color(1, 0.08f, 0.15f)
        };
        /// <summary>出池准备网格并使上一局镜头缓存失效。首帧用新相机和样本重建显示。</summary>
        public void OnPoolGet()
        {
            _generation++;
            _heartFrame = -1;
            _heartRatio = -1;
            _active = true;
            Ready = false;
            _bindingVersion = -1;
            Error = "";
            _camera = Camera.main;
            _arenaLayoutAspect = float.NaN;
            _arenaSubmittedBoard = Vector4.zero;
            _frameCount = 0;
#if REV_HORDE_RENDER_CHECKS
            _interval = default;
#if UNITY_EDITOR
            _frameChecks.Reset();
            _interval.Checks = _frameChecks;
#endif
#endif
            _gcBytes = 0;
            _gcObserved = false;
            _hordeLayoutDirty = true;
            _hordeDrawBlend = 1f;
            _hordeDrawAtlas = -1;
            _hordeQuadCount = 0;
#if REV_HORDE_RENDER_CHECKS
            _arenaCameraFrames = 0;
            _arenaLayoutBuilds = 0;
            _hordePositionBytes = 0;
            _hordeAppearanceBytes = 0;
            _hordeWholeVertexBytes = 0;
            _hordeInterpolatedFrames = 0;
            _hordeCaptures = 0;
            _hordeGpuFrames = 0;
            _hordeCpuJobSubmissions = 0;
#endif
#if UNITY_EDITOR
            _effectUploadBytes = 0;
            _effectWholeBytes = 0;
            _effectDrawnQuads = 0;
            _effectNoUploadFrames = 0;
#endif
            _gcRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            RevSound.StopBgm(.6f);
            _music = new EndlessMusicPlaylist(gameObject);
            _frames = art.Find(PieceKind.Swordman, StarTier.One, GameSide.Enemy).idleFrames;
            _frameUvs = new Vector4[_frames.Length];
            if (_hordeBatch == null)
            {
                int count = EndlessConfig.Count("HordeLimit");
                _hordeBatch = CreateHordeDrawBatch(count, "无尽外围敌人批量网格", TryPrepareHordeGpuMaterials());
                _hordePresentation = new EndlessHordePresentation(count, EndlessConfig.Value("SimulationStep"));
                hordeRenderer.GetComponent<MeshFilter>().sharedMesh = _hordeBatch.Mesh;
                _hordeProperties = new MaterialPropertyBlock();
                _gridProperties = new MaterialPropertyBlock();
                _backgroundProperties = new MaterialPropertyBlock();
            }
            RefreshAtlas();
            BeginFeel();
            EndlessService service = RevServices.Get<EndlessService>();
            if (service?.Run != null)
            {
                BeginCombatFx(service);
            }
        }

        /// <summary>对可达到 GPU 档的设备准备端点流。安卓隔离测试包也允许验证可用变体。</summary>
        private bool TryPrepareHordeGpuMaterials()
        {
#if UNITY_WEBGL
            return false;
#else
            bool android = Application.platform == RuntimePlatform.Android;
            bool native = Application.platform == RuntimePlatform.WindowsEditor
                || Application.platform == RuntimePlatform.WindowsPlayer || android;
            int shaderLevel = SystemInfo.graphicsShaderLevel;
            // 安卓开局档位保守，热状态与稳定帧窗口确认后才可升级。预留不会在开局提前切换渲染路径。
            bool androidCanReachGpuTier = android && shaderLevel >= 45 && SystemInfo.systemMemorySize >= 7000
                && SystemInfo.processorCount >= 8;
#if REV_HORDE_RENDER_CHECKS
            // 仅隔离测试需要在未达到正式档位的样本机量 CPU/GPU 交叉点。
            androidCanReachGpuTier |= android && shaderLevel >= 45 && RevServices.Get<EndlessService>()?.Isolated == true;
#endif
            bool prepare = Application.isEditor || GameBattleDevicePolicy.Current.AllowGpuInterpolation || androidCanReachGpuTier;
            if (!native || !prepare || shaderLevel < 30)
            {
                return false;
            }
            GraphicsDeviceType api = SystemInfo.graphicsDeviceType;
            if (api != GraphicsDeviceType.Direct3D11 && api != GraphicsDeviceType.Direct3D12
                && api != GraphicsDeviceType.Vulkan && api != GraphicsDeviceType.OpenGLES3)
            {
                return false;
            }
            Material body = hordeRenderer.sharedMaterial;
            Material bars = hpBarRenderer.sharedMaterial;
            if (!HasHordeGpuVariant(body) || !HasHordeGpuVariant(bars))
            {
                return false;
            }
            try
            {
                _hordeCpuMaterial = body;
                _barCpuMaterial = bars;
                _hordeGpuMaterial = new Material(body) { name = "无尽敌潮 GPU 插值" };
                _hordeGpuMaterial.EnableKeyword(HordeGpuKeyword);
                _barGpuMaterial = new Material(bars) { name = "无尽血条 GPU 插值" };
                _barGpuMaterial.EnableKeyword(HordeGpuKeyword);
                _barGpuProperties = new MaterialPropertyBlock();
                return true;
            }
            catch (Exception error)
            {
                ReleaseHordeGpuMaterials();
                RevLog.Warn("无尽显卡材质装配失败，回退到原顶点路径：" + error.Message, "Endless");
                return false;
            }
#endif
        }

        /// <summary>核对真实资产声明的参数和局部变体，旧 AB 只要缺一项就走原顶点路径。</summary>
        private static bool HasHordeGpuVariant(Material material)
        {
            return material != null && material.HasProperty(HordeBlendId) && material.shader.isSupported
                && material.shader.keywordSpace.FindKeyword(HordeGpuKeyword).isValid;
        }

        /// <summary>端点流为可选能力。原生缓冲装配失败时用双流重试，原双流自身的错误仍交给场景入口。</summary>
        private EndlessQuadBatch CreateHordeDrawBatch(int count, string name, bool gpuCapable)
        {
            try
            {
                return new EndlessQuadBatch(count, name, gpuCapable, _hordeBatch?.Upload);
            }
            catch (Exception error) when (gpuCapable)
            {
                ReleaseHordeGpuMaterials();
                RevLog.Warn("无尽显卡端点缓冲装配失败，回退到原顶点路径：" + error.Message, "Endless");
                return new EndlessQuadBatch(count, name, upload: _hordeBatch?.Upload);
            }
        }

        /// <summary>只有在未绑定 GPU 变体时调用。装配失败与竞技场真正销毁共用这份清理。</summary>
        private void ReleaseHordeGpuMaterials()
        {
            Destroy(_hordeGpuMaterial);
            Destroy(_barGpuMaterial);
            _hordeGpuMaterial = null;
            _barGpuMaterial = null;
            _barGpuProperties = null;
        }

        /// <summary>只有身体和血条都装好对应布局才可用 GPU。按实际入批可见身体数决定，少量实体保留原路径。</summary>
        private bool ShouldInterpolateHordeOnGpu()
        {
            if (!_hordeBatch.CanInterpolateOnGpu || !_barBatch.CanInterpolateOnGpu || _hordeGpuMaterial == null)
            {
                return false;
            }
#if REV_HORDE_RENDER_CHECKS
            if (_forceHordeGpuInterpolation.HasValue)
            {
                return _forceHordeGpuInterpolation.Value;
            }
#endif
            var policy = GameBattleDevicePolicy.Current;
            // 边界附近连续出生或死亡不用来回切换材质和上传布局。
            int threshold = _hordeInterpolatesOnGpu ? Math.Max(1, policy.GpuMinimumSprites * 3 / 4) : policy.GpuMinimumSprites;
            return policy.AllowGpuInterpolation && _hordeQuadCount >= threshold;
        }

#if REV_HORDE_RENDER_CHECKS
        /// <summary>隔离 A/B 覆盖。true 仍要求现用 Shader 和设备能力，null 恢复正式设备策略。</summary>
        internal bool OverrideHordeGpuForChecks(bool? enabled)
        {
            if (!_active || (enabled == true && (_hordeGpuMaterial == null || _barGpuMaterial == null)))
            {
                return false;
            }
            _forceHordeGpuInterpolation = enabled;
            return true;
        }

        /// <summary>给隔离回归覆盖 CPU 并行开关。没有足够工作线程时拒绝显式开启。</summary>
        internal bool OverrideHordeCpuJobsForChecks(bool? enabled)
        {
            if (!_active || (enabled == true && !EndlessQuadBatch.HasCpuJobWorkers))
            {
                return false;
            }
            _forceHordeCpuJobs = enabled;
            return true;
        }

        /// <summary>隔离会话只切换上传口径，身体、血条及其插值路径不变。回池恢复局部上传。</summary>
        internal bool OverrideHordeUploadsForChecks(bool full)
        {
            if (!_active || _hordeBatch == null || _barBatch == null)
            {
                return false;
            }
            _hordeBatch.ForceFullUploadForChecks = full;
            _barBatch.ForceFullUploadForChecks = full;
            return true;
        }
#endif

        /// <summary>返回 CPU 作业需要的变化方块数。常规 WebGL 与安卓走串行，工作线程不足时由网格回退。</summary>
        private int HordeCpuJobMinimum()
        {
#if REV_HORDE_RENDER_CHECKS
            if (_forceHordeCpuJobs.HasValue)
            {
                return _forceHordeCpuJobs.Value ? 1 : int.MaxValue;
            }
#endif
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            return MinParallelHordeQuads;
#else
            return int.MaxValue;
#endif
        }

        /// <summary>布局写好后再更换两份渲染材质。退出时先清索引范围，再把预制体原材质还给两个渲染器。</summary>
        private void SetHordeGpuMaterial(bool onGpu)
        {
            if (onGpu == _hordeInterpolatesOnGpu)
            {
                return;
            }
            hordeRenderer.sharedMaterial = onGpu ? _hordeGpuMaterial : _hordeCpuMaterial;
            hpBarRenderer.sharedMaterial = onGpu ? _barGpuMaterial : _barCpuMaterial;
            _hordeInterpolatesOnGpu = onGpu;
        }

        /// <summary>显卡路径通常只在表现帧提交一个归一化比例。图集仍绑定在原身体属性块里，避免切姿势丢图。</summary>
        private void SetHordeGpuBlend(float blend, bool atlasReady)
        {
            if (atlasReady && _hordeQuadCount > 0)
            {
                _hordeProperties.SetFloat(HordeBlendId, blend);
                hordeRenderer.SetPropertyBlock(_hordeProperties);
            }
            if (HordeBarCount > 0)
            {
                _barGpuProperties.SetFloat(HordeBlendId, blend);
                hpBarRenderer.SetPropertyBlock(_barGpuProperties);
            }
        }
        /// <summary>手牌上显示的棋子头像。用棋子待机第一帧，它所在的图集进局时已经加载好。</summary>
        public Sprite PieceIcon(PieceKind kind)
        {
            Sprite[] frames = art.Find(kind, StarTier.One, GameSide.Player).idleFrames;
            return frames != null && frames.Length > 0 ? frames[0] : null;
        }
#if UNITY_EDITOR
        /// <summary>各动画帧的可见区域，按原四角归一化。只为隔离测量持有。</summary>
        private Rect[] _cropFrames;

        /// <summary>用实际图集第零级的 Alpha 量边界，保留两像素过滤余量，读回在计时窗外进行。</summary>
        private static Rect MeasureAlpha(Sprite sprite, Vector4 uv)
        {
            var texture = sprite.texture;
            var scale = new Vector2(uv.z - uv.x, uv.w - uv.y);
            int width = Mathf.RoundToInt(scale.x * texture.width);
            int height = Mathf.RoundToInt(scale.y * texture.height);
            if (width < 8 || height < 8 || width > 512 || height > 512 || texture.mipmapCount > 1)
            {
                return new Rect(0, 0, 1, 1);
            }
            var old = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(texture, target, scale, new Vector2(uv.x, uv.y));
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                int left = width, bottom = height, right = 0, top = 0;
                var data = pixels.GetPixels32();
                for (int i = 0; i < data.Length; i++)
                {
                    if (data[i].a == 0)
                    {
                        continue;
                    }
                    left = Mathf.Min(left, i % width);
                    bottom = Mathf.Min(bottom, i / width);
                    right = Mathf.Max(right, i % width + 1);
                    top = Mathf.Max(top, i / width + 1);
                }
                if (right <= left || top <= bottom)
                {
                    return new Rect(0, 0, 1, 1);
                }
                return Rect.MinMaxRect(Mathf.Max(0, left - 2) / (float)width, Mathf.Max(0, bottom - 2) / (float)height,
                    Mathf.Min(width, right + 2) / (float)width, Mathf.Min(height, top + 2) / (float)height);
            }
            finally
            {
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(target);
                Destroy(pixels);
            }
        }

        /// <summary>在隔离局切换透明边收缩，回传各帧剩余面积。图集变化和退场撤销。</summary>
        public float[] CompareCrop(EndlessService service, bool enabled)
        {
            if (!service.Isolated || _renderProbe != null || !RefreshAtlas())
            {
                throw new InvalidOperationException("仅允许在隔离局图集就绪后切换");
            }
            var areas = new float[_frames.Length];
            var bounds = new Rect[_frames.Length];
            for (int i = 0; i < bounds.Length; i++)
            {
                bounds[i] = enabled ? MeasureAlpha(_frames[i], _frameUvs[i]) : new Rect(0, 0, 1, 1);
                areas[i] = bounds[i].width * bounds[i].height;
            }
            _cropFrames = enabled ? bounds : null;
            _hordeLayoutDirty = true;
            return areas;
        }
#endif
        /// <summary>图集预载完成后，源 Sprite 的纹理还可能等到下一帧才绑定。全部帧可画后才提交绑定版本。</summary>
        private bool RefreshAtlas()
        {
            if (_bindingVersion == GameSpriteAtlasService.BindingVersion)
            {
                return true;
            }
            for (int i = 0; i < _frames.Length; i++)
            {
                if (_frames[i] == null || _frames[i].texture == null)
                {
                    return false;
                }
                _frameUvs[i] = UnityEngine.Sprites.DataUtility.GetOuterUV(_frames[i]);
            }
#if UNITY_EDITOR
            _cropFrames = null;
#endif
            BindHordeTexture(_frames[0].texture);
            _bindingVersion = GameSpriteAtlasService.BindingVersion;
            return true;
        }
#if REV_HORDE_RENDER_CHECKS
        /// <summary>保留整局最长的交战更新间隔，不受固定帧样本数组填满影响。只在查询时装箱。</summary>
        private CombatInterval _interval;

        /// <summary>对照相邻两次 Update 的墙钟和前一次竞技场提交时间，区分场内与场外开销。</summary>
        private struct CombatInterval
        {
            /// <summary>上一次交战更新的起止时间，单位为系统计数器刻度。</summary>
            private long _start, _end;
            /// <summary>本次 Update 中取战斗反馈对象和同步播放的总刻度及次数。</summary>
            private long _spawnTicks;
            /// <summary>每次交战更新重新计数，异步加载只计发起操作。</summary>
            private int _spawnCount;
            /// <summary>同批请求数最大时只记录第一次，避免拿不同规模的批次比较。</summary>
            internal int LargestBatchCount;
            /// <summary>最大批次的同步提交耗时、死亡处理耗时和整次竞技场更新时间，单位毫秒。</summary>
            internal double BatchSpawnMs, BatchDeathsMs, BatchArenaMs;
            /// <summary>本帧处理死亡回执的时间，包括借用溶解视图。</summary>
            internal long DeathTicks;
            /// <summary>交战中反馈提交峰值，及同一帧 Update 和到下次更新的间隔，单位毫秒。</summary>
            internal double PeakSpawnMs, PeakSpawnArenaMs, PeakSpawnGapMs;
            /// <summary>反馈提交最重的一帧和对应请求数。</summary>
            internal int PeakSpawnFrame, PeakSpawnCount;
            /// <summary>交战期间最慢的竞技场更新及对应帧号，与最长墙钟间隔分开统计。</summary>
            internal double PeakUpdateMs;
            /// <summary>最慢竞技场更新的起始帧。</summary>
            internal int PeakUpdateFrame;

            /// <summary>只累计当前更新提交的同步部分，按帧汇总，不逐次写日志。</summary>
            internal void RecordSpawn(long began)
            {
                _spawnTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
                _spawnCount++;
            }
            /// <summary>上次开始时的托管回收次数。</summary>
            private int _collections;
            /// <summary>最长间隔结束帧及其间发生的托管回收次数。</summary>
            internal int Frame, Collections;
            /// <summary>最长间隔及其中竞技场 Update 的耗时，单位为毫秒。</summary>
            internal double GapMs, ArenaMs;

#if UNITY_EDITOR
            /// <summary>每次取池后重新接入本场的长帧观察器。</summary>
            internal FrameChecks Checks;
#endif
            /// <summary>跳过整备和跨暂停间隔。只保留完整的相邻更新，避免把切场耗时算进战斗。</summary>
            internal void Begin(bool fighting)
            {
                if (!fighting)
                {
                    _start = 0;
                    return;
                }
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                int gc = GC.CollectionCount(0);
                double scale = 1000d / System.Diagnostics.Stopwatch.Frequency;
                if (_start != 0 && _end >= _start && (now - _start) * scale > GapMs)
                {
                    GapMs = (now - _start) * scale;
                    ArenaMs = (_end - _start) * scale;
                    Frame = Time.frameCount;
                    Collections = gc - _collections;
                }
                if (_start != 0 && _end >= _start)
                {
#if UNITY_EDITOR
                    Checks.Record(_start, _end, now, gc - _collections, _spawnCount, _spawnTicks);
#endif
                    double updateMs = (_end - _start) * scale;
                    if (updateMs > PeakUpdateMs)
                    {
                        PeakUpdateMs = updateMs;
                        PeakUpdateFrame = Time.frameCount - 1;
                    }
                    if (_spawnCount > LargestBatchCount)
                    {
                        LargestBatchCount = _spawnCount;
                        BatchSpawnMs = _spawnTicks * scale;
                        BatchDeathsMs = DeathTicks * scale;
                        BatchArenaMs = updateMs;
                    }
                    if (_spawnTicks * scale > PeakSpawnMs)
                    {
                        PeakSpawnMs = _spawnTicks * scale;
                        PeakSpawnArenaMs = updateMs;
                        PeakSpawnGapMs = (now - _start) * scale;
                        PeakSpawnFrame = Time.frameCount - 1;
                        PeakSpawnCount = _spawnCount;
                    }
                }
                _spawnCount = 0;
                _spawnTicks = 0;
                _collections = gc;
                _start = now;
            }

            /// <summary>记录本次竞技场提交结束点，下一帧再配对。</summary>
            internal void End()
            {
                _end = System.Diagnostics.Stopwatch.GetTimestamp();
            }
        }
#endif

        /// <summary>按同一个战斗快照提交单位、地貌和棋盘。整屏转场期间暂停棋盘手势。</summary>
        private void Update()
        {
            if (!_active)
            {
                return;
            }
            EndlessService service = RevServices.Get<EndlessService>();
            if (service?.Run == null)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Endless.Arena.Update");
#endif
#if REV_HORDE_RENDER_CHECKS
            _interval.Begin(service.Run.phase == EndlessPhase.Fighting);
#endif
            bool atlasReady = RefreshAtlas();
            EndlessRun run = service.Run;
            bool sampling = run.phase == EndlessPhase.Fighting && run.seconds > 2.5f && _frameCount < _frameSamples.Length;
            if (sampling)
            {
                _frameSamples[_frameCount++] = Time.unscaledDeltaTime * 1000;
                if (_gcRecorder.Valid)
                {
                    long allocated = _gcRecorder.LastValue;
                    _gcBytes += allocated;
                    _gcObserved |= allocated > 0;
                }
            }
            if (!_fxBegun)
            {
                // 竞技场在服务开局前就被取出（例如自动化先取池）时，第一帧补做初始化。
                BeginCombatFx(service);
            }
            if (_warmTarget > 0 || _warmHeld > 0 || _firstTarget > 0)
            {
                WarmFeedbackSlice(service);
            }
            // 顺序有讲究：先读死亡回执，SyncPieces 才知道消失的棋子该溶解；出生视图要在画批量网格前确定，网格才知道隐藏谁。
#if REV_HORDE_RENDER_CHECKS
            long deathStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            ReadDeaths(service);
#if REV_HORDE_RENDER_CHECKS
            _interval.DeathTicks = System.Diagnostics.Stopwatch.GetTimestamp() - deathStart;
#endif
            SyncPieces(service);
            // 死亡回执和棋盘移除在服务的同一步里发生，本帧没对上的编号（视图还没加载出来）不再保留。
            _dyingIds.Clear();
            // 本帧只采样一次已完成的逻辑状态。独立出生视图和两张网格共用同一姿态。
            EndlessHordeComponents horde = service.Horde;
            double now = Time.timeAsDouble;
            bool hordeChanged = _hordePresentation.Capture(horde, run, now);
            float hordeBlend = _hordePresentation.Blend(now);
            UpdateCombatFx(service, hordeChanged, hordeBlend);
            UpdateHordeAndSupportEffects(service, atlasReady, hordeChanged, hordeBlend, sampling);
#if UNITY_EDITOR
            PumpRenderProbe();
#endif
#if UNITY_EDITOR
            if (sampling)
            {
                SampleLocalEffects();
            }
#endif
            UpdatePlacement(service);
            UpdateCardUpgradeVisual(service);
            UpdateHeart(service);
            if (run.shake)
            {
                _shakeBoost = Mathf.MoveTowards(_shakeBoost, 0, Time.unscaledDeltaTime * .5f);
                _shakeOffset = Mathf.Sin(Time.unscaledTime * 62) * _shakeBoost;
            }
            else
            {
                // 本帧镜头回中，同时清掉旧的震幅；重新开启后只响应该次开启之后的新事件。
                _shakeOffset = _shakeBoost = 0f;
            }
            EndlessUnit boss = service.BossUnit();
            UpdateBossFx(service, Time.unscaledDeltaTime);
            BindBossArt(service, boss);
            UpdateLandscape(run, _hordePresentation.BackgroundTime(now));
            _gridProperties.SetVector(ShockId, _shock);
            _gridProperties.SetFloat("_Clock", run.seconds);
            _gridProperties.SetFloat("_Heart", run.heart / EndlessConfig.Value("HeartHp"));
            _gridProperties.SetVector("_GateWarning", new Vector4(run.gateWarnings[0] > 0 ? 1 : 0, run.gateWarnings[1] > 0 ? 1 : 0, run.gateWarnings[2] > 0 ? 1 : 0, run.gateWarnings[3] > 0 ? 1 : 0));
            Vector4 breaker = new Vector4(-10, -10, 0, 0);
            for (int i = 0; i < service.Units.Count; i++)
            {
                var u = service.Units[i];
                if (u.BreakEyeAt > 0)
                {
                    var victim = service.Board.FindPiece(u.BreakEyeTarget);
                    if (victim != null)
                    {
                        breaker = new Vector4(victim.Pos.X, victim.Pos.Y, 1, 0);
                    }
                }
            }
            _gridProperties.SetVector("_BreakCell", breaker);
            FitArenaCamera();
            gridRenderer.SetPropertyBlock(_gridProperties);
            backgroundRenderer.SetPropertyBlock(_backgroundProperties);
            if (!CrossingActive && Input.GetMouseButtonDown(0) && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
            {
                Vector3 world = _camera.ScreenToWorldPoint(Input.mousePosition);
                service.ClickCell(Mathf.RoundToInt(world.x), Mathf.RoundToInt(world.y));
            }
            Ready = _pieces.Count == service.Units.Count && _pending.Count == 0 && atlasReady && HeartReady;
#if REV_HORDE_RENDER_CHECKS
            _interval.End();
#endif
        }

        /// <summary>让格子换色和背景保护共用真实棋盘屏幕矩形。缓冲像素、安全区或相机宽高变化时重算静态构图。</summary>
        private void FitArenaCamera()
        {
            if (_camera == null)
            {
                return;
            }
            if (!_camera.orthographic)
            {
                _camera.orthographic = true;
            }
#if REV_HORDE_RENDER_CHECKS
            _arenaCameraFrames++;
#endif
            var pixels = new Vector2Int(_camera.pixelWidth, _camera.pixelHeight);
            Rect safe = RevGame.UI.GameBattleLayout.SafeViewport();
            float aspect = _camera.aspect;
            if (_arenaLayoutPixels != pixels || !_arenaLayoutSafe.Equals(safe) || !_arenaLayoutAspect.Equals(aspect))
            {
                _arenaLayoutPixels = pixels;
                _arenaLayoutSafe = safe;
                _arenaLayoutAspect = aspect;
                Rect viewport = RevGame.UI.GameBattleLayout.FitBoardViewport(pixels, safe);
                _arenaLayoutSize = 6.4f / viewport.height;
                float viewHeight = _arenaLayoutSize * 2f;
                _arenaLayoutWidth = viewHeight * aspect;
                Vector2 offset = (Vector2.one * .5f - viewport.center) * viewHeight;
                _arenaLayoutCenter = new Vector2(4 + offset.x * aspect, 4 + offset.y);
                float height = Mathf.Max(viewHeight, _arenaLayoutWidth / (16f / 9f));
                _arenaLayoutBackgroundScale = new Vector3(height * (16f / 9f), height, 1);
                // 先保留中心与宽高，提交时再应用震动和半宽，沿用原有减法顺序。
                _arenaLayoutBoard = new Vector4(viewport.center.x, viewport.center.y, 9f / _arenaLayoutWidth, 9f / viewHeight);
#if REV_HORDE_RENDER_CHECKS
                _arenaLayoutBuilds++;
#endif
            }

            if (!_camera.orthographicSize.Equals(_arenaLayoutSize))
            {
                _camera.orthographicSize = _arenaLayoutSize;
            }
            Transform cameraTransform = _camera.transform;
            var targetCamera = new Vector3(_arenaLayoutCenter.x + _shakeOffset, _arenaLayoutCenter.y, -10);
            if (!cameraTransform.position.Equals(targetCamera))
            {
                cameraTransform.position = targetCamera;
            }
            Transform backdrop = backgroundRenderer.transform;
            if (!backdrop.localScale.Equals(_arenaLayoutBackgroundScale))
            {
                backdrop.localScale = _arenaLayoutBackgroundScale;
            }
            Vector3 cameraPosition = cameraTransform.position;
            Vector3 backgroundPosition = backdrop.position;
            var targetBackground = new Vector3(cameraPosition.x - _shakeOffset, cameraPosition.y, backgroundPosition.z);
            if (!backgroundPosition.Equals(targetBackground))
            {
                backdrop.position = targetBackground;
            }

            // 震动时继续逐帧更新保护区。画幅和位置都稳定时沿用参数块中的原值。
            Vector4 board = _arenaLayoutBoard;
            board.x = board.x - _shakeOffset / _arenaLayoutWidth - board.z * .5f;
            board.y -= board.w * .5f;
            if (!_arenaSubmittedBoard.Equals(board))
            {
                _arenaSubmittedBoard = board;
                _backgroundProperties.SetVector(BackgroundBoardId, board);
                _gridProperties.SetVector(BackgroundBoardId, board);
            }
        }
        /// <summary>按场内名单位置缓存已交付的驻守棋。外场、领主和敌人始终走完整表现同步。</summary>
        private struct StationaryStamp
        {
            /// <summary>本次租约的视图，用于检查锁定和驻眼是否被演出改变。</summary>
            internal PieceView View;
            /// <summary>升星换绑的只读定义。</summary>
            internal RevGame.Data.PieceDef Definition;
            /// <summary>上次交付的左下角。</summary>
            internal BoardPos Position;
            /// <summary>位置计算所需的棋子边长。</summary>
            internal int Size;
            /// <summary>上次交付的血量比例。</summary>
            internal float Health;
        }

        /// <summary>普通九路棋盘只缓存前八十一槽。超出容量继续走原同步。</summary>
        private readonly StationaryStamp[] _stationary = new StationaryStamp[81];
        /// <summary>图集换代后重新核对视图，不延用旧的稳定判断。</summary>
        private int _stationaryAtlas = -1;
#if REV_HORDE_RENDER_CHECKS
        /// <summary>本次场地实际跳过的稳定同步次数。</summary>
        private long _stationarySkips;
#endif

        /// <summary>成员变化时核对退场，每帧仍读当前模型并处理迟到的视图、生命变化、换位与原位升星。</summary>
        private void SyncPieces(EndlessService service)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Endless.Arena.SyncPieces");
#endif
            var roster = (service.Units, service.Units.RosterVersion);
            if (_syncedRoster != roster || _stationaryAtlas != GameSpriteAtlasService.BindingVersion)
            {
                Array.Clear(_stationary, 0, _stationary.Length);
                _stationaryAtlas = GameSpriteAtlasService.BindingVersion;
            }
            if (_syncedRoster != roster)
            {
                _remove.Clear();
                foreach (var pair in _pieces)
                {
                    if (service.Find(pair.Key) == null)
                    {
                        // 死亡回执已在本帧读完，退场仍按原视图顺序区分阵亡和合成。
                        RetirePieceView(pair.Key, pair.Value);
                        _remove.Add(pair.Key);
                    }
                }
                for (int i = 0; i < _remove.Count; i++)
                {
                    _pieces.Remove(_remove[i]);
                }
                _syncedRoster = roster;
            }
            for (int i = 0; i < service.Units.Count; i++)
            {
                var unit = service.Units[i];
                var p = unit.Piece;
                bool stable = i < _stationary.Length && p.Side == GameSide.Player && !unit.Outside && !p.IsBoss;
                if (stable)
                {
                    ref var last = ref _stationary[i];
                    // 只比较模型值与视图托管标记。仍由视图自行逐帧采样动画、位移和材质。
                    if (ReferenceEquals(last.Definition, p.Def) && last.Position == p.Pos && last.Size == p.Size &&
                        last.Health == p.HpRatio && !ReferenceEquals(last.View, null) && last.View.PieceId == p.Id &&
                        last.View.IsLockedVisual == p.IsLocked && last.View.IsEyeGarrisonVisual == p.IsEyeGarrison)
                    {
#if REV_HORDE_RENDER_CHECKS
                        _stationarySkips++;
#endif
                        continue;
                    }
                }
                else if (i < _stationary.Length)
                {
                    _stationary[i] = default;
                }
                if (!_pieces.TryGetValue(p.Id, out PieceView view))
                {
                    if (!_pending.Contains(p.Id))
                    {
                        RequestPiece(p.Id);
                    }
                    continue;
                }
                SyncPieceView(view, unit, service.ActorPosition(unit), false);
                if (stable)
                {
                    _stationary[i] = new StationaryStamp
                    {
                        View = view, Definition = p.Def, Position = p.Pos, Size = p.Size, Health = p.HpRatio
                    };
                }
            }
        }
        /// <summary>异步取池后再查当前演员。过期或已阵亡就归还，成功时用最新位置、星级和生命初始化。</summary>
        private void RequestPiece(int id)
        {
            _pending.Add(id);
            int version = _generation;
            GamePoolRequests.GetAsync<PieceView>(view =>
            {
                if (!_active || version != _generation)
                {
                    if (view != null)
                    {
                        RevPool.Return(view);
                    }
                    return;
                }
                _pending.Remove(id);
                if (view == null)
                {
                    Error = "棋子预制体加载失败";
                    return;
                }
                var service = RevServices.GetRequired<EndlessService>();
                EndlessUnit unit = service.Find(id);
                if (unit == null)
                {
                    // 加载期间已经阵亡或被合掉：不画一颗不存在的棋子。
                    RevPool.Return(view);
                    _dyingIds.Remove(id);
                    return;
                }
                _pieces[id] = view;
                SyncPieceView(view, unit, service.ActorPosition(unit), true);
                // 新落子、援军、入侵者进盘，都和六章落子一样从身体里烧起来。
                PlayPieceBirth(view);
            }
            , transform);
        }
        /// <summary>提交敌潮身体和血条的变化数据。CPU 大段顶点准备可与同帧光环及盾牌更新并行。</summary>
        private void UpdateHordeAndSupportEffects(EndlessService service, bool atlasReady, bool sampleChanged, float blend, bool sampling)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            // 单列敌潮和帮手的批量准备，等待工作线程时由更内层的区段计时。
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Endless.Horde.Submit");
#endif
            int atlas = atlasReady ? _bindingVersion : -1;
            Rect viewport = HordeViewport();
            bool appearanceChanged = sampleChanged || _hordeLayoutDirty || _hordeDrawAtlas != atlas || !_hordeViewport.Equals(viewport);
            _hordeViewport = viewport;
            if (appearanceChanged)
            {
                RebuildHordeBatches(service.Horde, service.Run, atlasReady);
                _hordeDrawAtlas = atlas;
                _hordeLayoutDirty = false;
            }
            // 等图集时身体会沿用上一份完整网格。保持其旧顶点约定，直到新图和新几何能一起提交。
            bool onGpu = atlasReady ? ShouldInterpolateHordeOnGpu() : _hordeInterpolatesOnGpu;
            bool submit = appearanceChanged || _hordeDrawBlend != blend || onGpu != _hordeInterpolatesOnGpu;
            if (submit && atlasReady && !onGpu)
            {
                int minimum = HordeCpuJobMinimum();
                if (_hordeQuadCount >= minimum)
                {
                    _hordeBatch.PrepareCpuPositions(_hordeQuadCount, blend, minimum);
                }
            }
            try
            {
                UpdateAuras(service);
                UpdateGuard(service, sampling);
            }
            finally
            {
                // 作业在场景提交 Mesh 前收回，即使其他效果更新出错也不把它留到下一帧。
                if (submit)
                {
                    if (atlasReady)
                    {
                        // 图集页异步绑定期间沿用上一张完整网格。新页可画后，位置和外观一起切换。
                        _hordeBatch.Submit(_hordeQuadCount, blend, appearanceChanged, onGpu);
#if REV_HORDE_RENDER_CHECKS
                        _hordeCpuJobSubmissions += _hordeBatch.LastUsedCpuJobs ? 1 : 0;
#endif
                    }
                    _barBatch.Submit(HordeBarCount, blend, appearanceChanged, onGpu);
                    SetHordeGpuMaterial(onGpu);
                    if (onGpu)
                    {
                        SetHordeGpuBlend(blend, atlasReady);
                    }
                    _hordeDrawBlend = blend;
                }
            }
#if REV_HORDE_RENDER_CHECKS
            if (sampling)
            {
                int quads = (atlasReady ? _hordeBatch.SubmittedCount : 0) + HordeBarCount;
                _hordeWholeVertexBytes += quads * (EndlessQuadBatch.PositionBytesPerQuad + EndlessQuadBatch.AppearanceBytesPerQuad);
                if (submit)
                {
                    _hordePositionBytes += (atlasReady ? _hordeBatch.LastPositionBytes : 0) + _barBatch.LastPositionBytes;
                    _hordeAppearanceBytes += (atlasReady ? _hordeBatch.LastAppearanceBytes : 0) + _barBatch.LastAppearanceBytes;
                }
                _hordeGpuFrames += onGpu && quads > 0 ? 1 : 0;
                _hordeCaptures += sampleChanged ? 1 : 0;
                _hordeInterpolatedFrames += blend > 0f && blend < 1f && quads > 0 ? 1 : 0;
            }
#endif
        }

        /// <summary>当前正交画幅在棋盘坐标中的保守矩形，空值表示按原路径提交。</summary>
        private Rect _hordeViewport;
        /// <summary>当前批次完全位于视口外的敌人数量，不影响存活名单。</summary>
        private int _culledHorde;
#if UNITY_EDITOR
        /// <summary>隔离对照时允许关闭裁剪，场地回池自动复位。</summary>
        private bool _fullHordeForCheck;

        /// <summary>固定前一百二十名杂兵到屏外，其余保持原坐标。仅改变隔离造局，true 开启裁剪。</summary>
        public string CompareViewport(EndlessService service, bool cull)
        {
            if (!service.Isolated || service.Run?.phase != EndlessPhase.Formation || service.Horde.ActiveCount != 480 ||
                _renderProbe != null || AuraCount != 24)
            {
                throw new InvalidOperationException("需要隔离密集渲染造局");
            }
            for (int i = 0; i < 120; i++)
            {
                var actor = service.Horde[i];
                actor.x = actor.gate == 0 ? -24 : 32;
                service.Horde[i] = actor;
            }
            _fullHordeForCheck = !cull;
            _hordeLayoutDirty = true;
            return cull ? "cull" : "full";
        }
#endif

        /// <summary>只裁剪单正交相机和原坐标系，留出整个震屏范围。窗口变化强制重交静止批次。</summary>
        private Rect HordeViewport()
        {
#if UNITY_EDITOR
            if (_fullHordeForCheck)
            {
                return default;
            }
#endif
            if (_arenaLayoutSize <= 0 || _camera == null || !_camera.orthographic || Camera.allCamerasCount != 1 ||
                _camera.transform.rotation != Quaternion.identity || _arenaLayoutPixels != new Vector2Int(_camera.pixelWidth, _camera.pixelHeight) ||
                !_camera.aspect.Equals(_arenaLayoutAspect) || !hordeRenderer.localToWorldMatrix.isIdentity ||
                !hpBarRenderer.localToWorldMatrix.isIdentity)
            {
                return default;
            }
            // 布局中心不跟随瞬时震动。额外四分之一格覆盖最大震幅与边界舍入。
            float width = _arenaLayoutWidth + .5f;
            float height = _arenaLayoutSize * 2 + .5f;
            return new Rect(_arenaLayoutCenter.x - width * .5f, _arenaLayoutCenter.y - height * .5f, width, height);
        }

        /// <summary>两个插值端点都在同一侧外面才跳过。上沿包括领主最大血条偏移，四边都保留身体半径。</summary>
        private static bool OutsideHordeViewport(Rect view, Vector2 from, Vector2 to, bool boss)
        {
            float half = boss ? .8f : HordeQuadHalf;
            float scale = boss ? 2.2f : 1f;
            float horizontal = Mathf.Max(half, BarHalfWidth * scale);
            float above = Mathf.Max(half, BarOffset * scale + BarHalfHeight * (boss ? 1.5f : 1f));
            return Mathf.Max(from.x, to.x) + horizontal < view.xMin || Mathf.Min(from.x, to.x) - horizontal > view.xMax ||
                Mathf.Max(from.y, to.y) + above < view.yMin || Mathf.Min(from.y, to.y) - half > view.yMax;
        }

        /// <summary>按活动槽原顺序排布身体和血条。只在新样本或绘制归属变更时重建，保留原透明排序。</summary>
        private void RebuildHordeBatches(EndlessHordeComponents horde, EndlessRun run, bool atlasReady)
        {
            int frame = (int)(run.seconds * 5) % _frames.Length;
            if (atlasReady)
            {
                BindHordeTexture(_frames[frame].texture);
            }
#if UNITY_EDITOR
            // 外观仅依赖当前序列帧。插值的两个端点同时偏移，保持每个有效纹素和原枢轴的位置。
            Rect crop = _cropFrames == null ? default : _cropFrames[frame];
            Vector4 clipped = default;
            if (_cropFrames != null && atlasReady)
            {
                Vector4 uv = _frameUvs[frame];
                clipped = new Vector4(Mathf.Lerp(uv.x, uv.z, crop.xMin), Mathf.Lerp(uv.y, uv.w, crop.yMin),
                    Mathf.Lerp(uv.x, uv.z, crop.xMax), Mathf.Lerp(uv.y, uv.w, crop.yMax));
            }
#endif
            int active = horde.ActiveCount;
            int visible = 0;
            int bars = 0;
            _culledHorde = 0;
            for (int cursor = 0; cursor < active; cursor++)
            {
                int slot = horde.ActiveSlot(cursor);
                // 出生视图接管时同时隐藏网格身体、血条，避免重复绘制。
                if (HordeDrawnByView(slot))
                {
                    continue;
                }
                ref readonly EndlessHorde h = ref _hordePresentation.Read(slot);
                Vector2 from = _hordePresentation.Position(slot, 0f);
                Vector2 to = new Vector2(h.x, h.y);
                bool boss = h.kind >= 6;
                if (_hordeViewport.width > 0 && OutsideHordeViewport(_hordeViewport, from, to, boss))
                {
                    _culledHorde++;
                    continue;
                }
                if (atlasReady)
                {
                    float half = boss ? .8f : HordeQuadHalf;
#if UNITY_EDITOR
                    if (_cropFrames != null)
                    {
                        Vector2 offset = (crop.center * 2 - Vector2.one) * half;
                        _hordeBatch.Write(visible++, from + offset, to + offset, half * crop.width, half * crop.height, -.3f, clipped, HordeColor(h, run.seconds));
                    }
                    else
#endif
                    {
                        _hordeBatch.Write(visible++, from, to, half, half, -.3f, _frameUvs[frame], HordeColor(h, run.seconds));
                    }
                }
                if (h.hp < h.maxHp && h.maxHp > 0)
                {
                    WriteHordeBar(bars++, from, to, h, boss);
                }
            }
            _hordeQuadCount = visible;
            HordeBarCount = bars;
        }

        /// <summary>按最近逻辑秒取原有状态颜色。金色为献祭潮，绿色为毒囊，冰冻和灼烧沿用原优先级。</summary>
        private static Color HordeColor(in EndlessHorde horde, float seconds)
        {
            Color color = horde.frozenUntil > seconds ? Palette[4] : horde.burnUntil > seconds ? new Color(1, .55f, .25f)
                : horde.pustule ? new Color(.45f, 1, .35f) : horde.surge ? new Color(1, .84f, .3f) : Color.white;
            if (horde.kind > 0 && !horde.surge && horde.frozenUntil <= seconds && horde.burnUntil <= seconds)
            {
                color = horde.kind >= 5 ? new Color(1, .35f, .4f) : horde.kind == 3 ? Palette[3] : horde.kind == 4 ? Palette[2] : Color.white;
            }
            return color;
        }

        /// <summary>动画换到不同图集页或本局首次绑定时提交属性。Uv 会由 UpdateHorde 按同一帧同步。</summary>
        private void BindHordeTexture(Texture texture)
        {
            if (_hordeTexture == texture)
            {
                return;
            }
            _hordeTexture = texture;
            _hordeProperties.SetTexture(HordeTextureId, texture);
            hordeRenderer.SetPropertyBlock(_hordeProperties);
        }
        /// <summary>停止换景并清掉诊断覆盖和镜头震幅，恢复 CPU 材质。保留竞技场下次要用的网格。</summary>
        public void OnPoolReturn()
        {
            if (!_active)
            {
                return;
            }
            _active = false;
            ReleaseLandscape();
            _shakeOffset = _shakeBoost = 0f;
            _hordePresentation?.Reset();
            _hordeBatch?.Submit(0);
            _hordeBatch?.ReleaseCpuPositions();
            _barBatch?.Submit(0);
            SetHordeGpuMaterial(false);
#if REV_HORDE_RENDER_CHECKS
            _forceHordeGpuInterpolation = null;
            _forceHordeCpuJobs = null;
            if (_hordeBatch != null)
            {
                _hordeBatch.ForceFullUploadForChecks = false;
            }
            if (_barBatch != null)
            {
                _barBatch.ForceFullUploadForChecks = false;
            }
#endif
            _hordeProperties?.Clear();
            _barGpuProperties?.Clear();
            _hordeTexture = null;
            if (hordeRenderer != null)
            {
                hordeRenderer.SetPropertyBlock(null);
            }
            if (hpBarRenderer != null)
            {
                hpBarRenderer.SetPropertyBlock(null);
            }
            if (_gcRecorder.Valid)
            {
                _gcRecorder.Dispose();
            }
            ReleaseBossFx();
#if UNITY_EDITOR
            _cropFrames = null;
            _fullHordeForCheck = false;
            _renderProbe?.Dispose();
            _renderProbe = null;
            ProbeResult = null;
#endif
            ReleaseCombatFx();
            ReleaseFeel();
            ReleaseGuard();
            ResetPlacement();
            ResetCardUpgradeVisual();
            _generation++;
            foreach (var pair in _pieces)
            {
                RevPool.Return(pair.Value);
            }
            _pieces.Clear();
            Array.Clear(_stationary, 0, _stationary.Length);
#if REV_HORDE_RENDER_CHECKS
            _stationarySkips = 0;
#endif
            _syncedRoster = default;
            _pending.Clear();
            Ready = false;
        }
        /// <summary>竞技场真正销毁时释放 GPU 专用材质与自建 Mesh。低能力设备没有这些专用材质。</summary>
        private void OnDestroy()
        {
            OnPoolReturn();
            if (_hordeBatch != null)
            {
                Destroy(_hordeBatch.Mesh);
            }
            ReleaseHordeGpuMaterials();
            DestroyFeelMeshes();
            DestroyGuardMeshes();
            DestroyCardUpgradeMesh();
        }
#if UNITY_EDITOR
        /// <summary>只在整帧采样窗口内累计四批实际 API 写入和旧画法的同帧数基线，不包含按需出现的升星环。</summary>
        private void SampleLocalEffects()
        {
            int bytes = _auraBatch.LastUploadBytes + _orbitBatch.LastUploadBytes + _bubbleBatch.LastUploadBytes + _thrustBatch.LastUploadBytes;
            _effectUploadBytes += bytes;
            _effectWholeBytes += _auraBatch.FullUploadBytes + _orbitBatch.FullUploadBytes + _bubbleBatch.FullUploadBytes + _thrustBatch.FullUploadBytes;
            _effectDrawnQuads += _auraBatch.DrawnCount + _orbitBatch.DrawnCount + _bubbleBatch.DrawnCount + _thrustBatch.DrawnCount;
            if (bytes == 0)
            {
                _effectNoUploadFrames++;
            }
        }
#endif

#if REV_HORDE_RENDER_CHECKS
        /// <summary>回读实际插值路线、上传模式和累计字节，口径是传给 Unity 网格接口的数据。</summary>
        internal object HordePresentationMetrics()
        {
            return new Dictionary<string, object>
            {
                ["positionBytes"] = _hordePositionBytes, ["appearanceBytes"] = _hordeAppearanceBytes,
                ["wholeVertexBytesAtSameQuadCounts"] = _hordeWholeVertexBytes,
                ["captures"] = _hordeCaptures, ["interpolatedFrames"] = _hordeInterpolatedFrames,
                ["gpuFrames"] = _hordeGpuFrames, ["gpuInterpolation"] = _hordeInterpolatesOnGpu,
                ["gpuAvailable"] = _hordeGpuMaterial != null && _barGpuMaterial != null,
                ["cpuJobWorkersAvailable"] = EndlessQuadBatch.HasCpuJobWorkers,
                ["cpuJobMode"] = _forceHordeCpuJobs.HasValue ? (_forceHordeCpuJobs.Value ? "jobs" : "main") : "auto",
                ["cpuJobSubmissions"] = _hordeCpuJobSubmissions,
                ["uploadMode"] = _hordeBatch?.ForceFullUploadForChecks == true ? "full" : "changed",
                ["bodyQuads"] = _hordeQuadCount, ["barQuads"] = HordeBarCount
            };
        }
#endif

        /// <summary>查询时才排序帧样本。整帧计时与提交到网格接口的数据分别记录。</summary>
        public object Metrics()
        {
            float[] sorted = new float[_frameCount];
            Array.Copy(_frameSamples, sorted, _frameCount);
            Array.Sort(sorted);
            float seconds = 0;
            int over33Ms = 0;
            for (int i = 0; i < sorted.Length; i++)
            {
                seconds += sorted[i] / 1000;
                if (sorted[i] > 1000f / 30f)
                {
                    over33Ms++;
                }
            }
            return new Dictionary<string, object>
            {
                ["samples"] = _frameCount, ["seconds"] = seconds,
                ["p95Ms"] = sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * .95f))],
                ["p99Ms"] = sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * .99f))],
                ["maxMs"] = sorted.Length == 0 ? 0 : sorted[sorted.Length - 1],
                ["over33Ms"] = over33Ms,
                ["gcCounterObservedPositive"] = _gcObserved, ["gcBytesPerSecond"] = seconds > 0 ? _gcBytes / seconds : 0,
                ["scope"] = Application.isEditor ? "Unity Editor同期整帧，包含编辑器开销" : "Android Player同期整帧",
#if REV_HORDE_RENDER_CHECKS
                ["longestGapMs"] = _interval.GapMs,
                ["gapArenaUpdateMs"] = _interval.ArenaMs,
                ["gapEndFrame"] = _interval.Frame,
                ["gapGcCollections"] = _interval.Collections,
                ["largestBatchCount"] = _interval.LargestBatchCount,
                ["batchSpawnMs"] = _interval.BatchSpawnMs,
                ["batchDeathsMs"] = _interval.BatchDeathsMs,
                ["batchArenaMs"] = _interval.BatchArenaMs,
                ["warmPeak"] = _warmPeak,
                ["warmHeld"] = _warmHeld,
                ["warmMaxMs"] = _warmMaxMs,
                ["peakUpdateMs"] = _interval.PeakUpdateMs,
                ["peakUpdateFrame"] = _interval.PeakUpdateFrame,
                ["peakSpawnMs"] = _interval.PeakSpawnMs,
                ["peakSpawnFrame"] = _interval.PeakSpawnFrame,
                ["peakSpawnCount"] = _interval.PeakSpawnCount,
                ["peakSpawnArenaMs"] = _interval.PeakSpawnArenaMs,
                ["peakSpawnGapMs"] = _interval.PeakSpawnGapMs,
                ["hordePresentation"] = HordePresentationMetrics(),
#endif
#if UNITY_EDITOR
                ["slowFrames"] = _frameChecks.Snapshot(),
                ["guardSelection"] = GuardSelectionMetrics(),
                ["localEffects"] = new Dictionary<string, object>
                {
                    ["dynamicBytes"] = _effectUploadBytes,
                    ["fullBytesAtSameFrameCount"] = _effectWholeBytes,
                    ["drawnQuads"] = _effectDrawnQuads,
                    ["noUploadFrames"] = _effectNoUploadFrames
                }
#endif
            };
        }
    }
}
