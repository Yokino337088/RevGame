using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>战斗按键在触点按下时提交一次意图。缩放和能量提示只作用于子层，不改变圆形触点范围。</summary>
    public sealed class DuelPressButton : Button
    {
        /// <summary>图标、按压高光和标题一起随绘制层缩放。</summary>
        private RectTransform _art;
        /// <summary>技能冷色图案，能量不足时压低亮度。</summary>
        private Image _icon;
        /// <summary>能量不足时使用独立低饱和原画，不给整个按钮乘黑。</summary>
        private Image _rest;
        /// <summary>键盘提示与按钮共用同一个回弹时钟。</summary>
        private Image _key;
        /// <summary>按下时给键帽上的字母补足对比度。</summary>
        private Text _letter;
        /// <summary>松开后恢复预制体上的原始字色。</summary>
        private Color _ink;
        /// <summary>触点或键盘提交后高亮的内圈。</summary>
        private Image _ring;
        /// <summary>剩余能量相对于本招消耗的弧线，只在技能按钮存在。</summary>
        private Image _charge;
        /// <summary>大招可用、掠羽可破印时显示的外圈。</summary>
        private Image _glow;
        /// <summary>绑定时预热，销毁时解除，连按只重新启动当前按钮的补间。</summary>
        private Tween _press;
        /// <summary>连按开始时所处的绘制倍率。</summary>
        private float _startScale;
        /// <summary>同一帧的指针与输入回执共用一次视觉反馈。</summary>
        private int _lastFrame = -1;

        /// <summary>HUD 初次绑定时一次性读取预制体，不在响应输入时查找组件。</summary>
        internal void Prepare(Transform key)
        {
            _key = key.GetComponent<Image>();
            _letter = key.Find("Key").GetComponent<Text>();
            _ink = _letter.color;
            _art = (RectTransform)transform.Find("Art");
            _rest = _art.Find("Rest")?.GetComponent<Image>();
            _icon = _art.Find("Icon").GetComponent<Image>();
            _ring = _art.Find("Ring").GetComponent<Image>();
            _charge = _art.Find("Charge")?.GetComponent<Image>();
            _glow = _art.Find("Glow")?.GetComponent<Image>();
            _press = DOVirtual.Float(0, 1, .14f, DrawPress).SetEase(Ease.Linear).SetUpdate(true).SetAutoKill(false).Pause();
        }

        /// <summary>能量不足仍可提交意图，由原生缓冲和输入回执明确告知未能出招的原因。</summary>
        internal void SetEnergy(int energy, int cost, bool accent)
        {
            bool ready = energy >= cost;
            _icon.enabled = ready;
            _rest.enabled = !ready;
            _charge.fillAmount = ready ? 0 : energy / (float)cost;
            _glow.enabled = ready && accent;
        }

        /// <summary>从当前状态接续按压反馈，键盘与触控只改变同一个绘制层。</summary>
        internal void Pulse()
        {
            if (_press == null || !isActiveAndEnabled || _lastFrame == Time.frameCount)
            {
                return;
            }
            _lastFrame = Time.frameCount;
            _startScale = _art.localScale.x;
            _press.Restart();
        }

        /// <summary>短按轻缩到九成，内圈随回弹逐渐消失。</summary>
        private void DrawPress(float t)
        {
            float scale = t < .25f ? Mathf.SmoothStep(_startScale, .91f, t * 4) :
                t < .77f ? Mathf.SmoothStep(.91f, 1.015f, (t - .25f) / .52f) :
                Mathf.SmoothStep(1.015f, 1, (t - .77f) / .23f);
            _art.localScale = Vector3.one * scale;
            float glow = 1 - Mathf.SmoothStep(0, 1, t);
            _key.color = Color.Lerp(Color.white, new Color(.09f, .48f, .44f), glow);
            _letter.color = Color.Lerp(_ink, Color.white, glow);
            _ring.enabled = t < 1;
            _ring.canvasRenderer.SetAlpha(1 - t);
        }

        /// <summary>进入回放、结算或临时隐藏按钮时停止并回到未按下姿势。</summary>
        protected override void OnDisable()
        {
            if (_press != null)
            {
                _press.Pause();
                DrawPress(1);
                _lastFrame = -1;
            }
            base.OnDisable();
        }

        /// <summary>按钮随 HUD 实例销毁后释放预热补间，防止残留场景节点。</summary>
        protected override void OnDestroy()
        {
            _press?.Kill();
            base.OnDestroy();
        }

        /// <summary>按下时进入按压状态，再给决斗输入缓冲一次边沿。</summary>
        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            if (eventData.button == PointerEventData.InputButton.Left && IsActive() && IsInteractable())
            {
                Pulse();
                onClick.Invoke();
            }
        }

        // 同一触点随后抬起时只恢复视觉状态，避免重复提交招式。
        public override void OnPointerClick(PointerEventData eventData)
        {
        }
    }
}
