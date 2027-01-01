using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>每个面板或子页只持有一个非缩放时钟。相同层的文字、图标与底图共享一个采样值。</summary>
    [DisallowMultipleComponent]
    internal sealed class FrontMotionPlayer : MonoBehaviour
    {
        /// <summary>记录一组图形的相对位移，所有数值仅在绘制时消费。</summary>
        internal sealed class Layer
        {
            /// <summary>围绕原控件中心缩放，不改枢轴。</summary>
            internal RectTransform Pivot;
            /// <summary>设计坐标的初始偏移量。</summary>
            internal Vector2 Offset;
            /// <summary>相对于原尺寸的初始收缩比例。</summary>
            internal float Shrink;
            /// <summary>从主时钟起算的延迟比例。</summary>
            internal float Delay;
            /// <summary>上一帧的归一化进度，可能轻微超调。</summary>
            internal float Position;
            /// <summary>每秒的进度变化，反向时用作初速。</summary>
            internal float Velocity;
            /// <summary>本段的起始进度。</summary>
            internal float From;
            /// <summary>本段的归一化切线。</summary>
            internal float Tangent;
            /// <summary>本段起始透明度。</summary>
            internal float FromAlpha;
            /// <summary>图形当前透明度，仅乘到本次顶点颜色上。</summary>
            internal float Alpha;
            /// <summary>满幅底图与遮罩不移动。</summary>
            internal bool Fixed;

            /// <summary>保留换向位置和速度，首轮按实际层次错峰。</summary>
            internal void Begin(float duration, bool reverse, int order)
            {
                From = Position;
                FromAlpha = Alpha;
                Tangent = Mathf.Clamp(Velocity * duration, -2.7f, 2.7f);
                Delay = reverse || Fixed ? 0f : Mathf.Min(.32f, order * FrontMotion.Stagger / duration);
            }

            /// <summary>入场是阻尼弹簧，退出末段平稳减速，Alpha 单调接近目标。</summary>
            internal void Sample(float time, bool entering)
            {
                float u = Mathf.Clamp01((time - Delay) / (1f - Delay));
                float previous = Position;
                if (entering)
                {
                    float distance = 1f - From;
                    Position = Mathf.Abs(distance) < .0001f ? 1f :
                        From + distance * FrontMotion.Spring(u, Tangent / distance);
                }
                else
                {
                    float remaining = 1f - u;
                    Position = remaining * remaining * remaining * (From * (1f + 3f * u) + Tangent * u);
                }
                float dt = Time.unscaledDeltaTime;
                if (time > 0f && dt > 0f)
                {
                    Velocity = (Position - previous) / dt;
                }
                Alpha = Mathf.SmoothStep(FromAlpha, entering ? 1f : 0f, u * (entering && !Fixed ? 1.7f : 1f));
            }
        }

        /// <summary>只在开关瞬间查询当前可见的图形，避免长期轮询。</summary>
        private readonly List<Graphic> _graphics = new List<Graphic>();
        /// <summary>本次播放关联的图面，较新的子页可以独立接管。</summary>
        private readonly List<FrontMotionInk> _inks = new List<FrontMotionInk>();
        /// <summary>同一根下的实际绘制组，标题、行和装饰分别采样。</summary>
        private readonly List<Layer> _layers = new List<Layer>();
        /// <summary>当前实例的唯一时间线。</summary>
        private Tween _clock;
        /// <summary>当前开关的交付委托。反向时撤掉被接管的请求。</summary>
        private Action _done;
        /// <summary>本段长度，单位为秒。</summary>
        private float _duration;
        /// <summary>正在打开时为真。</summary>
        private bool _entering;
        /// <summary>调试面板可读的活动图层数量。</summary>
        internal int ActiveLayers => _layers.Count;

        /// <summary>只在真正显示时收集，缓存复用时重新读取动态列表和已切换的子页。</summary>
        internal void Play(string kind, bool open, bool panel, Action done)
        {
            bool resume = _clock != null;
            _clock?.Kill(false);
            _done = done;
            _entering = open;
            _duration = FrontMotion.Duration(kind, open);
            if (!resume)
            {
                Collect(kind, panel);
            }
            if (_layers.Count == 0 || _duration <= 0f)
            {
                Complete();
                return;
            }
            foreach (Layer layer in _layers)
            {
                layer.Begin(_duration, resume || !open, Order(layer.Pivot.name));
            }
            Draw(0f);
            _clock = DOVirtual.Float(0f, 1f, _duration, Draw).SetEase(Ease.Linear)
                .SetUpdate(true).SetRecyclable(false).OnComplete(Complete);
        }

        /// <summary>以正式面板的一级子节点分组。局部切页只使用宿主指定的子树。</summary>
        private void Collect(string kind, bool panel)
        {
            GetComponentsInChildren(false, _graphics);
            foreach (Graphic graphic in _graphics)
            {
                if (!graphic.isActiveAndEnabled)
                {
                    continue;
                }
                Transform node = panel ? graphic.transform : transform;
                while (node != transform && node.parent != transform)
                {
                    node = node.parent;
                }
                if (!(node is RectTransform rect))
                {
                    continue;
                }
                if (!graphic.TryGetComponent<FrontMotionInk>(out var ink))
                {
                    ink = graphic.gameObject.AddComponent<FrontMotionInk>();
                }
                ink.Bind(this, GetLayer(rect, kind));
                _inks.Add(ink);
            }
            _graphics.Clear();
        }

        /// <summary>同一组只建立一条轨道。明确满幅背景、输入遮罩与遮挡页不进行几何缩放。</summary>
        private Layer GetLayer(RectTransform rect, string kind)
        {
            foreach (Layer current in _layers)
            {
                if (current.Pivot == rect)
                {
                    return current;
                }
            }
            var layer = new Layer { Pivot = rect, Position = _entering ? 0f : 1f, Alpha = _entering ? 0f : 1f };
            _layers.Add(layer);
            string key = rect.name;
            layer.Fixed = FrontMotion.Reduced || kind == "cover" || key == "templeArt" || key == "screenBackground" ||
                key == "westBorder" || key == "Backdrop" || key == "Background" || key == "veil" ||
                key == "backdrop" || key == "storyBackdrop" || key == "btnNext" || key == "Artwork" || key == GameMobileLayout.ViewportVeil ||
                (key == "background" && rect.rect.width >= 1700f);
            if (layer.Fixed)
            {
                return layer;
            }
            bool phone = FrontMotion.Phone;
            bool web = FrontMotion.Web;
            float x = 0f;
            float y = phone ? -56f : web ? -13f : -32f;
            layer.Shrink = phone ? .039f : web ? 0f : .022f;
            switch (kind)
            {
                case "hall":
                    x = phone ? 0f : web ? 16f : 47f;
                    y = phone ? -53f : -14f;
                    layer.Shrink = .026f;
                    break;
                case "grid":
                    y = phone ? -74f : web ? -24f : -42f;
                    layer.Shrink = phone ? .08f : web ? .018f : .047f;
                    break;
                case "dialog":
                case "sheet":
                case "pop":
                case "list":
                    y = phone ? (kind == "sheet" ? -190f : kind == "dialog" ? -80f : -61f) : web ? -16f : -22f;
                    layer.Shrink = phone ? (kind == "sheet" ? .012f : .08f) : web ? .023f : kind == "pop" ? .1f : .055f;
                    break;
                case "tabs":
                case "route":
                    x = (phone ? 60f : web ? 19f : 32f) * (kind == "tabs" ? 1f : 1.75f);
                    y = 0f;
                    layer.Shrink = 0f;
                    break;
                case "duet":
                    x = (key == "blackSeat" ? -1f : key == "whiteSeat" ? 1f : 0f) * (phone ? 84f : web ? 32f : 62f);
                    y = 0f;
                    layer.Shrink = web ? .01f : .035f;
                    break;
                case "result":
                    y = phone ? -83f : web ? -26f : -46f;
                    layer.Shrink = web ? .014f : .056f;
                    break;
                case "banner":
                case "panel":
                case "float":
                    y = (kind == "panel" ? -1f : 1f) * (phone ? 54f : web ? 15f : 29f);
                    layer.Shrink = web ? 0f : .021f;
                    break;
                case "talk":
                    y = phone ? -63f : web ? -20f : -39f;
                    layer.Shrink = 0f;
                    break;
            }
            if (key == "title" || key == "heading" || key == "wheatHeading")
            {
                x = 0f;
                y = phone ? -20f : 18f;
                layer.Shrink = .014f;
            }
            layer.Offset = new Vector2(x, y);
            return layer;
        }

        /// <summary>按业务顺序错峰，不依赖 prefab 序列化后组件的文件顺序。</summary>
        private static int Order(string key)
        {
            switch (key)
            {
                case "whiteSeat": case "btnPlay": case "chapter1": case "formation0": case "server": case "choice0": return 1;
                case "timerSigil": case "versusSigil": case "timer": case "arc": case "prompt": case "confirm": case "cancel":
                case "btnEndless": case "chapter2": case "formation1": case "lan": case "choice1": return 2;
                case "btnPvP": case "chapter3": case "formation2": case "computer": case "choice2": return 3;
                case "SaveDuelReplay": case "DuelReplays": case "Back": case "ReplayStatus":
                case "btnQuit": case "chapter4": case "local": return 4;
                case "btnProjectOpenSource": case "chapter5": case "chapter6": case "back":
                case "agentSettings": case "tutorialReplay": case "duelReplays": case "btnHome": return 5;
                default: return 0;
            }
        }

        /// <summary>一组一个采样值，图形只在这段短动画中请求重绘。</summary>
        private void Draw(float t)
        {
            foreach (Layer layer in _layers)
            {
                layer.Sample(t, _entering);
            }
            foreach (FrontMotionInk ink in _inks)
            {
                if (ink != null)
                {
                    ink.Refresh(this);
                }
            }
        }

        /// <summary>先解除图形写入权，再允许业务同步触发下一次开关。</summary>
        private void Complete()
        {
            Action done = _done;
            _clock = null;
            Cancel();
            done?.Invoke();
        }

        /// <summary>撤销旧时钟和回调，恢复原始网格。若已被子动效接管则不干涉。</summary>
        internal void Cancel()
        {
            _clock?.Kill(false);
            _clock = null;
            _done = null;
            foreach (FrontMotionInk ink in _inks)
            {
                if (ink != null)
                {
                    ink.Release(this);
                }
            }
            _inks.Clear();
            _layers.Clear();
        }

        /// <summary>回池、退域或直接隐藏时不再允许旧回调关闭下一轮。</summary>
        private void OnDisable()
        {
            Cancel();
        }
    }
}
