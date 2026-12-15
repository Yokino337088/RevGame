using System;
using DG.Tweening;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>读取固定按钮矩形里的鼠标和触摸位置，只更新显示网格。点击和拖曳仍由原有业务组件负责。</summary>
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
        /// <summary>负数代表本牌当前没有手指占用。UGUI 的触摸编号从零开始。</summary>
        private const int NoTouch = -1;
        /// <summary>只跟踪在这张牌上按下的第一个手指。松手、离开、拖曳接管或隐藏时复位。</summary>
        private int _touchPointer = NoTouch;
        /// <summary>鼠标是否仍在固定的命中区。触摸接管牌面时清掉鼠标悬停。</summary>
        private bool _inside;
        /// <summary>鼠标左键按住时暂时交给原有点击或拖曳。结束操作或隐藏时清除。</summary>
        private bool _pressed;
        /// <summary>平滑前目标取值每轴为 -1 到 1，零表示牌面中心。</summary>
        private Vector2 _target;
        /// <summary>已提交的平滑姿态。变体回落到零后不再重建任何图层。</summary>
        internal Vector2 Tilt { get; private set; }
        /// <summary>鼠标悬停或手指接触的显示权重，从 0 到 1 平滑变化。归零时只绘制静置木面。</summary>
        internal float Weight { get; private set; }
        /// <summary>本次姿态的双轴旋转，在一张牌各图层间共享。</summary>
        internal Quaternion Rotation { get; private set; } = Quaternion.identity;
        /// <summary>供图层投影和测试取点使用的固定卡片矩形。</summary>
        internal RectTransform Card => _card;
        /// <summary>普通木牌底图，同时承担按钮的点击命中。</summary>
        internal Image Face { get; private set; }
        /// <summary>只有选阵页提供金底叠层，局内手牌维持原单层画法。</summary>
        internal Image Highlight { get; private set; }
        /// <summary>从零到一的选中程度，独立于鼠标移入、按下、松开与触摸。</summary>
        internal float Selection { get; private set; }
        /// <summary>选中放大 8%，只改变投影后的位置，保留点击矩形。</summary>
        internal float DisplayScale => 1f + .08f * Selection;
        /// <summary>以设计画布像素计的上浮量，按最大倾角和上方战绩的间隙限制到 22。</summary>
        internal float Lift => 22f * Selection;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态读取真正参与浮雕投影的棋子层，核对底图和棋子没有绑反。</summary>
        internal Image Portrait { get; private set; }
        /// <summary>开发态累计提交的卡面姿态次数，一次最多标脏该牌的全部可见图层。</summary>
        internal int VertexUpdates { get; private set; }
        /// <summary>一次绑定缓存的显示图层数量，供性能报告核对负载。</summary>
        internal int LayerCount => _layers.Length;
#endif

        /// <summary>所有文字、木底与可选金底共用同一投影，只把棋子层额外抬高。</summary>
        internal static CardFoilInteraction Attach(Button button, Image face, Image raised, Image highlight = null)
        {
            var owner = button.gameObject.AddComponent<CardFoilInteraction>();
            owner.Face = face;
            owner.Highlight = highlight;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            owner.Portrait = raised;
#endif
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

        /// <summary>只在选阵变化时渐变金底。归零立即停画该层，静止后金边由 Shader 自行流动。</summary>
        internal void SetSelection(float amount)
        {
            amount = Mathf.Clamp01(amount);
            if (Highlight == null || Selection == amount)
            {
                return;
            }
            Selection = amount;
            Highlight.enabled = amount > 0f;
            Highlight.color = new Color(1f, 1f, 1f, amount);
            RefreshLayers();
        }

        /// <summary>局内拿起手牌时回弹。连续点按先收尾，避免把临时缩放累积到下一次。</summary>
        internal static void PunchSelected(Transform card)
        {
            card.DOKill(true);
            card.localScale = Vector3.one;
            card.DOPunchScale(Vector3.one * .1f, .28f, 6, .5f).SetUpdate(true).SetLink(card.gameObject);
        }

        /// <summary>只有鼠标越过命中区时立即采集位置。手指必须从本牌按下才取得显示控制权。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (eventData.pointerId >= 0 || _touchPointer != NoTouch)
            {
                return;
            }
            _inside = true;
            Follow(eventData);
        }

        /// <summary>跟随本牌持有的手指或鼠标，用同一个插值驱动更新牌面。</summary>
        public void OnPointerMove(PointerEventData eventData)
        {
            if (_touchPointer != NoTouch ? eventData.pointerId == _touchPointer : _inside && eventData.pointerId < 0)
            {
                Follow(eventData);
            }
        }

        /// <summary>指针离开固定命中区后回正，手指从其它牌滑入时不会接管该牌。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (eventData.pointerId >= 0)
            {
                ReleaseTouch(eventData.pointerId);
                return;
            }
            _inside = false;
            if (_touchPointer == NoTouch)
            {
                ReturnToRest();
            }
        }

        /// <summary>手指在木牌上按下时跟手，鼠标按下仍把视觉复位后交给原有操作。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _touchPointer != NoTouch)
            {
                return;
            }

            if (eventData.pointerId >= 0)
            {
                if (Follow(eventData))
                {
                    _touchPointer = eventData.pointerId;
                    _inside = false;
                }
                return;
            }

            _pressed = true;
            SnapRest();
        }

        /// <summary>松开归还本牌持有的手指，鼠标抬起后可恢复当前位置的悬停。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            if (eventData.pointerId >= 0)
            {
                ReleaseTouch(eventData.pointerId);
                return;
            }

            _pressed = false;
            if (_inside && _touchPointer == NoTouch)
            {
                Follow(eventData);
            }
        }

        /// <summary>无尽确认开始拖牌时立即收回该手指的倾斜，让原有箭头接管显示。</summary>
        internal void ReleaseTouchForDrag(int pointerId)
        {
            if (pointerId >= 0 && pointerId == _touchPointer)
            {
                SnapRest();
            }
        }

        /// <summary>只有本牌当前持有的手指能触发淡出，其它手指的离开或松手不干扰姿态。</summary>
        private void ReleaseTouch(int pointerId)
        {
            if (pointerId != _touchPointer)
            {
                return;
            }

            _touchPointer = NoTouch;
            ReturnToRest();
        }

        /// <summary>从当前显示姿态平滑回到直立，无需改动按钮位置。</summary>
        private void ReturnToRest()
        {
            _target = Vector2.zero;
            Schedule();
        }

        /// <summary>用固定牌槽换算局部坐标。触摸使用按下时的相机，按钮禁用或换算失败时拒绝接管。</summary>
        private bool Follow(PointerEventData eventData)
        {
            Camera camera = eventData.pointerId >= 0 ? eventData.pressEventCamera : eventData.enterEventCamera;
            if (_pressed || !_button.IsInteractable() || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _card, eventData.position, camera, out Vector2 local))
            {
                return false;
            }
            Rect rect = _card.rect;
            _target = new Vector2(
                Mathf.Clamp((local.x - rect.center.x) * 2f / Mathf.Max(rect.width, 1f), -1f, 1f),
                Mathf.Clamp((local.y - rect.center.y) * 2f / Mathf.Max(rect.height, 1f), -1f, 1f));
            if (Tilt != _target || Weight < 1f)
            {
                Schedule();
            }
            return true;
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
            float targetWeight = _touchPointer != NoTouch || (_inside && !_pressed) ? 1f : 0f;
            Vector2 next = Vector2.Lerp(Tilt, _target, 1f - Mathf.Exp(-20f * step));
            float weight = Mathf.MoveTowards(Weight, targetWeight, step * 6.5f);
            if ((next - _target).sqrMagnitude < 0.0001f && weight == targetWeight)
            {
                next = _target;
                StopTick();
            }
            Apply(next, weight);
        }

        /// <summary>整张牌共用一次旋转计算，鼠标和手指状态不改变选阵进度。</summary>
        private void Apply(Vector2 tilt, float weight)
        {
            if (Tilt == tilt && Weight == weight)
            {
                return;
            }
            Tilt = tilt;
            Weight = weight;
            Rotation = Quaternion.Euler(tilt.y * 17f, -tilt.x * 18f, 0f);
            RefreshLayers();
        }

        /// <summary>姿态或选中程度变化时只重建本卡的可见层，其余牌不受影响。</summary>
        private void RefreshLayers()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            VertexUpdates++;
#endif
            foreach (Graphic layer in _layers)
            {
                if (layer != null && layer.isActiveAndEnabled)
                {
                    layer.SetVerticesDirty();
                }
            }
        }

        /// <summary>翻面、拖曳接管或关闭时即时归零，并归还本牌持有的手指。</summary>
        internal void SnapRest()
        {
            _touchPointer = NoTouch;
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

        /// <summary>切到后台可能收不到松手事件，暂停时主动归还触摸并清理显示姿态。</summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused && _touchPointer != NoTouch)
            {
                SnapRest();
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
