// ============================================================
// BossSkillFxView.cs —— Boss 技能特效：一个池对象播放“一次预警”或“一段命中”。
//
// 【职责边界】
// 伤害早已在 BattleService 里结算完，这里只把 BossSkillInfo 快照画出来：
// 预警圈、准星、激光、炸弹、火球、冲击波、传送门、漩涡……动画结束自己回池。
// 本类绝不读写血量、占格，也不保存 Piece 引用——快照里只有坐标和编号。
//
// 【怎么画】
// · 一个池对象有一张固定容量的棋盘网格，独立形态使用过场分帧预建的 SpriteRenderer；
// · 每个“片”共享同一个材质 BossSkill.mat，通过 MaterialPropertyBlock 设置自己的
//   模式（_Mode）、进度（_Progress）、颜色（_Tint）——不克隆材质；
// · DOTween 负责缩放、移动、旋转和淡出。同一批格面共享一次提交，片元偏移由棋盘格距提供。
//
// 【和框架的关系】
// RevPool 负责创建/复用（[RevPoolPrefab]），IRevPoolable 的 OnPoolReturn 里 Kill 动画、隐藏所有片，
// 防止上一次的残影带到下一次。BoardView 负责“什么时候取一个来播”和“换回合时全部收回”。
// ============================================================
using System;
using RevGame.Battle;
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using Revolution;
using UnityEngine;
using UnityEngine.Sprites;

namespace RevGame.View
{
    /// <summary>把一次 Boss 或能量炸弹快照画成池化特效，动画完成或战斗退出后由调用方收回。</summary>
    [RevPoolPrefab(RevResPath.Effects_Combat, "BossSkillFx", Group = RevResGroup.Battle)]
    public sealed partial class BossSkillFxView : MonoBehaviour, IRevPoolable, IRevFrameWork
    {
        /// <summary>Shader 的效果模式；数值必须与 BossSkill.shader 里的分支一致。</summary>
        private enum FxMode
        {
            /// <summary>表示特效模式的预警取值。</summary>
            Telegraph = 0,
            /// <summary>表示特效模式的 Shockwave 取值。</summary>
            Shockwave = 1,
            /// <summary>表示特效模式的激光取值。</summary>
            Laser = 2,
            /// <summary>表示特效模式的爆炸取值。</summary>
            Explosion = 3,
            /// <summary>表示特效模式的精灵图取值。</summary>
            Sprite = 4,
            /// <summary>表示特效模式的 Portal 取值。</summary>
            Portal = 5,
            /// <summary>表示特效模式的吸取取值。</summary>
            Drain = 6,
            /// <summary>表示特效模式的 Colored 激光取值。</summary>
            ColoredLaser = 7,
            /// <summary>表示特效模式的魔法 Orb 取值。</summary>
            MagicOrb = 8,
            /// <summary>表示特效模式的能量炸弹取值。</summary>
            EnergyBomb = 9,
            // 10~15保留给六章专属元素场；16~24让新增通用招式有明确图形，避免全都只剩小粒子。
            Meteor = 16,
            /// <summary>表示特效模式的十字取值。</summary>
            Cross = 17,
            /// <summary>表示特效模式的霜冻取值。</summary>
            Frost = 18,
            /// <summary>表示特效模式的闪电取值。</summary>
            Lightning = 19,
            /// <summary>表示特效模式的中毒取值。</summary>
            Poison = 20,
            /// <summary>表示特效模式的火焰取值。</summary>
            Flame = 21,
            /// <summary>表示特效模式的冰霜取值。</summary>
            Ice = 22,
            /// <summary>表示特效模式的重力取值。</summary>
            Gravity = 23,
            /// <summary>表示特效模式的末日取值。</summary>
            Doom = 24,
            /// <summary>从原画武器挂点射出的短尾迹。只在首段释放借一个片。</summary>
            WeaponWake = 25,
        }
        /// <summary>保存能量炸弹，供战斗表现读取。</summary>
        [Header("能量巨大：炸弹轮廓素材（Lorc CC BY 3.0）")]
        [SerializeField] private Sprite energyBomb;
        /// <summary>保存 extended 精灵图的一组值，由战斗表现按索引使用。</summary>
        [Header("新增九种技能的Kenney CC0效果图，按技能9~17顺序")]
        [SerializeField] private Sprite[] extendedSprites;
        /// <summary>战斗表现为材质使用的材质。</summary>
        [Header("共享材质（BossSkill.mat）：所有片共用，逐片参数走 MaterialPropertyBlock")]
        [SerializeField] private Material material;
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>实际炸弹和 Boss 特效使用的同一份材质，让过场按这个引用准备网页驱动程序。</summary>
        internal Material BrowserSkillMaterial => material;
#endif
        /// <summary>保存辉光，供战斗表现读取。</summary>
        [Header("中心光晕 / 通用特效底图（Glow）")]
        [Tooltip("用于环绕激光蓄力的中心光，以及预警区、冲击波、爆炸、传送门和汲取效果的底图。建议使用居中光晕 Sprite；部分外观由 Shader 生成，换图不等于替换整个效果。")]
        [SerializeField] private Sprite glow;

        /// <summary>保存光圈，供战斗表现读取。</summary>
        [Header("暗红魔法球 / 弹幕网格底图（Ring）")]
        [Tooltip("用于弹幕蓄力和飞行阶段。建议保留完整、居中的圆形 Sprite 网格；球体、裂纹和光环由 Shader 生成，仅换这张图不能直接替换魔法球外观。")]
        [SerializeField] private Sprite ring;

        /// <summary>保存符文，供战斗表现读取。</summary>
        [Header("召唤蓄力法阵（Rune）")]
        [Tooltip("用于召唤技能蓄力时，Boss 脚下放大并旋转的法阵。可替换为居中的圆形符文 / 魔法阵 Sprite。")]
        [SerializeField] private Sprite rune;

        /// <summary>保存火花，供战斗表现读取。</summary>
        [Header("火花预留贴图（Spark，当前未使用）")]
        [Tooltip("当前技能播放逻辑未使用此字段，替换它不会改变现有特效。")]
        [SerializeField] private Sprite spark;

        /// <summary>保存光束，供战斗表现读取。</summary>
        [Header("狙击 / 环绕激光 / 汲取光束（Beam）")]
        [Tooltip("用于狙击瞄准与发射、环绕激光预瞄与发射，以及灵魂汲取连线。使用沿图片横向延伸的光束 Sprite；光束颜色和部分形状由 Shader 控制。")]
        [SerializeField] private Sprite beam;

        /// <summary>保存火焰，供战斗表现读取。</summary>
        [Header("轰炸下落火球（Flame）")]
        [Tooltip("用于轰炸命中前从高处落下的火球，不是落地后的爆炸。可替换为火焰 / 火球 Sprite，播放时会旋转 180 度。")]
        [SerializeField] private Sprite flame;

        /// <summary>保存 scorch，供战斗表现读取。</summary>
        [Header("轰炸落地焦痕（Scorch）")]
        [Tooltip("用于轰炸落地后留在棋盘上、逐渐淡出的焦痕。可替换为居中的焦黑印记 / 弹坑 Sprite，显示时会染成深褐色。")]
        [SerializeField] private Sprite scorch;

        /// <summary>保存斩击，供战斗表现读取。</summary>
        [Header("横扫蓄力与命中刀光（Slash）")]
        [Tooltip("用于横扫技能蓄力和施放时，围绕 Boss 旋转、放大的刀光。可替换为居中的弧形斩击 Sprite。")]
        [SerializeField] private Sprite slash;

        /// <summary>保存 twirl，供战斗表现读取。</summary>
        [Header("灵魂汲取蓄力漩涡（Twirl）")]
        [Tooltip("用于灵魂汲取蓄力时，Boss 身上旋转的漩涡。可替换为居中的旋涡 Sprite；目标脚下与命中后的汲取效果由 Glow 配合 Shader 绘制。")]
        [SerializeField] private Sprite twirl;

        /// <summary>保存 smoke，供战斗表现读取。</summary>
        [Header("瞬移出发点烟雾（Smoke）")]
        [Tooltip("用于瞬移爆破蓄力和施放时，Boss 原位置的烟雾。可替换为居中的烟团 Sprite，播放时会旋转或放大淡出。")]
        [SerializeField] private Sprite smoke;

        /// <summary>保存 reticle，供战斗表现读取。</summary>
        [Header("狙击锁定 / 轰炸落点准星（Reticle）")]
        [Tooltip("用于狙击目标处收紧旋转的准星，以及轰炸三个落点的锁定标记。可替换为居中的瞄准框 / 十字准星 Sprite。")]
        [SerializeField] private Sprite reticle;

        /// <summary>保存星级，供战斗表现读取。</summary>
        [Header("通用命中瞬间星芒（Star）")]
        [Tooltip("用于多种技能命中或施放瞬间的闪光，迅速放大再淡出。可替换为居中的星芒 / 闪光 Sprite，显示时使用白色。")]
        [SerializeField] private Sprite star;

        /// <summary>独立片容量覆盖表内最多 32 发弹幕并留出四片装饰。八十一格的容量归格面网格。</summary>
        private const int MaxSlots = 36;
        /// <summary>没有环形弹幕时预留十片，覆盖六道激光、星芒、武器尾迹与环境冲击。</summary>
        private const int RegularWarmSlots = 10;

        /// <summary>用本章实际招式决定每组预热规模。弹幕的发数与技能快照读取同一份表。</summary>
        internal static int WarmSlotCountForChapter(int chapter)
        {
            if (chapter < 1 || chapter > Consts.ChapterCount)
            {
                return MaxSlots;
            }
            if (!BossSkillCatalog.IsUnlocked(BossSkillKind.BulletRing, chapter))
            {
                return RegularWarmSlots;
            }
            int bullets = Mathf.Min(BossSkillCatalog.Get(BossSkillKind.BulletRing).Count, MaxSlots - 4);
            return Mathf.Max(RegularWarmSlots, bullets + 3);
        }

        /// <summary>表现飞行终点越过屏幕最远角；不参与技能合法性和伤害判定。</summary>
        private float FullScreenTravelDistance(Vector3 center)
        {
            float distance = Consts.BoardSize * _cellSize * Mathf.Sqrt(2f);
            Camera camera = Camera.main;

            if (camera != null)
            {
                float depth = camera.WorldToViewportPoint(center).z;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 corner = camera.ViewportToWorldPoint(new Vector3(i % 2, i / 2, depth));
                    distance = Mathf.Max(distance, Vector3.Distance(center, corner));
                }
            }

            return distance + _cellSize;
        }
        /// <summary>地面预警的排序：高于棋盘格（≤6）、低于棋子（≥9），预警画在棋子脚下，不遮挡棋子。</summary>
        private const int GroundOrder = 7;
        /// <summary>命中特效的排序：高于棋子（≤25）、低于伤害飘字（≥89），爆炸盖在棋子上但不挡数字。</summary>
        private const int ImpactOrder = 40;
        /// <summary>狙击光束视觉宽度：原图线宽的2.3倍。只影响显示，不是伤害范围，因此不进玩法表。</summary>
        private const float SnipeLaserWidthScale = 2.3f;
        /// <summary>环绕光束视觉宽度：原图线宽的3倍。预瞄与命中共用倍率，不改变技能判定，因此不进玩法表。</summary>
        private const float LaserSpinWidthScale = 3f;

        /// <summary>缓存着色器属性 _MainTex 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        /// <summary>缓存着色器属性 _Mode 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        /// <summary>缓存着色器属性 _Progress 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int ProgressId = Shader.PropertyToID("_Progress");
        /// <summary>缓存着色器属性 _Tint 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        /// <summary>缓存着色器属性 _Shape 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int ShapeId = Shader.PropertyToID("_Shape");
        /// <summary>缓存着色器属性 _Additive 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int AdditiveId = Shader.PropertyToID("_Additive");
        /// <summary>缓存着色器属性 _FxUV 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int FxUvId = Shader.PropertyToID("_FxUV");
        /// <summary>每次借出的技能使用一组固定图案参数，由共用提交块带给世界片。</summary>
        private static readonly int SkillPatternId = Shader.PropertyToID("_SkillPattern");
        /// <summary>本次 Boss 技能的轮廓、密度和节奏。归池清零，避免能量炸弹沿用上一招。</summary>
        private Vector4 _skillPattern;

        /// <summary>所有片的父节点：放在技能中心，旋转它就能让激光/刀光整体环绕 Boss 转动。</summary>
        private Transform _pivot;
        /// <summary>保存渲染器的一组值，由战斗表现按索引使用。</summary>
        private SpriteRenderer[] _renderers;
        /// <summary>各片的 Shader 效果模式，本次租约由 Take 设定。</summary>
        private FxMode[] _modes;
        /// <summary>各片的 Shader 颜色，本次租约由 Take 设定。</summary>
        private Color[] _tints;
        /// <summary>独立形态当前在 Shader 中的播放进度。</summary>
        private float[] _progress;
        /// <summary>圆形、方形或技能专用外形，构建时间轴时由调用处选定。</summary>
        private float[] _shapes;
        /// <summary>各片的 Shader 叠加系数，零为普通混合，一为纯发光。</summary>
        private float[] _additive;
        /// <summary>写参数用的临时块，全对象复用一个，不在动画每帧分配。</summary>
        private MaterialPropertyBlock _block;
        /// <summary>独立片的实际纹理页，归池时清除本次的引用。</summary>
        private Texture[] _textures;
        /// <summary>实际纹理页上的精灵矩形，换精灵或图集绑定版本时重新取得。</summary>
        private Vector4[] _uvs;
        /// <summary>每个缓存的图集绑定版本；取用新精灵或回池时设为 -1，下一次提交重新绑定。</summary>
        private int[] _bindingVersions;
        /// <summary>保存已创建槽位，供战斗表现读取。</summary>
        private int _createdSlots;
        /// <summary>已经分配出去的片数；每次播放从 0 开始重新分配。</summary>
        private int _used;
        /// <summary>本次播放的时间轴；回池时 Kill(false)，不会触发完成回调。</summary>
        private Sequence _sequence;
        /// <summary>代表招式首击借用的全屏环境片；负一表示当前租约没有这张片。</summary>
        private int _skySlot = -1;
        /// <summary>全屏片正在显示的远征章节，回池后清零，供真实施法验收读取。</summary>
        private int _skyChapter;
        /// <summary>截图所在相机中的真实武器发射点。全屏涟漪从这个点向外传播。</summary>
        private Vector4 _surgeOrigin;
        /// <summary>章节环境材质的战斗模式只由这一个片启用。</summary>
        private static readonly int BattleSurgeId = Shader.PropertyToID("_BattleSurge");
        /// <summary>战斗表现处理时已结束时调用的回调。</summary>
        private Action<BossSkillFxView> _onFinished;


        /// <summary>创建固定网格和缓存。独立 SpriteRenderer 交给过场分帧预热，避免首发时同步创建整组。</summary>
        private void Awake()
        {
            _block = new MaterialPropertyBlock();
            _pivot = new GameObject("pivot").transform;
            _pivot.SetParent(transform, false);
            _renderers = new SpriteRenderer[MaxSlots];
            _modes = new FxMode[MaxSlots];
            _tints = new Color[MaxSlots];
            _progress = new float[MaxSlots];
            _shapes = new float[MaxSlots];
            _additive = new float[MaxSlots];
            _textures = new Texture[MaxSlots];
            _uvs = new Vector4[MaxSlots];
            _bindingVersions = new int[MaxSlots];
            CreateTileBatch();
        }
        /// <summary>
        /// 过场持有本池租约时调用，每批至多 6 片并在 3 毫秒预算后让帧。
        /// 每批结束报告本组已创建渲染节点的比例 0~1。取消时抛出，由持有租约的过场负责归还实例。
        /// </summary>
        public async RevTask WarmSlotsAsync(int slotCount, Func<bool> cancelled, Action<float> progress)
        {
            while (_createdSlots < slotCount)
            {
                if (this == null || cancelled())
                {
                    throw new OperationCanceledException("技能特效分帧预热已取消");
                }
                // 本组必须最终交付，先保留一个必要创建。其余至多五片与同帧其他预热共享剩余额度。
                _warmThrough = Mathf.Min(slotCount, _createdSlots + 6);
                double start = Time.realtimeSinceStartupAsDouble;
                CreateSlot();
                double remainingMs = 3 - (Time.realtimeSinceStartupAsDouble - start) * 1000;
                if (_createdSlots < _warmThrough && remainingMs > 0)
                {
                    RevFrameScheduler.Shared.Run(Time.frameCount, this, 5, remainingMs);
                }

                // 创建完成才记账，下一帧可以先把进度绘到遮挡上，再继续下一批。
                progress?.Invoke(_createdSlots / (float)slotCount);
                await RevTask.Yield();
            }
        }
        /// <summary>本帧提前创建的槽位尾界，下一次调用由持有者重新写入。</summary>
        private int _warmThrough;

        /// <summary>创建一个未启用的节点。显示、预警和命中仍在原来那一帧绑定。</summary>
        bool IRevFrameWork.Step()
        {
            if (_createdSlots < _warmThrough)
            {
                CreateSlot();
            }
            return _createdSlots >= _warmThrough;
        }

        /// <summary>单个Unity组件创建不可拆分；正式过场预热覆盖上限，未经过过场的开发夹具仍能按需兜底。</summary>
        private void CreateSlot()
        {
            var child = new GameObject("fx" + _createdSlots);
            child.transform.SetParent(_pivot, false);
            SpriteRenderer renderer = child.AddComponent<SpriteRenderer>();
            renderer.sharedMaterial = material;
            renderer.enabled = false;
            _renderers[_createdSlots] = renderer;
            _bindingVersions[_createdSlots] = -1;
            _createdSlots++;
        }
        // 每个池租约的坐标系，默认六章棋盘；无尽显式传单位格与零原点。
        private float _cellSize = Consts.CellSize;
        /// <summary>保存棋盘原点，供战斗表现读取。</summary>
        private float _boardOrigin = Consts.BoardOriginOffset;
        /// <summary>实例从池中取出时重置本次使用所需的状态。</summary>
        public void OnPoolGet()
        {
            _cellSize = Consts.CellSize;
            _boardOrigin = Consts.BoardOriginOffset;
            ResetSlots();
        }
        /// <summary>回池：先停动画（不触发完成回调），再隐藏所有片，下一次借出是干净的。</summary>
        public void OnPoolReturn()
        {
            Sequence previous = _sequence;
            _sequence = null;
            previous?.Kill(false);
            _onFinished = null;
            _skillPattern = Vector4.zero;
            ResetSlots();
        }
        /// <summary>
        /// 播放一次 Boss 技能特效。
        /// </summary>
        /// <param name="info">技能快照（坐标与段数都来自服务，不会是过期对象）。</param>
        /// <param name="telegraph">true = 蓄力预警；false = 第 info.Index 段命中。</param>
        /// <param name="onFinished">动画完整播完时回调，由 BoardView 负责回池。</param>
        /// <param name="cellSize">当前棋盘每格的世界宽度。</param>
        /// <param name="boardOrigin">当前棋盘的原点偏移。</param>
        /// <param name="chapter">远征主将的实际章节，无尽模式使用默认零。</param>
        /// <param name="muzzle">释放瞬间武器在世界中的位置。未提供时保留原技能几何。</param>
        /// <param name="sky">当前章的环境材质。只有代表技能首段使用它，租约仍归所属章节。</param>
        public void Play(BossSkillInfo info, bool telegraph, Action<BossSkillFxView> onFinished, float cellSize = Consts.CellSize, float boardOrigin = Consts.BoardOriginOffset, int chapter = 0, Vector3? muzzle = null, Material sky = null)
        {
            Play(info, telegraph, onFinished, null, cellSize, boardOrigin, chapter, muzzle, sky);
        }

        /// <summary>播放本次技能。调用方已有同段覆盖时直接复用，预警或独立入口从施法快照计算。</summary>
        internal void Play(BossSkillInfo info, bool telegraph, Action<BossSkillFxView> onFinished, BossTileCoverage? coverage, float cellSize = Consts.CellSize, float boardOrigin = Consts.BoardOriginOffset, int chapter = 0, Vector3? muzzle = null, Material sky = null)
        {
            OnPoolReturn();
            _cellSize = cellSize;
            _boardOrigin = boardOrigin;
            _onFinished = onFinished;
            _sequence = DOTween.Sequence();
            _skillPattern = BossSkillVisualStyle.For(info.Kind);
            // 宽度的符号传递蓄力/命中阶段，共用同一个参数块，不增加每片写入次数。
            if (telegraph)
            {
                _skillPattern.w = -_skillPattern.w;
            }
            Vector3 center = Center(info.Origin, info.OriginSize);
            _pivot.position = center;
            Color tint = SkillTint(info.Kind, info.Enraged);
            float lifetime = telegraph ? BuildTelegraph(info, center, tint) : BuildCast(info, center, tint, coverage);
            if (!telegraph && muzzle.HasValue && chapter >= 1 && chapter <= Consts.ChapterCount && info.Index == 0 && _used < MaxSlots)
            {
                // 真实目标决定发力方向；以自身为中心的招式沿武器向外释放，短尾迹不标记额外危险格。
                Vector3 direction = info.A == info.Origin ? muzzle.Value - center : Center(info.A, 1) - muzzle.Value;
                if (direction.sqrMagnitude > .0001f)
                {
                    int wake = Take(glow, FxMode.WeaponWake, ExclusiveTint(info.Kind), .34f, ImpactOrder);
                    _shapes[wake] = chapter;
                    Stretch(wake, muzzle.Value, muzzle.Value + direction.normalized * _cellSize * 1.06f, _cellSize * .42f);
                    TweenProgress(wake, 0, 1, Mathf.Min(.36f, lifetime));
                }
            }
            if (!telegraph && info.Index == 0 && sky != null && _used < MaxSlots && HasElementSurge(info.Kind))
            {
                AddElementSurge(sky, chapter, muzzle ?? center, Mathf.Min(lifetime, .68f));
            }
            SubmitInitialSlots();
            // 用一个空回调把总时长“撑住”：所有片的动画都在 lifetime 内结束，最后统一回池。
            _sequence.InsertCallback(lifetime, Finish);
        }

        /// <summary>六章代表招式在首击带动环境；极寒囚笼与冰封终焉共用冰原反应。</summary>
        private static bool HasElementSurge(BossSkillKind kind)
        {
            return kind == BossSkillKind.StarStorm || kind == BossSkillKind.SolarFlare || kind == BossSkillKind.TidalSurge
                || kind == BossSkillKind.SwampMaw || kind == BossSkillKind.FrozenPrison || kind == BossSkillKind.GlacialAegis
                || kind == BossSkillKind.DivineCross;
        }

        /// <summary>一个池化网格覆盖正交相机视口。危险格、棋子与 HUD 绘制在它之上；一轮多段命中只启用一次。</summary>
        private void AddElementSurge(Material sky, int chapter, Vector3 source, float duration)
        {
            Camera camera = Camera.main;
            if (camera == null || !camera.orthographic || glow == null)
            {
                return;
            }
            _skySlot = Take(glow, FxMode.Sprite, Color.white, 0f, GroundOrder - 1);
            _skyChapter = chapter;
            Vector3 viewport = camera.WorldToViewportPoint(source);
            _surgeOrigin = new Vector4(viewport.x, viewport.y, 0f, 0f);
            SpriteRenderer renderer = _renderers[_skySlot];
            renderer.sharedMaterial = sky;
            Transform layer = renderer.transform;
            layer.SetParent(transform, false);
            Vector3 location = camera.transform.position;
            layer.position = new Vector3(location.x, location.y, 0);
            layer.rotation = camera.transform.rotation;
            Vector2 artSize = glow.bounds.size;
            float height = camera.orthographicSize * 2.6f;
            layer.localScale = new Vector3(height * camera.aspect / artSize.x, height / artSize.y, 1);
            TweenProgress(_skySlot, 0, 1, duration);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>只在该章真实全屏片已经出图、活跃且绘制顺序低于危险格时报告命中。</summary>
        public bool ShowsElementSurge(int chapter)
        {
            return _skySlot >= 0 && _skyChapter == chapter && _renderers[_skySlot].isVisible
                && _renderers[_skySlot].sortingOrder < GroundOrder && _progress[_skySlot] > .07f && _progress[_skySlot] < .88f;
        }
#endif
        /// <summary>能量炸弹只播动画；真实爆炸命中由规则事件另行通知，Tween取消不会漏结算或补伤害。</summary>
        public void PlayEnergyBomb(EnergyBombInfo info, bool warning, Action<BossSkillFxView> onFinished)
        {
            OnPoolReturn();
            _onFinished = onFinished;
            _sequence = DOTween.Sequence();
            Vector3 center = Center(info.Position, 1);
            _pivot.position = center;
            Color tint = new Color(1f, 0.69f, 0.1f);

            if (warning)
            {
                Zone(center, _cellSize * 2.2f, 0f, tint, info.WarningSeconds);
                int bomb = Take(energyBomb, FxMode.EnergyBomb, tint, 0f, ImpactOrder + 2);
                Place(bomb, center + Vector3.up * _cellSize * 4f, _cellSize * 1.45f);
                _sequence.Insert(0f, _renderers[bomb].transform.DOMove(center, info.WarningSeconds * 0.55f).SetEase(Ease.InQuad));
                _sequence.Insert(info.WarningSeconds * 0.55f, _renderers[bomb].transform.DOShakeRotation(info.WarningSeconds * 0.4f, new Vector3(0, 0, 16f), 16));
                _sequence.InsertCallback(info.WarningSeconds, Finish);
            }
            else
            {
                int flash = Take(glow, FxMode.Explosion, tint, RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash) ? .35f : 0f, ImpactOrder);
                Place(flash, center, _cellSize * 4.5f);
                TweenProgress(flash, 0f, 1f, 0.75f);
                Shockwave(center, Consts.BoardSize * _cellSize * 1.45f, tint, 0.85f);
                Flash(center, _cellSize * 4f, 0.35f);
                _sequence.InsertCallback(0.9f, Finish);
            }
            SubmitInitialSlots();
        }
        /// <summary>通用扩展技能批量绘制标记。已有命中范围可复用，线形招式另叠原光束。</summary>
        private float BuildPattern(BossSkillInfo info, bool warning, Color tint, BossTileCoverage? coverage = null)
        {
            float duration = warning ? info.Windup + Mathf.Max(0, info.Count - 1) * BossSkillCatalog.Get(info.Kind).Interval : 0.72f;
            int spriteIndex = (int)info.Kind - (int)BossSkillKind.MeteorShower;
            FxMode mode = FxMode.Meteor + spriteIndex;
            BuildTileBatch(info, warning, mode, tint, info.A, warning ? GroundOrder : GroundOrder + 1, duration, coverage);
            if (!warning)
            {
                // 通用扩展技有各自的已入库图案。短印记与命中同起，落点边界仍由低层格面表达。
                Sprite art = extendedSprites != null && spriteIndex < extendedSprites.Length ? extendedSprites[spriteIndex] : null;
                if (art != null)
                {
                    int mark = Take(art, FxMode.Sprite, tint, .36f, ImpactOrder);
                    Place(mark, Center(info.A, 1), Mathf.Clamp(info.Radius + 1.2f, 1.5f, 3.2f) * _cellSize);
                    TweenProgress(mark, 0f, 1f, .38f);
                }
                BuildPatternBeams(info, tint, duration);
            }
            return duration;
        }
        /// <summary>
        /// 线形技能在逐格命中标记上叠加连续光束：十字激光不能只剩零散小星点。
        /// 端点均来自施法快照；不改伤害集合，不追踪移动后的Boss，不额外申请材质。
        /// </summary>
        private void BuildPatternBeams(BossSkillInfo info, Color tint, float duration)
        {
            BoardPos center = new BoardPos(info.Origin.X + info.OriginSize / 2, info.Origin.Y + info.OriginSize / 2);

            if (info.Kind == BossSkillKind.CrossLaser)
            {
                PatternBeam(Center(new BoardPos(0, center.Y), 1), Center(new BoardPos(Consts.BoardSize - 1, center.Y), 1), tint, duration);
                PatternBeam(Center(new BoardPos(center.X, 0), 1), Center(new BoardPos(center.X, Consts.BoardSize - 1), 1), tint, duration);
            }
            else

                if (info.Kind == BossSkillKind.IceLance)
                {
                    PatternBeam(Center(new BoardPos(0, info.A.Y), 1), Center(new BoardPos(Consts.BoardSize - 1, info.A.Y), 1), tint, duration);
                }
                else

                    if (info.Kind == BossSkillKind.ChainLightning)
                    {
                        BoardPos from = info.Index == 0 ? center : info.Index % 3 == 1 ? info.A : info.B;
                        BoardPos to = info.Index % 3 == 0 ? info.A : info.Index % 3 == 1 ? info.B : info.C;
                        PatternBeam(Center(from, 1), Center(to, 1), tint, duration);
                    }
        }

        /// <summary>纯表现线宽与柔边，不表示新增伤害范围；序列停止时随池对象一起回收。</summary>
        private void PatternBeam(Vector3 from, Vector3 to, Color tint, float duration)
        {
            if ((to - from).sqrMagnitude < 0.001f)
            {
                return;
            }
            Vector3 edge = (to - from).normalized * _cellSize * 0.5f;
            int slot = Take(beam, FxMode.ColoredLaser, tint, 0.12f, ImpactOrder + 1);
            Stretch(slot, from - edge, to + edge, _cellSize * 0.95f);
            TweenProgress(slot, 0.08f, 1f, duration);
        }
        // ================================================================ 预警
        /// <summary>按技能画危险区域，返回整段预警的时长（与蓄力时间一致）。</summary>
        private float BuildTelegraph(BossSkillInfo info, Vector3 center, Color tint)
        {
            BossSkillDef def = BossSkillCatalog.Get(info.Kind);

            if (BossSkillCatalog.IsExpanded(info.Kind))
            {
                return BuildExpanded(info, true);
            }
            if (BossSkillCatalog.IsSpecial(info.Kind))
            {
                return BuildExclusive(info, true);
            }
            if ((int)info.Kind >= 9)
            {
                return BuildPattern(info, true, tint);
            }
            float duration = info.Windup;
            // 两种激光从预瞄到命中保持红/黄识别色，避免通用红色预警把黄色染成橙色。
            bool coloredLaser = info.Kind == BossSkillKind.Snipe || info.Kind == BossSkillKind.LaserSpin;
            Color warning = coloredLaser ? tint : Color.Lerp(tint, new Color(1f, 0.15f, 0.1f, 1f), 0.45f);
            switch (info.Kind)
            {
                case BossSkillKind.Cleave:
                    {
                        // 方形危险区 = Boss 身体 + 四周 Radius 格；刀光在头顶缓慢旋转“蓄势”。
                        Zone(center, (info.OriginSize + info.Radius * 2) * _cellSize, 1f, warning, duration);
                        int s = Take(slash, FxMode.Sprite, tint, 0.8f, ImpactOrder);
                        Place(s, center, info.OriginSize * _cellSize * 1.3f);
                        _sequence.Insert(0f, _renderers[s].transform.DOLocalRotate(new Vector3(0, 0, -200f), duration, RotateMode.FastBeyond360).SetEase(Ease.InQuad));
                        _sequence.Insert(0f, _renderers[s].transform.DOScale(_renderers[s].transform.localScale * 1.25f, duration).SetEase(Ease.InBack));
                        break;
                    }
                case BossSkillKind.Snipe:
                    {
                        // 瞄准线由细变亮，准星从大到小收紧并旋转——越收越紧代表越接近开枪。
                        Vector3 target = Center(info.A, 1);
                        // 保留彩色光芯并降低纯叠加比例，浅色棋盘上也能读出红色线身。
                        int sight = Take(beam, FxMode.ColoredLaser, warning, 0.15f, GroundOrder + 1);
                        Stretch(sight, center, target, _cellSize * 0.18f * SnipeLaserWidthScale);
                        TweenProgress(sight, 0.15f, 0.5f, duration);
                        Zone(target, _cellSize * 1.1f, 0f, warning, duration);
                        int r = Take(reticle, FxMode.Sprite, warning, 0.85f, ImpactOrder);
                        Place(r, target, _cellSize * 2.2f);
                        _sequence.Insert(0f, _renderers[r].transform.DOScale(_renderers[r].transform.localScale * 0.45f, duration).SetEase(Ease.OutQuad));
                        _sequence.Insert(0f, _renderers[r].transform.DOLocalRotate(new Vector3(0, 0, 270f), duration, RotateMode.FastBeyond360));
                        break;
                    }
                case BossSkillKind.Bombard:
                    {
                        // 锁定框持续到最后一发落下；三个落点的准星依次亮起，顺序与真实落弹顺序一致。
                        float total = duration + Mathf.Max(0, info.Count - 1) * def.Interval;
                        Zone(Center(info.A, 1), (1 + info.Radius * 2) * _cellSize, 1f, warning, total);
                        BoardPos[] points = { info.A, info.B, info.C };
                        for (int i = 0; i < 3; i++)
                        {
                            int r = Take(reticle, FxMode.Sprite, warning, 0.85f, ImpactOrder);
                            Place(r, Center(points[i], 1), 0.01f);
                            float delay = i * 0.18f;
                            _sequence.Insert(delay, _renderers[r].transform.DOScale(Vector3.one * SpriteScale(reticle, _cellSize * 1.1f), 0.35f).SetEase(Ease.OutBack));
                            _sequence.Insert(delay, _renderers[r].transform.DOLocalRotate(new Vector3(0, 0, 360f), total - delay, RotateMode.FastBeyond360));
                        }
                        return total;
                    }
                case BossSkillKind.BulletRing:
                    {
                        // 全屏招式不画旧的局部危险圆：Boss 身体周围先生成完整一圈子弹。
                        // 这是蓄力表现，伤害仍由技能状态统一结算，不在 Tween 中扣血。
                        int bullets = Mathf.Min(info.Count, MaxSlots - 4);
                        float launchRadius = info.OriginSize * _cellSize * 0.6f;
                        for (int i = 0; i < bullets; i++)
                        {
                            float angle = 360f / bullets * i;
                            Vector3 direction = Quaternion.Euler(0f, 0f, angle) * Vector3.right;
                            // 圆形替代图只提供完整的 Sprite 网格；球体、裂纹和光晕由 Shader 生成，不依赖细闪电像素。
                            int b = Take(ring, FxMode.MagicOrb, tint, 0.12f, ImpactOrder);
                            Place(b, center + direction * launchRadius, _cellSize * 1.3f);
                            _renderers[b].transform.localRotation = Quaternion.Euler(0f, 0f, angle);
                            _sequence.Insert(0f, _renderers[b].transform.DOScale(_renderers[b].transform.localScale * 1.2f, duration).SetEase(Ease.InQuad));
                        }
                        break;
                    }
                case BossSkillKind.LaserSpin:
                    {
                        // 圆形危险区：半径包含 Boss 半个身体。中心聚光逐渐变亮，激光技能额外画四根预瞄线缓慢转动。
                        float diameter = (info.Radius * 2 + info.OriginSize) * _cellSize;
                        Zone(center, diameter, 0f, warning, duration);
                        int core = Take(glow, FxMode.Sprite, tint, 0.9f, ImpactOrder);
                        Place(core, center, 0.01f);
                        _sequence.Insert(0f, _renderers[core].transform.DOScale(Vector3.one * SpriteScale(glow, info.OriginSize * _cellSize * 1.4f), duration).SetEase(Ease.InCubic));

                        if (info.Kind == BossSkillKind.LaserSpin)
                        {
                            for (int i = 0; i < 4; i++)
                            {
                                int b = Take(beam, FxMode.ColoredLaser, warning, 0.15f, GroundOrder + 1);
                                Ray(b, i * 90f, diameter * 0.5f, _cellSize * 0.12f * LaserSpinWidthScale);
                                TweenProgress(b, 0.1f, 0.4f, duration);
                            }
                            _sequence.Insert(0f, _pivot.DOLocalRotate(new Vector3(0, 0, 45f), duration).SetEase(Ease.InOutSine));
                        }
                        break;
                    }
                case BossSkillKind.BlinkBlast:
                    {
                        // 落点处传送门打开，原地冒烟——玩家能同时看到“从哪来、到哪去、炸多大”。
                        Vector3 destination = Center(info.A, info.OriginSize);
                        Zone(destination, (info.OriginSize + info.Radius * 2) * _cellSize, 1f, warning, duration);
                        int portal = Take(glow, FxMode.Portal, tint, 0.7f, GroundOrder + 1);
                        Place(portal, destination, (info.OriginSize + 0.6f) * _cellSize);
                        TweenProgress(portal, 0f, 0.5f, duration);
                        int fume = Take(smoke, FxMode.Sprite, new Color(tint.r, tint.g, tint.b, 0.7f), 0.3f, ImpactOrder);
                        Place(fume, center, info.OriginSize * _cellSize);
                        _sequence.Insert(0f, _renderers[fume].transform.DOLocalRotate(new Vector3(0, 0, 120f), duration));
                        break;
                    }
                case BossSkillKind.SoulDrain:
                    {
                        // 被锁定的残血棋子脚下出现漩涡，Boss 身上亮起汲取光——锁人不锁格，躲不掉，所以只做提示。
                        foreach (BoardPos pos in new[] { info.A, info.B })
                        {
                            int v = Take(glow, FxMode.Drain, tint, 0.6f, ImpactOrder);
                            Place(v, Center(pos, 1), _cellSize * 1.4f);
                            TweenProgress(v, 0f, 0.6f, duration);
                        }
                        int aura = Take(twirl, FxMode.Sprite, tint, 0.8f, ImpactOrder);
                        Place(aura, center, info.OriginSize * _cellSize * 1.4f);
                        _sequence.Insert(0f, _renderers[aura].transform.DOLocalRotate(new Vector3(0, 0, -360f), duration, RotateMode.FastBeyond360));
                        break;
                    }
                case BossSkillKind.Summon:
                    {
                        int circle = Take(rune, FxMode.Sprite, tint, 0.75f, GroundOrder + 1);
                        Place(circle, center, 0.01f);
                        _sequence.Insert(0f, _renderers[circle].transform.DOScale(Vector3.one * SpriteScale(rune, (info.OriginSize + 2) * _cellSize), duration).SetEase(Ease.OutCubic));
                        _sequence.Insert(0f, _renderers[circle].transform.DOLocalRotate(new Vector3(0, 0, 180f), duration));
                        break;
                    }
                case BossSkillKind.Enrage:
                    {
                        // 狂暴蓄力：血色漩涡在 Boss 身上越转越快、越胀越大。
                        int v = Take(glow, FxMode.Drain, tint, 0.5f, ImpactOrder);
                        Place(v, center, (info.OriginSize + 1) * _cellSize);
                        TweenProgress(v, 0.6f, 0f, duration);
                        _sequence.Insert(0f, _renderers[v].transform.DOScale(_renderers[v].transform.localScale * 1.4f, duration).SetEase(Ease.InExpo));
                        break;
                    }
            }
            return duration;
        }
        // ================================================================ 命中
        /// <summary>按技能播放命中特效并传递同段的覆盖快照，返回本段动画时长。</summary>
        private float BuildCast(BossSkillInfo info, Vector3 center, Color tint, BossTileCoverage? coverage)
        {
            if (BossSkillCatalog.IsExpanded(info.Kind))
            {
                return BuildExpanded(info, false, coverage);
            }
            if (BossSkillCatalog.IsSpecial(info.Kind))
            {
                return BuildExclusive(info, false, coverage);
            }
            if ((int)info.Kind >= 9)
            {
                return BuildPattern(info, false, tint, coverage);
            }
            switch (info.Kind)
            {
                case BossSkillKind.Cleave:
                    {
                        // 刀光转一整圈并放大，冲击波向外推开；最后一下星芒闪光。
                        float size = (info.OriginSize + info.Radius * 2) * _cellSize;
                        int s = Take(slash, FxMode.Sprite, tint, 0.7f, ImpactOrder);
                        Place(s, center, size * 0.95f);
                        _sequence.Insert(0f, _renderers[s].transform.DOLocalRotate(new Vector3(0, 0, -360f), 0.35f, RotateMode.FastBeyond360).SetEase(Ease.OutCubic));
                        _sequence.Insert(0f, _renderers[s].transform.DOScale(_renderers[s].transform.localScale * 1.35f, 0.35f).SetEase(Ease.OutBack));
                        TweenProgress(s, 0f, 1f, 0.45f, 0.1f);
                        Shockwave(center, size * 1.15f, tint, 0.5f);
                        Flash(center, info.OriginSize * _cellSize, 0.3f);
                        return 0.6f;
                    }
                case BossSkillKind.Snipe:
                    {
                        // 射线“一闪而过”：0.3 秒内开光→收光；目标处星芒 + 小冲击波。
                        Vector3 target = Center(info.A, 1);
                        int shot = Take(beam, FxMode.ColoredLaser, tint, 0.25f, ImpactOrder);
                        Stretch(shot, center, target, _cellSize * 0.45f * SnipeLaserWidthScale);
                        TweenProgress(shot, 0f, 1f, 0.32f);
                        Shockwave(target, _cellSize * 2.6f, tint, 0.48f);
                        Flash(target, _cellSize * 1.8f, 0.35f);
                        return 0.5f;
                    }
                case BossSkillKind.Bombard:
                    {
                        // 炸弹从高处落下（0.22 秒），着地瞬间火球膨胀、冲击波扩散，焦痕留在地面慢慢淡去。
                        BoardPos[] points = { info.A, info.B, info.C };
                        Vector3 point = Center(points[info.Index % 3], 1);
                        int bomb = Take(flame, FxMode.Sprite, tint, 0.6f, ImpactOrder + 1);
                        Place(bomb, point + Vector3.up * 3f, _cellSize * 1.4f);
                        _renderers[bomb].transform.localRotation = Quaternion.Euler(0, 0, 180f);
                        _sequence.Insert(0f, _renderers[bomb].transform.DOMove(point, 0.22f).SetEase(Ease.InQuad));
                        _sequence.InsertCallback(0.22f, () => _renderers[bomb].enabled = false);
                        float size = (1 + info.Radius * 2) * _cellSize;
                        int fire = Take(glow, FxMode.Explosion, tint, 0.55f, ImpactOrder);
                        Place(fire, point, size * 1.2f);
                        _renderers[fire].enabled = false;
                        _sequence.InsertCallback(0.22f, () => _renderers[fire].enabled = true);
                        TweenProgress(fire, 0f, 1f, 0.6f, 0.22f);
                        int mark = Take(scorch, FxMode.Sprite, new Color(0.15f, 0.08f, 0.05f, 0.8f), 0f, GroundOrder);
                        Place(mark, point, size * 0.8f);
                        _renderers[mark].enabled = false;
                        _sequence.InsertCallback(0.22f, () => _renderers[mark].enabled = true);
                        TweenProgress(mark, 0f, 1f, 1.1f, 0.4f);
                        Shockwave(point, size * 1.2f, tint, 0.45f, 0.22f);
                        return 1.5f;
                    }
                case BossSkillKind.BulletRing:
                    {
                        // 所有子弹先位于同一个圆周，沿各自径向同时出发；不再逐发延迟或在 Radius 处消失。
                        // 飞行距离覆盖棋盘对角线与相机可见范围，Boss 在屏幕角落也能扫完整个画面。
                        float radius = FullScreenTravelDistance(center);
                        int bullets = Mathf.Min(info.Count, MaxSlots - 4);
                        float launchRadius = info.OriginSize * _cellSize * 0.6f;
                        // 飞行时长由技能表的 BulletSpeed（格/秒）反算，不再写死：
                        //   · 距离要乘 CellSize 才能把"格"换成世界单位；
                        //   · 子弹从圆周出发，所以实际飞行距离是 radius − launchRadius；
                        //   · 表里配 0 属于坏配置（校验层已拦），这里兜底成 0.9 秒，避免子弹卡在 Boss 身上不动。
                        float speed = BossSkillCatalog.Get(info.Kind).BulletSpeed;
                        float travelDistance = Mathf.Max(0.01f, radius - launchRadius);
                        float flightSeconds = speed > 0.01f ? travelDistance / (speed * _cellSize) : 0.9f;
                        for (int i = 0; i < bullets; i++)
                        {
                            float angle = 360f / bullets * i;
                            Vector3 direction = Quaternion.Euler(0, 0, angle) * Vector3.right;
                            // 圆形替代图只提供完整的 Sprite 网格；球体、裂纹和光晕由 Shader 生成，不依赖细闪电像素。
                            int b = Take(ring, FxMode.MagicOrb, tint, 0.12f, ImpactOrder);
                            Place(b, center + direction * launchRadius, _cellSize * 1.3f);
                            _renderers[b].transform.localRotation = Quaternion.Euler(0, 0, angle);
                            _sequence.Insert(0f, _renderers[b].transform.DOMove(center + direction * radius, flightSeconds).SetEase(Ease.Linear));
                            TweenProgress(b, 0f, 1f, 0.15f, flightSeconds);
                        }
                        Flash(center, info.OriginSize * _cellSize, 0.3f);
                        return flightSeconds + 0.15f;
                    }
                case BossSkillKind.BlinkBlast:
                    {
                        // 出发点烟雾散开；落点火球 + 冲击波（Boss 图像的瞬移由 BoardView 负责瞬间对齐）。
                        Vector3 from = Center(info.Origin, info.OriginSize);
                        Vector3 to = Center(info.A, info.OriginSize);
                        int fume = Take(smoke, FxMode.Sprite, new Color(tint.r, tint.g, tint.b, 0.8f), 0.3f, ImpactOrder);
                        Place(fume, from, info.OriginSize * _cellSize);
                        _sequence.Insert(0f, _renderers[fume].transform.DOScale(_renderers[fume].transform.localScale * 1.6f, 0.5f));
                        TweenProgress(fume, 0f, 1f, 0.5f);
                        float size = (info.OriginSize + info.Radius * 2) * _cellSize;
                        int fire = Take(glow, FxMode.Explosion, tint, 0.55f, ImpactOrder);
                        Place(fire, to, size);
                        TweenProgress(fire, 0f, 1f, 0.7f);
                        Shockwave(to, size * 1.25f, tint, 0.5f);
                        Flash(to, info.OriginSize * _cellSize, 0.3f);
                        return 0.8f;
                    }
                case BossSkillKind.LaserSpin:
                    {
                        // 六道黄色激光环绕 Boss，每段转 120°；狂暴时加快转速，保留黄色便于识别技能。
                        float length = (info.Radius + info.OriginSize * 0.5f) * _cellSize;
                        for (int i = 0; i < 6; i++)
                        {
                            int b = Take(beam, FxMode.ColoredLaser, tint, 0.25f, ImpactOrder);
                            Ray(b, i * 60f + info.Index * 20f, length, _cellSize * 0.32f * LaserSpinWidthScale);
                            TweenProgress(b, 0f, 1f, 0.5f);
                        }
                        float spin = info.Enraged ? 180f : 120f;
                        _sequence.Insert(0f, _pivot.DOLocalRotate(new Vector3(0, 0, -spin), 0.5f, RotateMode.FastBeyond360).SetEase(Ease.Linear));
                        Flash(center, info.OriginSize * _cellSize, 0.25f);
                        return 0.55f;
                    }
                case BossSkillKind.SoulDrain:
                    {
                        // 两条绿色光束从目标“抽”回 Boss，Boss 身上漩涡收缩表示吸收完成。
                        foreach (BoardPos pos in new[] { info.A, info.B })
                        {
                            int line = Take(beam, FxMode.Laser, tint, 0.85f, ImpactOrder);
                            Stretch(line, Center(pos, 1), center, _cellSize * 0.62f);
                            TweenProgress(line, 0f, 1f, 0.6f);
                        }
                        int vortex = Take(glow, FxMode.Drain, tint, 0.6f, ImpactOrder);
                        Place(vortex, center, (info.OriginSize + 0.5f) * _cellSize);
                        TweenProgress(vortex, 0f, 1f, 0.7f);
                        _sequence.Insert(0f, _renderers[vortex].transform.DOScale(_renderers[vortex].transform.localScale * 0.5f, 0.7f).SetEase(Ease.InCubic));
                        return 0.75f;
                    }
                case BossSkillKind.Summon:
                    {
                        int portal = Take(glow, FxMode.Portal, tint, 0.65f, GroundOrder + 1);
                        Place(portal, center, (info.OriginSize + 2) * _cellSize);
                        TweenProgress(portal, 0.3f, 1f, 0.7f);
                        Flash(center, (info.OriginSize + 1) * _cellSize, 0.4f);
                        return 0.75f;
                    }
                case BossSkillKind.Enrage:
                    {
                        // 两道血色冲击波先后扩散，配合 HUD 弹幕，明确告诉玩家“Boss 进入二阶段”。
                        float size = (info.OriginSize + 6) * _cellSize;
                        Shockwave(center, size, tint, 0.7f);
                        Shockwave(center, size * 1.3f, tint, 0.7f, 0.2f);
                        Flash(center, (info.OriginSize + 1) * _cellSize, 0.5f);
                        return 0.95f;
                    }
            }
            return 0.1f;
        }
        // ================================================================ 片的通用操作
        /// <summary>取一片并暂存贴图、模式、颜色、叠加程度与排序。时间轴搭好后再提交初值；片不够时复用最后一片。</summary>
        private int Take(Sprite sprite, FxMode mode, Color tint, float additive, int order)
        {
            int index = Mathf.Min(_used, MaxSlots - 1);
            _used++;
            while (_createdSlots <= index)
            {
                CreateSlot();
            }
            SpriteRenderer renderer = _renderers[index];
            renderer.sprite = sprite;
            _bindingVersions[index] = -1;
            renderer.sortingOrder = order;
            renderer.enabled = sprite != null;
            Transform t = renderer.transform;
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;
            _modes[index] = mode;
            _tints[index] = tint;
            _progress[index] = 0f;
            _shapes[index] = 0f;
            _additive[index] = additive;
            return index;
        }
        /// <summary>同步完成整招构建后提交独立片首帧，棋盘网格在上传有效范围时已提交。</summary>
        private void SubmitInitialSlots()
        {
            int used = Mathf.Min(_used, _createdSlots);
            for (int index = 0; index < used; index++)
            {
                SubmitSlot(index);
            }
        }
        /// <summary>独立片使用自己的纹理、颜色与当前进度，并把参数提交给自己的 Renderer。</summary>
        private void SubmitSlot(int index)
        {
            if (PrepareBlock(index))
            {
                _renderers[index].SetPropertyBlock(_block);
            }
        }
        /// <summary>
        /// 由指定片的参数准备临时块。Unity 提交时复制内容，后续可继续复用同一临时块。
        /// 必须显式写 _MainTex：SpriteRenderer 一旦设置了自定义参数块，Shader 读到的 _MainTex 会退回白图。
        /// _FxUV 是当前 Sprite 在图集页里的矩形，Shader 用它换算回 0~1 的局部坐标。
        /// </summary>
        private bool PrepareBlock(int index)
        {
            if (index == _skySlot)
            {
                _block.Clear();
                _block.SetFloat(ProgressId, _progress[index]);
                _block.SetFloat(BattleSurgeId, 1f);
                _block.SetVector("_BattleOrigin", _surgeOrigin);
                return true;
            }
            int bindingVersion = GameSpriteAtlasService.BindingVersion;
            if (_bindingVersions[index] != bindingVersion)
            {
                Sprite sprite = _renderers[index].sprite;
                if (sprite == null)
                {
                    return false;
                }

                Vector4 outer = DataUtility.GetOuterUV(sprite);
                _uvs[index] = new Vector4(outer.x, outer.y, outer.z - outer.x, outer.w - outer.y);
                _textures[index] = sprite.texture;
                _bindingVersions[index] = bindingVersion;
            }
            _block.Clear();
            _block.SetTexture(MainTexId, _textures[index]);
            _block.SetVector(FxUvId, _uvs[index]);
            _block.SetFloat(ModeId, (float)_modes[index]);
            _block.SetFloat(ProgressId, _progress[index]);
            _block.SetColor(TintId, _tints[index]);
            _block.SetFloat(ShapeId, _shapes[index]);
            _block.SetFloat(AdditiveId, _additive[index]);
            if (_skillPattern.x > 0f)
            {
                _block.SetVector(SkillPatternId, _skillPattern);
            }
            return true;
        }
        /// <summary>把片放到世界坐标 world，并缩放到 worldSize 宽（贴图原始尺寸不同也能对齐格子）。</summary>
        private void Place(int index, Vector3 world, float worldSize)
        {
            Transform t = _renderers[index].transform;
            t.position = new Vector3(world.x, world.y, 0f);
            t.localScale = Vector3.one * SpriteScale(_renderers[index].sprite, worldSize);
        }
        /// <summary>把一张横向光束图拉伸成 from→to 的线段，thickness 是线宽（世界单位）。</summary>
        private void Stretch(int index, Vector3 from, Vector3 to, float thickness)
        {
            Transform t = _renderers[index].transform;
            Vector3 delta = to - from;
            Vector2 size = _renderers[index].sprite.bounds.size;
            t.position = new Vector3((from.x + to.x) * 0.5f, (from.y + to.y) * 0.5f, 0f);
            t.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
            t.localScale = new Vector3(delta.magnitude / Mathf.Max(0.001f, size.x), thickness / Mathf.Max(0.001f, size.y), 1f);
        }
        /// <summary>从中心沿角度 angle 发出一条长 length 的射线（挂在 pivot 下，旋转 pivot 即整体旋转）。</summary>
        private void Ray(int index, float angle, float length, float thickness)
        {
            Transform t = _renderers[index].transform;
            Vector2 size = _renderers[index].sprite.bounds.size;
            Vector3 direction = Quaternion.Euler(0, 0, angle) * Vector3.right;
            t.localPosition = direction * (length * 0.5f);
            t.localRotation = Quaternion.Euler(0, 0, angle);
            t.localScale = new Vector3(length / Mathf.Max(0.001f, size.x), thickness / Mathf.Max(0.001f, size.y), 1f);
        }
        /// <summary>画一块地面预警区：shape 0=圆 1=方；进度在 duration 内从 0 到 1（越接近 1 闪得越急）。</summary>
        private void Zone(Vector3 world, float worldSize, float shape, Color tint, float duration)
        {
            TweenProgress(CreateZone(world, worldSize, shape, tint), 0f, 1f, duration);
        }
        /// <summary>建立整块预警形状。能量炸弹保留原来的弹入动画。</summary>
        private int CreateZone(Vector3 world, float worldSize, float shape, Color tint)
        {
            int slot = Take(glow, FxMode.Telegraph, tint, 0.15f, GroundOrder);
            _shapes[slot] = shape;
            Place(slot, world, worldSize);
            if (_skillPattern.x == 0f)
            {
                Transform t = _renderers[slot].transform;
                Vector3 target = t.localScale;
                t.localScale = target * 0.85f;
                _sequence.Insert(0f, t.DOScale(target, 0.2f).SetEase(Ease.OutBack));
            }
            return slot;
        }

        /// <summary>一圈冲击波：进度 0→1 时圆环由内向外扩散并变细变淡。</summary>
        private void Shockwave(Vector3 world, float worldSize, Color tint, float duration, float delay = 0f)
        {
            int w = Take(glow, FxMode.Shockwave, tint, 0.22f, ImpactOrder);
            Place(w, world, worldSize);

            if (delay > 0f)
            {
                _renderers[w].enabled = false;
                _sequence.InsertCallback(delay, () => _renderers[w].enabled = true);
            }
            TweenProgress(w, 0f, 1f, duration, delay);
        }
        /// <summary>命中瞬间的星芒闪光：迅速放大再淡出。</summary>
        private void Flash(Vector3 world, float worldSize, float duration)
        {
            if (!RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash) || RevGame.Services.GameDisplaySettings.Budget.Effects == Revolution.RevVisualLevel.Low)
            {
                return;
            }
            int f = Take(star, FxMode.Sprite, Color.white, 0.9f, ImpactOrder + 2);
            Place(f, world, worldSize * 0.4f);
            Transform t = _renderers[f].transform;
            _sequence.Insert(0f, t.DOScale(t.localScale * 2.5f, duration).SetEase(Ease.OutExpo));
            TweenProgress(f, 0f, 1f, duration);
        }
        /// <summary>用 DOTween 把独立片的 _Progress 从 from 推到 to。进度或图集绑定改变时才更新参数块。</summary>
        private void TweenProgress(int index, float from, float to, float duration, float delay = 0f)
        {
            _progress[index] = from;
            _sequence.Insert(delay, DOTween.To(() => _progress[index], value =>
            {
                if (_progress[index] == value && _bindingVersions[index] == GameSpriteAtlasService.BindingVersion)
                {
                    return;
                }
                _progress[index] = value;
                SubmitSlot(index);
            }, to, Mathf.Max(0.01f, duration)).SetEase(Ease.Linear));
        }
        /// <summary>完成回调先摘除本次时间轴与回调引用，再交给调用者回池，避免回池时重复触发。</summary>
        private void Finish()
        {
            Action<BossSkillFxView> callback = _onFinished;
            _onFinished = null;
            _sequence = null;
            callback?.Invoke(this);
        }
        /// <summary>撤掉网格和独立片、清理外部材质绑定并复位 pivot。回池和重播共用此顺序。</summary>
        private void ResetSlots()
        {
            ResetTiles();
            if (_skySlot >= 0)
            {
                _renderers[_skySlot].enabled = false;
                _renderers[_skySlot].sharedMaterial = material;
                _renderers[_skySlot].transform.SetParent(_pivot, false);
                _skySlot = -1;
                _skyChapter = 0;
                _surgeOrigin = Vector4.zero;
            }
            int used = Mathf.Min(_used, _createdSlots);
            _used = 0;

            if (_renderers == null)
            {
                return;
            }
            if (_pivot != null)
            {
                _pivot.localRotation = Quaternion.identity;
            }
            // 炸弹实际只用两三片。只清本次真正借出的槽，空闲的片留待下一次播放。
            for (int i = 0; i < used; i++)
            {
                SpriteRenderer renderer = _renderers[i];
                renderer.enabled = false;
                renderer.SetPropertyBlock(null);
                renderer.sprite = null;
                _textures[i] = null;
                _bindingVersions[i] = -1;
            }
        }
        /// <summary>技能美术识别色，不参与玩法数值所以不进表；激光固定红/黄，其余技能狂暴后偏血红。</summary>
        public static Color SkillTint(BossSkillKind kind, bool enraged)
        {
            if (BossSkillCatalog.IsExpanded(kind) || BossSkillCatalog.IsSpecial(kind))
            {
                return ExclusiveTint(kind);
            }
            Color color;
            switch (kind)
            {
                case BossSkillKind.Cleave:
                    color = new Color(1f, 0.75f, 0.3f);
                    break;
                case BossSkillKind.Snipe:
                    return new Color(1f, 0.04f, 0.06f);
                case BossSkillKind.Bombard:
                    color = new Color(1f, 0.5f, 0.15f);
                    break;
                case BossSkillKind.BulletRing:
                    return new Color(0.72f, 0.025f, 0.055f);
                case BossSkillKind.BlinkBlast:
                    color = new Color(0.35f, 0.85f, 1f);
                    break;
                case BossSkillKind.LaserSpin:
                    return new Color(1f, 0.85f, 0.03f);
                case BossSkillKind.SoulDrain:
                    color = new Color(0.45f, 1f, 0.55f);
                    break;
                case BossSkillKind.Summon:
                    color = new Color(0.6f, 0.35f, 1f);
                    break;
                case BossSkillKind.MeteorShower:
                    color = new Color(1f, 0.35f, 0.08f);
                    break;
                case BossSkillKind.CrossLaser:
                    color = new Color(1f, 0.76f, 0.1f);
                    break;
                case BossSkillKind.FrostNova:
                    color = new Color(0.4f, 0.86f, 1f);
                    break;
                case BossSkillKind.ChainLightning:
                    color = new Color(0.65f, 0.7f, 1f);
                    break;
                case BossSkillKind.PoisonMarsh:
                    color = new Color(0.5f, 0.88f, 0.22f);
                    break;
                case BossSkillKind.FlameWall:
                    color = new Color(1f, 0.26f, 0.04f);
                    break;
                case BossSkillKind.IceLance:
                    color = new Color(0.6f, 0.95f, 1f);
                    break;
                case BossSkillKind.GravityWell:
                    color = new Color(0.75f, 0.35f, 1f);
                    break;
                case BossSkillKind.DoomSigil:
                    color = new Color(1f, 0.7f, 0.15f);
                    break;
                default:
                    color = new Color(1f, 0.12f, 0.18f);
                    break;
            }
            return enraged ? Color.Lerp(color, new Color(1f, 0.1f, 0.15f), 0.5f) : color;
        }
        /// <summary>棋盘格 → 世界坐标：取整块身体的中心，而不是左下角那一格。</summary>
        private Vector3 Center(BoardPos pos, int size)
        {
            Vector3 world = pos.ToWorldPosition(_cellSize, _boardOrigin);
            world += new Vector3(size - 1, size - 1, 0f) * (_cellSize * 0.5f);
            world.z = 0f;
            return world;
        }
        /// <summary>让贴图显示成 worldSize 宽所需的缩放倍数。</summary>
        private static float SpriteScale(Sprite sprite, float worldSize)
        {
            return sprite == null ? 1f : worldSize / Mathf.Max(0.001f, sprite.bounds.size.x);
        }
    }
}
