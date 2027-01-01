using DG.Tweening;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>原按钮独占交互范围和业务事件。本组件只写图面的顶点，局外面板按树启用三端反馈。</summary>
    [DisallowMultipleComponent]
    internal sealed class ButtonFeedback : BaseMeshEffect, IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler, IPointerMoveHandler, ISubmitHandler, ISelectHandler, IDeselectHandler
    {
        /// <summary>首个按下的触点独占本次局外按钮反馈，松开、取消或隐藏时归还。</summary>
        private static ButtonFeedback _touchOwner;
        /// <summary>只对局外树启用新节奏，克隆出来的入口沿用模板设置。</summary>
        [SerializeField] private bool _front;
        /// <summary>原始按钮负责可用状态和点击，不为动效重复添加点击监听。</summary>
        private Button _button;
        /// <summary>实际显示的底图，可由换肤切到 SettingsInk 子图。</summary>
        private Graphic _face;
        /// <summary>章节卡保持描边位置，只给固定框内的原画发送按压状态。</summary>
        private ChapterPreviewHover _preview;
        /// <summary>三分量分别为图面缩放、竖向位移（设计像素）和暖色高光权重。</summary>
        private Vector3 _pose = Vector3.right;
        /// <summary>本段动画的连续起点。</summary>
        private Vector3 _start;
        /// <summary>本段动画的绝对目标，快速切换不会累计缩放。</summary>
        private Vector3 _end;
        /// <summary>上一帧实际速度，单位为属性值每秒。</summary>
        private Vector3 _velocity;
        /// <summary>将上一段速度换算到本段归一化时间。</summary>
        private Vector3 _tangent;
        /// <summary>该图面的唯一动画时钟。</summary>
        private Tween _tween;
        /// <summary>当前一段的非缩放时长，单位秒。</summary>
        private float _duration;
        /// <summary>最近一次写入的归一化时间。</summary>
        private float _progress;
        /// <summary>触摸压缩中心相对图面中心的偏量，绝不改写 RectTransform.pivot。</summary>
        private Vector2 _origin;
        /// <summary>只认当前按下的指针，退出和滚动均可撤销这次提交资格。</summary>
        private PointerEventData _held;
        /// <summary>真实鼠标是否位于控件内部，触摸永不写入悬停。</summary>
        private bool _hover;
        /// <summary>键盘导航进入控件的焦点表现。</summary>
        private bool _focus;
        /// <summary>按下用单调曲线，释放才允许轻微过冲。</summary>
        private bool _pressing;
        /// <summary>短触、键盘和原版脉冲播完压缩后立即回稳。</summary>
        private bool _release;
        /// <summary>仅在占用指针或焦点时检查锁定变化。</summary>
        private bool _watching;

        /// <summary>沿用旧版入口，局外宿主稍后可原地升级已装配的反馈。</summary>
        internal static void Attach(Transform root, params string[] paths)
        {
            foreach (string path in paths)
            {
                Attach(root.Find(path)?.GetComponent<Button>());
            }
        }

        /// <summary>普通战中按钮保留原有底图脉冲，避免改变技能与卡牌的交互。</summary>
        internal static void Attach(Button button)
        {
            if (button != null && button.targetGraphic != null && button.targetGraphic.gameObject == button.gameObject)
            {
                Install(button, false);
            }
        }

        /// <summary>页面完成绑定或局部列表新增后扫描一次对应子树，包含尚未显示的按钮。</summary>
        internal static void AttachTree(Transform root)
        {
            if (root == null)
            {
                return;
            }
            // 预制体的折叠页也要接管，但不为每次开关、搜索或切页分配临时按钮数组。
            using (UnityEngine.Pool.ListPool<Button>.Get(out var buttons))
            {
                root.GetComponentsInChildren(true, buttons);
                foreach (Button button in buttons)
                {
                    AttachFront(button);
                }
            }
        }

        /// <summary>动态行可在创建时单独调用，已有反馈只升级一次。</summary>
        internal static void AttachFront(Button button)
        {
            if (button == null || (button.TryGetComponent<ButtonFeedback>(out var installed) && installed._front))
            {
                return;
            }
            Graphic target = button.targetGraphic;
            if (target != null && target.transform.IsChildOf(button.transform))
            {
                Install(button, true);
            }
        }

        /// <summary>原生动画按钮和闪卡有专用绘制路径。旧脉冲升级前先停表，还原旧姿态。</summary>
        private static void Install(Button button, bool front)
        {
            if (button.transition == Selectable.Transition.Animation || button.TryGetComponent<CardFoilInteraction>(out _))
            {
                return;
            }
            if (!button.TryGetComponent(out ButtonFeedback feedback))
            {
                feedback = button.gameObject.AddComponent<ButtonFeedback>();
            }
            if (front && !feedback._front)
            {
                feedback.ResetFeedback();
                feedback._front = true;
            }
        }

        /// <summary>复制按钮也从自身读取事件所有者，按实际图面延迟绑定网格。</summary>
        protected override void Awake()
        {
            base.Awake();
            _button = GetComponent<Button>();
        }

        /// <summary>必须仍可交互。动画主开关只管理新增的局外轨道。</summary>
        private bool Available => isActiveAndEnabled && _button != null && _button.isActiveAndEnabled &&
            _button.IsInteractable() && (!_front || FrontMotion.Enabled && !FrontMotion.Reduced);

        /// <summary>按这次事件的来源判定鼠标。浏览器中的触摸不会留下悬停。</summary>
        private static bool Mouse(PointerEventData data)
        {
            return data.pointerId < 0 && !FrontMotion.Phone;
        }

        /// <summary>鼠标接近时 Windows 浮起，网页仅改变高光，触摸留给按下事件。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!Available || eventData.pointerId >= 0 || _held != null)
            {
                return;
            }
            if (!_front)
            {
                LegacyPulse(1.04f, .11f);
            }
            else if (Mouse(eventData) && eventData.pointerPress == null)
            {
                _hover = true;
                Rest(true);
            }
        }

        /// <summary>拖出即取消。即使手指移回原按钮，本次抬起也不再触发点击。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (!_front)
            {
                if (eventData.pointerId < 0)
                {
                    Move(Vector3.right, .12f, false, false);
                }
                return;
            }
            if (_held != null && _held.pointerId == eventData.pointerId)
            {
                CancelPress();
            }
            else if (_hover && eventData.pointerId < 0)
            {
                _hover = false;
                Rest(false);
            }
        }

        /// <summary>左键或第一个触点按住目标，不抢走 ScrollRect 的拖拽处理权。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !Available)
            {
                return;
            }
            if (!_front)
            {
                LegacyPulse(.96f, .065f);
                return;
            }
            if (_held != null || (eventData.pointerId >= 0 && _touchOwner != null))
            {
                eventData.eligibleForClick = false;
                return;
            }
            _held = eventData;
            if (eventData.pointerId >= 0)
            {
                _touchOwner = this;
            }
            _focus = false;
            _hover = Mouse(eventData);
            _origin = Vector2.zero;
            if (!_hover && RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,
                eventData.position, eventData.pressEventCamera, out Vector2 local))
            {
                _origin = (local - ((RectTransform)transform).rect.center) * .6f;
            }
            Press(false);
        }

        /// <summary>手指移动越过设备拖拽阈值即撤销按态。鼠标交给退出事件与滚动容器。</summary>
        public void OnPointerMove(PointerEventData eventData)
        {
            if (_held == null || eventData.pointerId != _held.pointerId)
            {
                return;
            }
            float pixels = EventSystem.current != null ? EventSystem.current.pixelDragThreshold : 10f;
            if (eventData.dragging || (eventData.pointerId >= 0 && (eventData.position - eventData.pressPosition).sqrMagnitude > pixels * pixels))
            {
                CancelPress();
            }
        }

        /// <summary>只结束原指针的按压。极短点按让图面先压下，原按钮的业务不必等待。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (_held == null || _held.pointerId != eventData.pointerId)
            {
                return;
            }
            if (eventData.dragging || !Available)
            {
                CancelPress();
                return;
            }
            DropPointer();
            if (_pressing && _tween != null && _progress < .5f)
            {
                _release = true;
            }
            else
            {
                Rest(false);
            }
        }

        /// <summary>仅方向键和导航进入时显示焦点，不把触摸选中误判为悬停。</summary>
        public void OnSelect(BaseEventData eventData)
        {
            if (_front && !(eventData is PointerEventData) && !FrontMotion.Phone && Available)
            {
                _focus = true;
                Rest(true);
            }
        }

        /// <summary>焦点离去时只撤销本控件的高光，不打断正在进行的鼠标按压。</summary>
        public void OnDeselect(BaseEventData eventData)
        {
            if (_focus)
            {
                _focus = false;
                if (_held == null)
                {
                    Rest(false);
                }
            }
        }

        /// <summary>键盘提交由原按钮执行。提交过程中面板可能已关闭，此时不能再起动画。</summary>
        public void OnSubmit(BaseEventData eventData)
        {
            if (!Available || _held != null)
            {
                return;
            }
            if (_front)
            {
                _origin = Vector2.zero;
                Press(true);
            }
            else
            {
                LegacyPulse(.96f, .065f);
            }
        }

        /// <summary>移动或失焦取消后释放首指所有权，保留其他控件的输入状态。</summary>
        private void DropPointer()
        {
            if (_touchOwner == this)
            {
                _touchOwner = null;
            }
            _held = null;
        }

        /// <summary>只撤销这次按压的点击资格，滚动和拖拽仍由原输入模块接收。</summary>
        private void CancelPress()
        {
            _held.eligibleForClick = false;
            DropPointer();
            _hover = false;
            Rest(false);
        }

        /// <summary>接入稿的按压时长和目标倍率。章卡只改预览图，不挤压外框。</summary>
        private void Press(bool release)
        {
            bool web = FrontMotion.Web;
            bool phone = FrontMotion.Phone;
            float ratio = web ? .979f : phone ? .949f : .966f;
            Move(new Vector3(ratio, -4f, .74f), web ? .068f : phone ? .083f : .074f, true, release);
        }

        /// <summary>Windows 回到悬停姿态，网页保留原尺寸与描边，触屏回到静息。</summary>
        private void Rest(bool entering)
        {
            bool active = _hover || _focus;
            bool lift = active && !FrontMotion.Web && !FrontMotion.Phone;
            Vector3 target = new Vector3(lift ? 1.019f : 1f, lift ? 4f : 0f, active ? (FrontMotion.Web ? .95f : .54f) : 0f);
            float duration = entering ? .13f : FrontMotion.Web ? .188f : FrontMotion.Phone ? .319f : .258f;
            Move(target, duration, false, false);
        }

        /// <summary>只在战中保留以前的单次按压和自动归位。</summary>
        private void LegacyPulse(float scale, float seconds)
        {
            Move(new Vector3(scale, 0f, 0f), seconds, true, true);
        }

        /// <summary>关联实际显示的 Graphic。换肤后旧图先清理，子节点仅加网格修饰，不新增射线。</summary>
        private bool BindFace()
        {
            Graphic next = _button.targetGraphic;
            if (next == null || !next.transform.IsChildOf(transform) || TryGetComponent<CardFoilInteraction>(out _))
            {
                return false;
            }
            if (next == _face)
            {
                return true;
            }
            if (_face != null)
            {
                _face.SetVerticesDirty();
            }
            _face = next;
            _preview = next is SettingsInk && next.name == "ChapterInk"
                ? GetComponentInChildren<ChapterPreviewHover>(true) : null;
            if (next.gameObject != gameObject)
            {
                if (!next.TryGetComponent(out ButtonFeedbackFace mesh))
                {
                    mesh = next.gameObject.AddComponent<ButtonFeedbackFace>();
                }
                mesh.Owner = this;
            }
            return true;
        }

        /// <summary>一条非缩放时间轴驱动三项反馈。换向时保存实际位置和速度，旧动画不补发完成回调。</summary>
        private void Move(Vector3 target, float seconds, bool down, bool release)
        {
            if (!Available || !BindFace())
            {
                ResetFeedback();
                return;
            }
            _tween?.Kill(false);
            _start = _pose;
            _end = target;
            _duration = seconds;
            _tangent = _velocity * seconds;
            _progress = 0f;
            _pressing = down;
            _release = release;
            if (_preview != null)
            {
                _preview.SetPressed(down);
            }
            Watch(_front && (_held != null || _hover || _focus));
            _tween = DOVirtual.Float(0f, 1f, seconds, Sample).SetEase(Ease.Linear).SetUpdate(true)
                .SetRecyclable(false).OnComplete(Arrive);
        }

        /// <summary>用同一条弹簧曲线和其单位初速响应分别采样位移与惯性，高光单调过渡。</summary>
        private void Sample(float t)
        {
            if (!Available || _face == null || _face != _button.targetGraphic)
            {
                ResetFeedback();
                return;
            }
            float smooth = t * t * (3f - 2f * t);
            Vector3 next;
            if (!_front)
            {
                next = Vector3.LerpUnclamped(_start, _end, t * (2f - t));
            }
            else if (_pressing)
            {
                next = Vector3.LerpUnclamped(_start, _end, smooth);
            }
            else
            {
                FrontMotion.SpringPair(t, out float curve, out float carry);
                next = Vector3.LerpUnclamped(_start, _end, curve) + _tangent * carry;
                next.z = Mathf.Lerp(_start.z, _end.z, smooth);
            }
            float seconds = (t - _progress) * _duration;
            if (seconds > 0f)
            {
                _velocity = (next - _pose) / seconds;
            }
            _progress = t;
            _pose = next;
            _face.SetVerticesDirty();
        }

        /// <summary>到位后保持按态。极短点按、键盘及旧脉冲在这里交还给回稳段。</summary>
        private void Arrive()
        {
            _tween = null;
            _velocity = Vector3.zero;
            if (_release)
            {
                if (_front)
                {
                    Rest(false);
                }
                else
                {
                    Move(Vector3.right, .14f, false, false);
                }
            }
        }

        /// <summary>只有实际接触中的按钮注册检查。锁定或换肤时及时清理静止的悬停与按态。</summary>
        private void Watch(bool active)
        {
            if (active == _watching)
            {
                return;
            }
            if (active)
            {
                _watching = RevMono.AddUpdate(CheckControl, this);
            }
            else
            {
                RevMono.RemoveUpdate(CheckControl);
                _watching = false;
            }
        }

        /// <summary>可用性来自业务层。输入被收回后取消等待中的按压。</summary>
        private void CheckControl()
        {
            if (!Available || _face == null || _face != _button.targetGraphic)
            {
                ResetFeedback();
            }
        }

        /// <summary>同节点图面直接使用该网格修饰器。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            Paint(graphic, vertices);
        }

        /// <summary>围绕按钮局部坐标变换顶点。章卡边框和触摸热区不移动，网页顶部轻提暖色。</summary>
        internal void Paint(Graphic face, VertexHelper vertices)
        {
            if (face == null || face != _face || !isActiveAndEnabled || _pose == Vector3.right)
            {
                return;
            }
            Rect rect = face.rectTransform.rect;
            bool chapter = _preview != null;
            Vector3 center = rect.center + _origin;
            UIVertex vertex = default;
            for (int i = 0; i < vertices.currentVertCount; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                if (!chapter)
                {
                    vertex.position = center + (vertex.position - center) * _pose.x + Vector3.up * _pose.y;
                }
                if (_pose.z > 0f)
                {
                    float sheen = Mathf.InverseLerp(rect.yMin, rect.yMax, vertex.position.y) * _pose.z;
                    Color32 c = vertex.color;
                    c.g = (byte)(c.g * (1f - .05f * sheen));
                    c.b = (byte)(c.b * (1f - .21f * sheen));
                    vertex.color = c;
                }
                vertices.SetUIVertex(vertex, i);
            }
        }

        /// <summary>归还本按钮持有的指针和动画，复用时不留下上一帧的倍率。</summary>
        private void ResetFeedback()
        {
            Watch(false);
            if (_held != null)
            {
                _held.eligibleForClick = false;
                DropPointer();
            }
            _hover = _focus = _release = false;
            _tween?.Kill(false);
            _tween = null;
            _velocity = Vector3.zero;
            _origin = Vector2.zero;
            _pose = Vector3.right;
            if (_face != null)
            {
                _face.SetVerticesDirty();
            }
        }

        /// <summary>浏览器切出或桌面丢焦，清除仍在等待的抬起事件。</summary>
        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                ResetFeedback();
            }
        }

        /// <summary>移动端系统中断按压时恢复静息。</summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                ResetFeedback();
            }
        }

        /// <summary>隐藏、关闭与回池共用一条清理路径。</summary>
        protected override void OnDisable()
        {
            ResetFeedback();
            base.OnDisable();
        }
    }
}
