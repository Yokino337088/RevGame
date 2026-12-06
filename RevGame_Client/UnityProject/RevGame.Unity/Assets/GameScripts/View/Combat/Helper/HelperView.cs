using DG.Tweening;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>展示帮手序列帧和爬行动画。四帧由预制体引用，规则和支援行为由服务持有。</summary>
    [RevPoolPrefab("Pieces/Helper", "BattleHelper", Group = RevResGroup.Battle)]
    public sealed class HelperView : MonoBehaviour, IRevPoolable
    {
        /// <summary>保存占用范围，供战斗表现读取。</summary>
        [Tooltip("共享棋子图集中的身体，只切Sprite，不创建Material。")]
        [SerializeField] private SpriteRenderer body;
        /// <summary>保存帧的一组值，由战斗表现按索引使用。</summary>
        [Tooltip("指定特殊棋子目录四帧，资源配方一次绑定；由BoardView租用图集。")]
        [SerializeField] private Sprite[] frames;
        /// <summary>旧预制体的对白画布。新预制体为空，旧实例在 Awake 时禁用。</summary>
        [SerializeField] private Canvas bubble;
        /// <summary>保存移动的动画引用，供战斗表现停止或替换本次播放。</summary>
        private Tween _movement;
        /// <summary>保存上次位置，供战斗表现读取。</summary>
        private BoardPos _lastPosition;
        /// <summary>跟踪战斗表现的已放置是否成立。</summary>
        private bool _placed;
        /// <summary>保存动画时间，供战斗表现读取。</summary>
        private float _animationTime;
        /// <summary>保存上次帧，供战斗表现读取。</summary>
        private int _lastFrame = -1;
        /// <summary>保存金色属性，供战斗表现读取。</summary>
        private MaterialPropertyBlock _goldProperties;
        /// <summary>缓存着色器属性 _FrameUV 的数字标识，提交材质参数时直接复用；缓存着色器属性 _FrameUV 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int FrameUvId = Shader.PropertyToID("_FrameUV"), MainTexId = Shader.PropertyToID("_MainTex");
        /// <summary>只读验收：当前身体仍采样当前帧图集，金光参数块不能把它换成默认白纹理。</summary>
        public bool GoldReflectionReady => body != null && body.sprite != null && body.sprite.texture != null
            && body.sharedMaterial != null && body.sharedMaterial.shader.name == "RevGame/Helper/GoldReflect"
            && _goldProperties != null && _goldProperties.GetTexture(MainTexId) == body.sprite.texture;
        /// <summary>沿用上次帧作为当前可见帧序号，从同一处读取该值。</summary>
        public int VisibleFrameIndex => _lastFrame;
        /// <summary>沿用 x 作为当前占用范围缩放比例，从同一处读取该值。</summary>
        public float BodyScale => body.transform.localScale.x;
        /// <summary>跟踪战斗表现的帧就绪是否成立。</summary>
        public bool FramesReady
        {
            get
            {
                if (frames == null || frames.Length != 4)
                {
                    return false;
                }
                foreach (Sprite frame in frames)
                {
                    if (frame == null || frame.texture == null)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        /// <summary>实例创建时关闭旧 AB 残留的台词框，在对象池复用前就切断其渲染。</summary>
        private void Awake()
        {
            if (bubble != null)
            {
                bubble.gameObject.SetActive(false);
            }
        }

        /// <summary>只读验收旧预制体是否仍存在可见对白，新的帮手没有对白画布。</summary>
        public bool SpeechVisible => bubble != null && bubble.isActiveAndEnabled;

        /// <summary>按服务快照落屏；不碰积分、不改位置规则。移动被新目标覆盖时先停止旧Tween。</summary>
        public void Present(HelperSnapshot snapshot)
        {
            gameObject.SetActive(snapshot.Active);

            if (!snapshot.Active)
            {
                return;
            }
            Vector3 target = snapshot.Position.ToWorldPosition(Consts.CellSize, Consts.BoardOriginOffset);

            if (!_placed)
            {
                transform.position = target;
                _placed = true;
                _lastPosition = snapshot.Position;
            }
            else if (_lastPosition != snapshot.Position)
            {
                _movement?.Kill(false);
                _lastPosition = snapshot.Position;
                Vector3 start = transform.position;
                float progress = 0;
                // 用小幅起伏表现攀爬，跨盘位移增加跳跃高度；纯动画参数不影响移动冷却/战斗规则。
                float height = Vector3.Distance(start, target) > Consts.CellSize * 2 ? .28f : .09f;
                _movement = DOTween.To(() => progress, value =>
                {
                    progress = value;
                    transform.position = Vector3.Lerp(start, target, value) + Vector3.up * (Mathf.Sin(value * Mathf.PI) * height);
                }, 1f, .42f).SetEase(Ease.InOutSine).OnComplete(() => _movement = null);
            }
        }

        /// <summary>只推进已预载的身体帧和爬行动画，帧变更时同步金光采样。</summary>
        private void Update()
        {
            if (!FramesReady)
            {
                body.enabled = false;
                return;
            }
            body.enabled = true;
            _animationTime += Time.deltaTime;
            int frame = (int)(_animationTime / .14f) % frames.Length;

            if (_lastFrame != frame)
            {
                body.sprite = frames[frame];
                _lastFrame = frame;

                if (_goldProperties == null)
                {
                    _goldProperties = new MaterialPropertyBlock();
                }
                // 自定义参数块须显式写当前图集贴图；否则SpriteRenderer会退回白图，金光变成白色剪影。
                Vector4 uv = UnityEngine.Sprites.DataUtility.GetOuterUV(body.sprite);
                _goldProperties.SetTexture(MainTexId, body.sprite.texture);
                _goldProperties.SetVector(FrameUvId, new Vector4(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y));
                body.SetPropertyBlock(_goldProperties);
            }
            body.transform.localPosition = new Vector3(0, Mathf.Sin(_animationTime * 7f) * .022f, 0);
        }
        /// <summary>实例从池中取出时重置本次使用所需的状态。</summary>
        public void OnPoolGet()
        {
            _placed = false;
            _lastFrame = -1;
            _animationTime = 0;
        }
        /// <summary>实例归还对象池时清理本次使用留下的状态。</summary>
        public void OnPoolReturn()
        {
            _movement?.Kill(false);
            _movement = null;
            _placed = false;
        }
        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable()
        {
            _movement?.Kill(false);
            _movement = null;
        }
    }
}
