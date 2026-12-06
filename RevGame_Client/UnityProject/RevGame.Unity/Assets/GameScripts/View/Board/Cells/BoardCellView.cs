// ============================================================
// BoardCellView.cs —— 一格的图像和点击/长按转发器。
// 每格直接记住 BoardPos，点击时无需用浮点世界坐标反推，避免边界点错格。
// 它只保存显示状态，不保存棋子或修改棋盘；落子/查看范围都交给上层回调。
// ============================================================
using System;
using DG.Tweening;
using RevGame.Core;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RevGame.View
{
    /// <summary>由棋盘借用的单格视图，管理格面提示及点击回调，退场归还对象池。</summary>
    [RevPoolPrefab(RevResPath.Board_Tile, "BoardCell", Group = RevResGroup.Battle)]
    public sealed partial class BoardCellView : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerUpHandler, IRevPoolable
    {
        /// <summary>保存星级渲染器，供棋盘表现读取。</summary>
        [SerializeField]
        private SpriteRenderer starRenderer;
        /// <summary>预制体的落点高亮层，由 SetHighlight 管理显隐。</summary>
        [SerializeField]
        private SpriteRenderer highlightRenderer;
        /// <summary>预制体的眼位层，由 SetEye 管理显隐，眨眼只更换这层的图片。</summary>
        [SerializeField]
        private SpriteRenderer eyeRenderer;
        /// <summary>当前租用期间已写入高亮层的显隐。空值表示首次绑定需要写入。</summary>
        private bool? _lastHighlightVisible;
        /// <summary>当前租用期间已写入眼位层的显隐。只记录显隐，眨眼继续按自己的时钟更新。</summary>
        private bool? _lastEyeVisible;
        /// <summary>攻击范围用的独立渲染器：不能复用 highlightRenderer，否则"可落点"和范围会互相关掉。</summary>
        [SerializeField]
        private SpriteRenderer rangeRenderer;
        /// <summary>保存危险区精灵图，供棋盘表现读取。</summary>
        [Tooltip("区域波动专用底图，独立于落点勾号；由项目图集统一管理。")]
        [SerializeField] private Sprite hazardSprite;
        /// <summary>棋盘表现为危险区材质使用的材质。</summary>
        [SerializeField] private Material hazardMaterial;
#if UNITY_EDITOR
        /// <summary>区域波动播放中累计提交过多少次局部时间，编辑器采样取窗口差值。</summary>
        private static long _regionAgeWrites;
        /// <summary>提交播放进度的累计 Stopwatch 计数，含设置属性和交给渲染器两个调用。</summary>
        private static long _regionAgeTicks;
        /// <summary>同一主线程上的累计实测收据，单位分别为次和 Stopwatch 计数。</summary>
        public static (long writes, long ticks) RegionAgeWork => (_regionAgeWrites, _regionAgeTicks);
#endif
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>返回本格真实区域技能材质，预热时不用创建覆盖节点。</summary>
        internal Material BrowserHazardMaterial => hazardMaterial;
#endif
        /// <summary>保存危险区属性，供棋盘表现读取。</summary>
        private MaterialPropertyBlock _hazardProperties;
        /// <summary>长按下，单位为秒。</summary>
        [Tooltip("按住多久算长按（秒）。纯表现手感，不影响战斗规则。")]
        [SerializeField]
        private float longPressSeconds = 0.35f;
        /// <summary>棋盘表现处理时点击时调用的回调。</summary>
        private Action<BoardPos> _onClick;
        /// <summary>棋盘表现处理时长按下时调用的回调。</summary>
        private Action<BoardPos> _onLongPress;
        /// <summary>跟踪棋盘表现的已按下是否成立。</summary>
        private bool _pressed;
        // 长按已经触发后，松手时系统仍会补一次 OnPointerClick；不拦掉就会顺手落子/换位。
        private bool _longPressFired;
        /// <summary>保存射程基础颜色，供棋盘表现读取。</summary>
        private Color _rangeBaseColor = new Color(1f, 0.95f, 0.66f, 0.45f);
        /// <summary>保存射程补间动画的动画引用，供棋盘表现停止或替换本次播放。</summary>
        private Tween _rangeTween;
        // 危险区独立一层，不借用落点/射界颜色。组件随格子池复用，不逐次创建Renderer。
        private SpriteRenderer _hazardRenderer;
        /// <summary>保存危险区补间动画的动画引用，供棋盘表现停止或替换本次播放。</summary>
        private Tween _hazardTween;
        /// <summary>检查当前是否已有危险区动画。</summary>
        public bool HasHazardAnimation => _hazardTween != null && _hazardTween.IsActive();
        /// <summary>读取当前位置，由所属对象在状态变化时更新。</summary>
        public BoardPos Position
        {
            get; private set;
        }
        /// <summary>标记是否 Highlighted。</summary>
        public bool IsHighlighted
        {
            get
            {
                return highlightRenderer != null && highlightRenderer.enabled;
            }
        }
        /// <summary>范围是否正在显示；验收直接读这个字段，不用去猜渲染器状态。</summary>
        public bool IsRangeVisible
        {
            get
            {
                return rangeRenderer != null && rangeRenderer.enabled;
            }
        }
        /// <summary>Unity 初始化组件时取得后续逻辑依赖的引用。</summary>
        private void Awake()
        {
            // 颜色以预制体为准（策划可在 Inspector 直接调成别的警示色），运行时只改透明度做弹入。
            if (rangeRenderer != null)
            {
                _rangeBaseColor = rangeRenderer.color;
            }
        }

        /// <summary>绑定格子的位置与交互回调，重新建立本次租用的提示初始状态。</summary>
        public void Bind(BoardPos pos, bool isStar, Action<BoardPos> onClick, Action<BoardPos> onLongPress)
        {
            Position = pos;
            _onClick = onClick;
            _onLongPress = onLongPress;
            _pressed = false;
            _longPressFired = false;
            transform.position = pos.ToWorldPosition(Consts.CellSize, Consts.BoardOriginOffset);

            if (starRenderer != null)
            {
                starRenderer.enabled = isStar;
            }
            // 新租用先认领预制体的渲染器状态，再让棋盘提交本局有效提示。
            _lastHighlightVisible = null;
            _lastEyeVisible = null;
            SetHighlight(false);
            SetEye(false);
            SetRange(false);
        }

        /// <summary>只在落点提示显隐变化时写入渲染器。首次绑定始终应用初始状态。</summary>
        public void SetHighlight(bool visible)
        {
            if (_lastHighlightVisible == visible || highlightRenderer == null)
            {
                return;
            }

            highlightRenderer.enabled = visible;
            _lastHighlightVisible = visible;
        }

        /// <summary>眼位显隐变化时才写渲染器。可见时仍用原时钟采样眨眼，保证新眼位立即有正确图片。</summary>
        public void SetEye(bool visible)
        {
            if (_lastEyeVisible != visible && eyeRenderer != null)
            {
                eyeRenderer.enabled = visible;
                _lastEyeVisible = visible;
            }

            if (visible)
            {
                AnimateEye(Time.unscaledTime);
            }
        }
        /// <summary>设置射程。</summary>
        public void SetRange(bool visible)
        {
            if (!visible)
            {
                HideRange();
                return;
            }
            if (rangeRenderer != null)
            {
                rangeRenderer.enabled = true;
            }
        }

        /// <summary>
        /// 水波式弹一下：从格子中心先胀到 1.12 倍再回落到 1 倍，同时淡入到预制体设定的黄色。
        /// 用 DOTween 而不是计时器，是因为这里只关心"到点长什么样"，不需要逐帧读数据。
        /// </summary>
        public void PlayRangePulse()
        {
            if (rangeRenderer == null)
            {
                return;
            }
            Transform target = rangeRenderer.transform;
            _rangeTween?.Kill(false);
            rangeRenderer.enabled = true;
            Color color = _rangeBaseColor;
            color.a = 0f;
            rangeRenderer.color = color;
            target.localScale = Vector3.one * 0.35f;
            _rangeTween = DOTween.Sequence()
                .Append(target.DOScale(1.12f, 0.13f).SetEase(Ease.OutQuad))
                .Join(rangeRenderer.DOFade(_rangeBaseColor.a, 0.1f))
                .Append(target.DOScale(1f, 0.08f).SetEase(Ease.InOutQuad))
                // 范围波纹也使用可复用 Tween；自然结束就解除引用，避免下次收起范围误停别人的序列。
                .OnKill(() => _rangeTween = null);
        }
        /// <summary>立即收起范围格：先停动画再清状态，避免淡出动画在回池后又改了一次颜色。</summary>
        public void HideRange()
        {
            Tween previous = _rangeTween;
            _rangeTween = null;
            previous?.Kill(false);

            if (rangeRenderer == null)
            {
                return;
            }
            rangeRenderer.transform.localScale = Vector3.one;
            rangeRenderer.color = _rangeBaseColor;
            rangeRenderer.enabled = false;
        }
        /// <summary>先整块高亮，随后按指定延迟逐格抬起落回。动画只改显示位置，不改棋盘占格。</summary>
        public void PlayHazardWave(float delay, float duration, Vector4 edges, float elapsed = 0f)
        {
            CancelHazardWave();
            EnsureHazardRenderer();
            BeginHazardWave(delay, duration, edges, elapsed);
        }
        /// <summary>只创建静态显示节点，不启动动画；过场分帧调用，缺素材仍由实际播放入口报告。</summary>
        private void EnsureHazardRenderer()
        {
            if (_hazardRenderer == null && hazardSprite != null)
            {
                var child = new GameObject("HazardOverlay");
                child.transform.SetParent(transform, false);
                _hazardRenderer = child.AddComponent<SpriteRenderer>();
                _hazardRenderer.sprite = hazardSprite;
                _hazardRenderer.sharedMaterial = hazardMaterial;
                _hazardRenderer.sortingOrder = 6;
                child.transform.localScale = Vector3.one * (Consts.CellSize / hazardSprite.bounds.size.x);
                _hazardRenderer.enabled = false;
            }
        }
        /// <summary>预分配危险区和波浪层。先创建危险层再缓存子节点，预热时保留可见格面原样。</summary>
        public void PrepareTransientVisuals()
        {
            EnsureHazardRenderer();
            _hazardProperties ??= new MaterialPropertyBlock();
            _bossTileProperties ??= new MaterialPropertyBlock();
            EnsureVictoryVisuals();
        }
        /// <summary>启动危险区波次。</summary>
        private void BeginHazardWave(float delay, float duration, Vector4 edges, float elapsed)
        {
            if (_hazardRenderer != null)
            {
                _hazardRenderer.enabled = true;
                _hazardRenderer.color = Color.white;

                if (_hazardProperties == null)
                {
                    _hazardProperties = new MaterialPropertyBlock();
                }
                _hazardProperties.Clear();
                _hazardProperties.SetTexture("_MainTex", hazardSprite.texture);
                _hazardProperties.SetVector("_SpriteUV", UnityEngine.Sprites.DataUtility.GetOuterUV(hazardSprite));
                _hazardProperties.SetVector("_Timing", new Vector4(Time.time, delay, duration, Position.X * 3 + Position.Y * 7));
                _hazardProperties.SetVector("_Edges", edges);
                _hazardProperties.SetFloat("_Age", 0);
                _hazardRenderer.SetPropertyBlock(_hazardProperties);
            }
            if (_hazardRenderer == null || hazardMaterial == null)
            {
                RevLog.Error("区域波动材质未配置", "RevGame");
                return;
            }
            // 只动显示层，格子点击区域始终在原位；否则飞起时点击会错格。
            Transform overlay = _hazardRenderer.transform;
            Vector3 restScale = Vector3.one * (Consts.CellSize / hazardSprite.bounds.size.x);
            overlay.localPosition = Vector3.zero;
            overlay.localScale = restScale * .08f;
            Sequence sequence = DOTween.Sequence();
            sequence.Append(overlay.DOScale(restScale, .2f).SetEase(Ease.OutBack));
            // Shader内建_Time与跨场景后的Time.time不保证同一起点。把本次租约的局部秒数交给Shader，
            // 显隐/命中闪光与DOTween共用同一时钟，暂停、场景重入也不会变成永久透明。
            float age = 0;
            sequence.Insert(0, DOTween.To(() => age, value =>
            {
                age = value;
#if UNITY_EDITOR
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                _hazardProperties.SetFloat("_Age", value);
                _hazardRenderer.SetPropertyBlock(_hazardProperties);
#if UNITY_EDITOR
                // 只量已经播放的格子交局部时钟的成本，装配 Tween 和其它画面工作留给各自的计时。
                _regionAgeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
                _regionAgeWrites++;
#endif
            }, duration, duration).SetEase(Ease.Linear));
            sequence.Insert(delay, overlay.DOLocalMoveY(Consts.CellSize * .28f, .12f).SetEase(Ease.OutQuad));
            sequence.Insert(delay + .12f, overlay.DOLocalMoveY(0, .22f).SetEase(Ease.OutBounce));
            sequence.Insert(duration - .25f, overlay.DOScale(restScale * .05f, .25f).SetEase(Ease.InBack));
            sequence.OnComplete(() =>
            {
                _hazardTween = null;

                if (_hazardRenderer != null)
                {
                    _hazardRenderer.enabled = false;
                }
            });
            // DOTween会复用句柄；外部Kill后及时解绑，下一次取消不能误杀已经借给别处的动画。
            sequence.OnKill(() =>
            {
                if (!ReferenceEquals(_hazardTween, sequence))
                {
                    return;
                }
                _hazardTween = null;
                overlay.localPosition = Vector3.zero;

                if (_hazardRenderer != null)
                {
                    _hazardRenderer.enabled = false;
                }
            });
            _hazardTween = sequence;
            // 分帧只摊开装配，时间仍以原事件为准；排队的秒数快进掉，不能把警告落地节奏整体拖后。
            if (elapsed > 0f)
            {
                sequence.Goto(elapsed, true);
            }
        }
        /// <summary>换阶段/回池主动恢复原位。Kill(false)不会执行旧回调，避免动画把新回合格子抬走。</summary>
        public void CancelHazardWave()
        {
            if (_hazardTween != null)
            {
                _hazardTween.Kill(false);
                _hazardTween = null;

                if (_hazardRenderer != null)
                {
                    _hazardRenderer.transform.localPosition = Vector3.zero;
                }
            }

            if (_hazardRenderer != null)
            {
                _hazardRenderer.enabled = false;
            }
        }

        /// <summary>指针按下时记录本次点击或拖动的初始状态。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            // 每次按下重新计时：上一轮的标记必须先清掉，否则这一次的点击会被吞。
            _pressed = true;
            _longPressFired = false;
            RevTimer.CancelAllOf(this);
            RevTimer.After(longPressSeconds, OnLongPressElapsed, owner: this);
        }
        /// <summary>指针抬起时完成本次输入并清除按下状态。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            _pressed = false;
            // 松手时停掉还没到点的长按计时器；已经触发过的计时器是空操作。
            RevTimer.CancelAllOf(this);
        }
        /// <summary>在长按下已耗时间回调中更新棋盘表现相关状态。</summary>
        private void OnLongPressElapsed()
        {
            // 物体可能在计时期间被回池/禁用；没有按住状态就不该再弹范围。
            if (!_pressed || _onLongPress == null)
            {
                return;
            }
            _longPressFired = true;
            _onLongPress(Position);
        }
        /// <summary>收到指针点击后按当前界面状态处理对应操作。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            // 长按已展示范围：这次松手只负责结束手势，不能再当成一次点击去选棋/落子。
            if (_longPressFired)
            {
                _longPressFired = false;
                return;
            }
            if (_onClick != null)
            {
                _onClick(Position);
            }
        }

        /// <summary>实例从池中取出时重置本次使用所需的状态。</summary>
        public void OnPoolGet()
        {
            // 实际位置由 Bind 设置，出池时不要读取上一局的服务。
        }
        /// <summary>复位格子和所有表现，并解除当前棋盘的输入及格面起落回调。</summary>
        public void OnPoolReturn()
        {
            ClearBossTile();
            SetVictoryWave(1);
            BindSurfaceMotionOwner(null);
            CancelHazardWave();
            RestoreSurface();
            // ★ 委托会引用棋盘宿主，回池时必须摘掉，否则旧场景仍可能被保留在内存中。
            RevTimer.CancelAllOf(this);
            _onClick = null;
            _onLongPress = null;
            _pressed = false;
            _longPressFired = false;
            SetHighlight(false);
            SetEye(false);
            HideRange();
        }
    }
}
