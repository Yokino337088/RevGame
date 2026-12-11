using System;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>读取固定按钮矩形里的鼠标位置。只将姿态交给本卡的显示网格，不改变布局、命中范围和拖拽归属。</summary>
    [DisallowMultipleComponent]
    internal sealed class CardFoilInteraction : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler,
        IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        /// <summary>只在屏幕指针或离开动画改变姿态时标脏，绑定时一次性收集本卡的所有可见图层。</summary>
        private Graphic[] _layers;
        /// <summary>保留牌槽原有的 UI 射线矩形，输入和投影统一以它的中心为基准。</summary>
        private RectTransform _card;
        /// <summary>原有按钮的许可同时约束悬停。例如远征翻面或教程锁牌时不显示额外倾斜。</summary>
        private Button _button;
        /// <summary>缓存驱动回调。这张牌只有在姿态还需要变化时注册到 RevMono。</summary>
        private Action _tick;
        /// <summary>标记当前驱动正在调度，回到目标或关闭时撤下。</summary>
        private bool _scheduled;
        /// <summary>本次交互的最小提交间隔，按实际显示刷新率计算，单位为非缩放秒。</summary>
        private double _posePeriod;
        /// <summary>下一次允许标脏网格的时间，编辑器未限帧时也不会超出显示节奏。</summary>
        private double _nextPose;
        /// <summary>上次提交的真实时间，用累计时间平滑以保持同样的响应速度。</summary>
        private double _lastPose;
        /// <summary>鼠标是否仍在固定命中区。切到触屏按住和拖拽时不追踪牌面。</summary>
        private bool _inside;
        /// <summary>按住时交还给原有点击、翻牌或拖拽。失去可见性时清除。</summary>
        private bool _pressed;
        /// <summary>平滑前目标取值每轴为 -1 到 1，零表示牌面中心。</summary>
        private Vector2 _target;
        /// <summary>已提交的平滑姿态。变体回落到零后不再重建任何图层。</summary>
        internal Vector2 Tilt { get; private set; }
        /// <summary>悬停强度从 0 渐进到 1。保持鼠标在正中时仍能看见蜡面反光。</summary>
        internal float Weight { get; private set; }
        /// <summary>本次姿态的双轴旋转，在一张牌各图层间共享。</summary>
        internal Quaternion Rotation { get; private set; } = Quaternion.identity;
        /// <summary>供图层投影和测试取点使用的固定卡片矩形。</summary>
        internal RectTransform Card => _card;
        /// <summary>真实材质和绑定状态，可用于确认三类牌的当前资源是否已装配。</summary>
        internal Image Face { get; private set; }
        /// <summary>局内手牌使用木面，无尽圣坛的原画卡使用自己的既有光泽。</summary>
        internal bool WoodFinish { get; private set; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态累计提交的卡面姿态次数，一次最多标脏该牌的全部可见图层。</summary>
        internal int VertexUpdates { get; private set; }
        /// <summary>一次绑定缓存的显示图层数量，供性能报告核对负载。</summary>
        internal int LayerCount => _layers.Length;
#endif

        /// <summary>在绑定期间一次装配透视和指定表面。有独立插画的牌额外保留插画层的深度。</summary>
        internal static CardFoilInteraction Attach(Button button, Image face, Graphic raised = null, bool woodFinish = true)
        {
            var owner = button.gameObject.AddComponent<CardFoilInteraction>();
            owner.Face = face;
            owner.WoodFinish = woodFinish;
            owner._card = (RectTransform)button.transform;
            owner._button = button;
            owner._tick = owner.TickPose;
            owner._layers = button.GetComponentsInChildren<Graphic>(true);
            foreach (Graphic layer in owner._layers)
            {
                // 新效果加在现有坐标、描边或排版效果后面，处理已经生成的真实图层网格。
                layer.gameObject.AddComponent<CardFoilMesh>().Bind(owner, layer, layer == raised);
            }
            return owner;
        }

        /// <summary>鼠标刚越过固定按钮边界时采集位置，触摸仍走原游戏按钮和滑动。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (eventData.pointerId >= 0)
            {
                return;
            }
            _inside = true;
            Follow(eventData);
        }

        /// <summary>持续移动只更新目标。插值使用同一个驱动，避免每次移动创建动画。</summary>
        public void OnPointerMove(PointerEventData eventData)
        {
            if (_inside && eventData.pointerId < 0)
            {
                Follow(eventData);
            }
        }

        /// <summary>离开时回到正面，刚好静止后退出帧更新。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (eventData.pointerId >= 0)
            {
                return;
            }
            _inside = false;
            _target = Vector2.zero;
            Schedule();
        }

        /// <summary>按钮原有点击、抽牌或拖牌发生之前让视觉回正，避免两次变换一起影响拖拽起点。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                _pressed = true;
                SnapRest();
            }
        }

        /// <summary>只有鼠标在卡面内抬手时才恢复悬停。触屏松手不留下鼠标悬停状态。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            _pressed = false;
            if (_inside && eventData.pointerId < 0)
            {
                Follow(eventData);
            }
        }

        /// <summary>读取稳定按钮内的标准化位置。按钮禁用或动效接管时不产生新的悬停状态。</summary>
        private void Follow(PointerEventData eventData)
        {
            if (_pressed || !_button.IsInteractable() || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _card, eventData.position, eventData.enterEventCamera, out Vector2 local))
            {
                return;
            }
            Rect rect = _card.rect;
            _target = new Vector2(
                Mathf.Clamp((local.x - rect.center.x) * 2f / Mathf.Max(rect.width, 1f), -1f, 1f),
                Mathf.Clamp((local.y - rect.center.y) * 2f / Mathf.Max(rect.height, 1f), -1f, 1f));
            if (Tilt != _target || Weight < 1f)
            {
                Schedule();
            }
        }

        /// <summary>按当前显示刷新率设置一次更新上限。静止卡面的材质由 GPU 绘制，不重建网格。</summary>
        private void Schedule()
        {
            if (!_scheduled && isActiveAndEnabled)
            {
                double refresh = Screen.currentResolution.refreshRateRatio.value;
                _posePeriod = 1d / (refresh >= 30d && refresh <= 240d ? refresh : 60d);
                _nextPose = _lastPose = Time.unscaledTimeAsDouble;
                _scheduled = RevMono.AddUpdate(_tick, this);
            }
        }

        /// <summary>积累非缩放时间，只在显示节奏到达时提交。到达目标后停止调度。</summary>
        private void TickPose()
        {
            if (!_button.IsInteractable())
            {
                SnapRest();
                return;
            }
            double now = Time.unscaledTimeAsDouble;
            if (now < _nextPose)
            {
                return;
            }
            float step = Mathf.Min((float)(now - _lastPose), 0.05f);
            _lastPose = now;
            // 保留刷新周期的原相位以减轻帧间抖动。迟到太久时从当前时刻接续，避免补画过期姿态。
            _nextPose = Math.Max(_nextPose + _posePeriod, now + _posePeriod * 0.5d);
            float targetWeight = _inside && !_pressed ? 1f : 0f;
            Vector2 next = Vector2.Lerp(Tilt, _target, 1f - Mathf.Exp(-20f * step));
            float weight = Mathf.MoveTowards(Weight, targetWeight, step * 6.5f);
            if ((next - _target).sqrMagnitude < 0.0001f && weight == targetWeight)
            {
                next = _target;
                StopTick();
            }
            Apply(next, weight);
        }

        /// <summary>更新共享姿态并只重建本卡相关的 Graphic；版面和其他牌不逐帧更新。</summary>
        private void Apply(Vector2 tilt, float weight)
        {
            if (Tilt == tilt && Weight == weight)
            {
                return;
            }
            Tilt = tilt;
            Weight = weight;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            VertexUpdates++;
#endif
            // 鼠标这一侧稍微靠近观察者。旋转只算一次，文字和图像共享同一透视。
            Rotation = Quaternion.Euler(tilt.y * 17f, -tilt.x * 18f, 0f);
            foreach (Graphic layer in _layers)
            {
                if (layer != null && layer.isActiveAndEnabled)
                {
                    layer.SetVerticesDirty();
                }
            }
        }

        /// <summary>翻面或按下时即时归零，清除剩余平滑。留在牌面内的鼠标可在下一次移动时重新取得姿态。</summary>
        internal void SnapRest()
        {
            _target = Vector2.zero;
            StopTick();
            if (_layers != null)
            {
                Apply(Vector2.zero, 0f);
            }
        }

        /// <summary>释放本卡持有的调度项。可从活动回调内调用，无需等待下一帧。</summary>
        private void StopTick()
        {
            if (_scheduled)
            {
                RevMono.RemoveUpdate(_tick);
                _scheduled = false;
            }
        }

        /// <summary>回池、关闭或空牌隐藏时清掉交互，下一次打开从正面开始。</summary>
        private void OnDisable()
        {
            _inside = _pressed = false;
            SnapRest();
        }
    }
}
