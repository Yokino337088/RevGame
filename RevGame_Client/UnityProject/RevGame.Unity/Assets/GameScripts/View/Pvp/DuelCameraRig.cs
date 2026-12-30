using RevGame.Pvp.Duel;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>双人镜头跟随确认坐标横移，命中时叠加短促二维冲击。画布比例和操作区独立。</summary>
    public sealed partial class DuelCameraRig : MonoBehaviour
    {
        // 决斗舞台的全屏矩形，轴心与角色锚点一致。
        public RectTransform Fighters;
        // 单张小镇全景放在舞台的第一层；横向结界位置对应画中的两根晶柱。
        public Image Backdrop;
        // 与原生边界对齐的两道结界，常驻舞台，触边才提高亮度。
        public DuelArenaFxGraphic LeftWard, RightWard;

        // 全景里两根晶柱中心的横向归一化间距，属于美术定位。
        private const float PillarSpan = .658f;
        // 广场靠近罗盘的站立线距原画底边四分之一，角色脚底低于自身中心 172 个设计像素。
        public const float FloorRatio = .25f;
        // 背景和角色共用同一舞台偏移，避免改变战斗坐标。
        private float _stageY;
        /// <summary>角色与技能的共同取景层。缩放以脚底为基准，不移动结界、全景、HUD 或按钮。</summary>
        private RectTransform _castLayer;
        /// <summary>越接近接触点，双人构图越靠近画幅中心。只用于原生判伤之后的显示。</summary>
        private float _framing;
        /// <summary>本次渲染取样的中点，含本机平移插值。只在取景层补偿，镜头跟随仍读取确认坐标。</summary>
        private float _drawCenter;
        /// <summary>原画一像素占多少个画布单位，供席位徽记和实拍测量共用。</summary>
        internal float PresentationScale { get; private set; } = 1;
        // 结界扫亮、扩散和回落共占用的表现秒数。
        private const float WardSeconds = .58f;
        // 相机中心是相对舞台原点的设计像素；速度状态由 SmoothDamp 连续积累。
        private float _center, _centerSpeed;
        // 不随角色位置变动的裁切参数。只有窗口或底图变更才重算并触发布局。
        private Vector2 _viewport;
        /// <summary>保存背景精灵图，供围棋棋盘表现读取。</summary>
        private Sprite _backdropSprite;
        /// <summary>保存缩放比例，供围棋棋盘表现读取；保存一半视图，供围棋棋盘表现读取；保存滚动限制，供围棋棋盘表现读取。</summary>
        private float _scale, _halfView, _scrollLimit;
        /// <summary>本次冲击起点，非缩放秒。直接按时间采样，掉帧时不延长震屏。</summary>
        private float _impactStart;
        /// <summary>根据招式确定的衰减时长，零表示无震动。</summary>
        private float _impactSeconds;
        /// <summary>沿来力方向的峰值位移，单位设计像素。两轴均小于背景预留边距。</summary>
        private Vector2 _impactOffset;
        // 第一次采样直接取开局位置，避免从编辑器构图突然划过场地。
        private bool _initialized;
        // 两席上一次碰到的边界，0 为场内；持续顶住时不会每帧触发。
        private int _firstEdge, _secondEdge;
        // 两道结界上次触发的绝对表现秒数。
        private float _leftAt = float.NegativeInfinity, _rightAt = float.NegativeInfinity;
        /// <summary>保存左侧阶段，供围棋棋盘表现读取；保存右侧阶段，供围棋棋盘表现读取。</summary>
        private float _leftPhase = -1, _rightPhase = -1;
        // 结界平时是浅青，触发后用更明亮的白青轮廓压住场地边缘。
        private static readonly Color WardColor = new Color(.30f, .96f, .84f);

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 以真实播放帧计数，验收能核对撞边只触发一次。
        internal int LeftTouchesForCheck { get; private set; }
        /// <summary>读取当前右侧触摸适用检查，由所属对象在状态变化时更新。</summary>
        internal int RightTouchesForCheck { get; private set; }
#endif

        /// <summary>仅在擂台创建时调用一次。把原有角色与出招图放入同一坐标系，再由双翼和爆点各自选择前后顺序。</summary>
        internal void BindStage(Image first, Image second, DuelStrikeEffects effects)
        {
            BindTerrace();
            if (_castLayer != null)
            {
                return;
            }
            _castLayer = new GameObject("DuelChoreography", typeof(RectTransform)).GetComponent<RectTransform>();
            _castLayer.SetParent(Fighters, false);
            _castLayer.anchorMin = _castLayer.anchorMax = Fighters.pivot;
            _castLayer.sizeDelta = Vector2.zero;
            first.transform.SetParent(_castLayer, false);
            second.transform.SetParent(_castLayer, false);
            effects.First.transform.SetParent(_castLayer, false);
            effects.Second.transform.SetParent(_castLayer, false);
            effects.FirstImpact.transform.SetParent(_castLayer, false);
            effects.SecondImpact.transform.SetParent(_castLayer, false);
        }

        /// <summary>从待机画幅平滑过渡到原稿近景。位置先按原舞台比例换算，普通移动和跳跃的屏幕距离不受近景倍率影响。</summary>
        internal void FrameActors(float focus, float magnification, ref Vector2 first, ref Vector2 second)
        {
            Vector2 viewport = Fighters.rect.size;
            if (viewport.x < 1 || viewport.y < 1 || _castLayer == null)
            {
                return;
            }
            if (_backdropSprite != Backdrop.sprite || _viewport != viewport)
            {
                FitBackdrop(viewport, Backdrop.sprite);
            }
            _framing = focus;
            _drawCenter = (first.x + second.x) * .5f;
            // 以 1920 × 1080、480 像素的原画框为基准。窄画幅保护双人横向空间，超宽屏保护头顶与脚下。
            float fit = Mathf.Min(1, Mathf.Min(viewport.x / 1500f, viewport.y / 1080f));
            PresentationScale = magnification * fit;
            float ratio = PresentationScale / _scale;
            if (_castLayer.localScale.x != ratio)
            {
                _castLayer.localScale = new Vector3(ratio, ratio, 1);
            }
            first /= ratio;
            second /= ratio;
        }

        /// <summary>按权威横坐标识别从场内碰到左右边界的事件，传入单位为千分格。</summary>
        internal void ObserveBounds(int firstX, int secondX)
        {
            int first = Edge(firstX);
            int second = Edge(secondX);
            if ((first == -1 && first != _firstEdge) || (second == -1 && second != _secondEdge))
            {
                _leftAt = Time.unscaledTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                LeftTouchesForCheck++;
#endif
            }
            if ((first == 1 && first != _firstEdge) || (second == 1 && second != _secondEdge))
            {
                _rightAt = Time.unscaledTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                RightTouchesForCheck++;
#endif
            }
            _firstEdge = first;
            _secondEdge = second;
        }

        // 视觉边界使用同一份原生配置，不拿图片边缘判断能否继续移动。
        private static int Edge(int x)
        {
            return x <= -DuelConfig.ArenaExtent ? -1 : x >= DuelConfig.ArenaExtent ? 1 : 0;
        }

        /// <summary>同帧互击居中。重击主拍期间拒绝较弱的镜头抢占，轻扫与空挥不重置震动。</summary>
        internal void Kick(Vector2 impulse, int facing, float seconds)
        {
            if (seconds <= 0 || !GameDisplaySettings.Budget.Enabled(RevVisualMute.Shake))
            {
                return;
            }
            float now = Time.unscaledTime;
            if (now - _impactStart < _impactSeconds * .6f && impulse.sqrMagnitude < _impactOffset.sqrMagnitude)
            {
                return;
            }
            _impactStart = now;
            _impactSeconds = seconds;
            _impactOffset = facing == 0
                ? new Vector2(0, -impulse.magnitude * .7f)
                : new Vector2(impulse.x * facing, impulse.y);
        }

        /// <summary>换局或重连取消尚未播完的镜头，不干预双方跟随速度。</summary>
        internal void ResetKick()
        {
            ResetTerrace();
            _impactSeconds = 0;
            _impactOffset = Vector2.zero;
            _framing = 0;
        }

        /// <summary>以两席确认坐标构图，方向冲击只叠加在舞台，HUD、触屏坐标和相机跟随速度保持独立。</summary>
        public void Paint(float blackX, float whiteX, float seconds)
        {
            Vector2 viewport = Fighters.rect.size;
            if (viewport.x < 1 || viewport.y < 1)
            {
                return;
            }
            if (_backdropSprite != Backdrop.sprite || _viewport != viewport)
            {
                FitBackdrop(viewport, Backdrop.sprite);
            }

            float left = Mathf.Min(blackX, whiteX);
            float right = Mathf.Max(blackX, whiteX);
            float dt = Mathf.Min(seconds, .05f);
            const float bodyMargin = 170;
            float middle = (blackX + whiteX) * .5f;
            if (!_initialized)
            {
                _center = middle;
                _initialized = true;
            }

            // 给普通步法留出死区。双人中点持续向一侧移动时才缓慢横移，边界校正负责留住双方。
            const float deadZone = 96;
            float shift = middle - _center;
            float desiredCenter = middle - Mathf.Clamp(shift, -deadZone, deadZone);
            float minCenter = Mathf.Max(-_scrollLimit, right + bodyMargin - _halfView);
            float maxCenter = Mathf.Min(_scrollLimit, left - bodyMargin + _halfView);
            desiredCenter = Mathf.Clamp(desiredCenter, minCenter, maxCenter);
            _center = Mathf.Clamp(Mathf.SmoothDamp(_center, desiredCenter, ref _centerSpeed, .35f, 580, dt), minCenter, maxCenter);
            Vector2 position = new Vector2(-_center * _scale, _stageY);
            Vector2 pinned = Vector2.zero;
            if (_impactSeconds > 0)
            {
                float phase = (Time.unscaledTime - _impactStart) / _impactSeconds;
                if (phase >= 1 || !GameDisplaySettings.Budget.Enabled(RevVisualMute.Shake))
                {
                    _impactSeconds = 0;
                }
                else
                {
                    // 轻击只做一次回弹，重击增加快速余震。鸦宴沿纵向复位，地面第二拍不再推镜。
                    float cycles = _impactSeconds < .1f ? 1.7f : 3f;
                    float pulse = Mathf.Cos(phase * Mathf.PI * cycles) * (1 - phase) * (1 - phase);
                    Vector2 kick = _impactOffset * pulse;
                    position += kick;
                    // 地面在命中首拍立即响应；近景的身体和爆点一起定住约两张 60 Hz 画面，再接回剩余回弹。
                    float elapsed = Time.unscaledTime - _impactStart;
                    pinned = kick * (_framing * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.033f, .055f, elapsed))));
                }
            }
            if (_castLayer != null)
            {
                // 设计稿脚跟位于 835/1080，距离原画中心 204 个设计像素。脚底锚定后，倍率变化不产生腾空。
                float floor = viewport.y * (245f / 1080f);
                float y = floor + 204 * PresentationScale - viewport.y * Fighters.pivot.y - _stageY;
                Vector2 offset = new Vector2((_center - _drawCenter) * _framing, y / _scale) - pinned / _scale;
                if (_castLayer.anchoredPosition != offset)
                {
                    _castLayer.anchoredPosition = offset;
                }
            }
            if (Fighters.anchoredPosition != position)
            {
                Fighters.anchoredPosition = position;
            }
            PaintWard(LeftWard, _leftAt, ref _leftPhase);
            PaintWard(RightWard, _rightAt, ref _rightPhase);
        }

        // 固定边距能同时容纳两席。角色变化只移动舞台，不触碰底图尺寸或缩放。
        private void FitBackdrop(Vector2 viewport, Sprite sprite)
        {
            _viewport = viewport;
            _backdropSprite = sprite;
            const float bodyMargin = 170;
            float arenaWidth = DuelConfig.ArenaExtent * PvpDuelView.ArenaScale * 2f;
            _scale = Mathf.Min(1, viewport.x * .96f / (arenaWidth + bodyMargin * 2));
            _halfView = viewport.x * .48f / _scale;
            float artWidth = Mathf.Max(arenaWidth / PillarSpan, (viewport.x + 46) / _scale);
            _scrollLimit = Mathf.Max(0, (artWidth - (viewport.x + 40) / _scale) * .5f);
            Fighters.localScale = new Vector3(_scale, _scale, 1);
            RectTransform art = Backdrop.rectTransform;
            const float artFloor = -172f;
            // 横屏以四分之一屏高为脚底基准。超宽屏避免抬高舞台，震屏时上下各留出余量。
            _stageY = Mathf.Min(0, viewport.y * (FloorRatio - Fighters.pivot.y) - artFloor * _scale);
            float anchorY = viewport.y * Fighters.pivot.y + _stageY;
            float bottom = (anchorY + 22) / _scale + artFloor;
            float top = (viewport.y - anchorY + 22) / _scale - artFloor;
            Rect source = sprite.rect;
            art.pivot = new Vector2(.5f, FloorRatio);
            art.sizeDelta = new Vector2(artWidth, Mathf.Max(artWidth * source.height / source.width,
                Mathf.Max(bottom / FloorRatio, top / (1 - FloorRatio))));
            art.anchoredPosition = new Vector2(0, artFloor);
        }

        // 触发后立即闪亮，法纹向上扫过，再缓慢回落到常驻的浅色提示。
        private static void PaintWard(DuelArenaFxGraphic ward, float started, ref float previous)
        {
            float phase = Mathf.Clamp01((Time.unscaledTime - started) / WardSeconds);
            if (previous == phase)
            {
                return;
            }
            previous = phase;
            Color tint = WardColor;
            tint.a = .14f + .86f * (1 - Mathf.SmoothStep(0, 1, phase));
            ward.color = tint;
            ward.Paint(DuelArenaFxGraphic.Shape.Ward, phase);
        }
    }
}
