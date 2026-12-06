using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RevGame.UI
{
    /// <summary>两个大厅书本共用的一次性入场。面板持有播放器，关闭时归还纸面、封面标题和输入。</summary>
    internal sealed class GameBookOpening
    {
        /// <summary>从合上的书出现到与正式纸面对齐的时间，单位秒。</summary>
        internal const float Duration = 1.82f;
        /// <summary>开场展示四张纸。它们只属于演出，实际阅读进度由面板提交。</summary>
        internal const int LeafCount = 4;
        /// <summary>第一张纸抬起的时刻，单位秒。</summary>
        internal const float FirstLeafTime = .43f;
        /// <summary>相邻两张纸的起动间隔，错开后还能看见前一张的尾部。</summary>
        internal const float LeafStagger = .168f;
        /// <summary>一张纸从右侧纸叠翻到左侧所用的时间，单位秒。</summary>
        internal const float LeafDuration = .43f;
        /// <summary>最后一张落下后，实际纸面开始与演出纸面交接的时刻。</summary>
        private const float PageRevealTime = 1.62f;

        /// <summary>面板的正式阅读纸面；入场期间只暂时改透明度。</summary>
        private readonly RawImage _paper;
        /// <summary>面板原有封面，退场时仍由面板驱动。</summary>
        private readonly RawImage _cover;
        /// <summary>该书自己的封面标题，入场开始时随书身缩放和倾斜。</summary>
        private readonly CanvasGroup _title;
        /// <summary>全幅背景保留，避免缩小的书周围露出下层大厅。</summary>
        private readonly Transform _backdrop;
        /// <summary>实际文字和按钮在播放期间暂时隐藏，只恢复播放前激活的节点。</summary>
        private readonly List<GameObject> _hidden = new List<GameObject>();
        /// <summary>与实际纸面同锚点的入场容器，停播后不参加 Canvas 绘制。</summary>
        private readonly RectTransform _root;
        /// <summary>交接阶段降低演出纸面的透明度，让原有纸面接上。</summary>
        private readonly CanvasGroup _graphics;
        /// <summary>用项目纸纹绘制书块和逐张折动的内页。</summary>
        private readonly GameBookOpeningGraphic _leaves;
        /// <summary>用原有封面贴图绘制沿书脊翻开的硬壳。</summary>
        private readonly GameBookOpeningGraphic _binding;
        /// <summary>使用不受游戏暂停影响的时钟，停止时取消旧的完成回调。</summary>
        private Tween _tween;
        /// <summary>入场时间，秒。空闲时保留已完成的时间，方便观察本次结果。</summary>
        private float _time;
        /// <summary>是否占用了面板的阅读内容及封面标题。</summary>
        private bool _playing;
        /// <summary>本次播放前的阅读纸面颜色，退出后恢复。</summary>
        private Color _paperColor;
        /// <summary>本次播放前封面标题的缩放。</summary>
        private Vector3 _titleScale;
        /// <summary>本次播放前封面标题绕自身锚点的旋转。</summary>
        private Quaternion _titleRotation;
        /// <summary>本次播放前封面标题在安全区内的位置。</summary>
        private Vector2 _titlePosition;

        /// <summary>用两个已经绑定的原画和标题装配可重播的演出层，初始不显示。</summary>
        internal GameBookOpening(RawImage paper, RawImage cover, CanvasGroup title)
        {
            _paper = paper;
            _cover = cover;
            _title = title;
            Transform parent = paper.transform.parent;
            _backdrop = parent.Find("Backdrop");
            _root = (RectTransform)new GameObject("BookOpening", typeof(RectTransform), typeof(CanvasGroup)).transform;
            _root.SetParent(parent, false);
            _root.gameObject.layer = paper.gameObject.layer;
            RectTransform source = paper.rectTransform;
            _root.anchorMin = source.anchorMin;
            _root.anchorMax = source.anchorMax;
            _root.pivot = source.pivot;
            _root.sizeDelta = source.sizeDelta;
            _root.anchoredPosition3D = source.anchoredPosition3D;
            _root.localScale = source.localScale;
            _root.localRotation = source.localRotation;
            _root.SetSiblingIndex(title.transform.GetSiblingIndex());
            _graphics = _root.GetComponent<CanvasGroup>();
            _graphics.blocksRaycasts = false;
            _leaves = CreateSurface("Leaves", paper.texture, false);
            _binding = CreateSurface("Binding", cover.texture, true);
            _root.gameObject.SetActive(false);
        }

        /// <summary>交接后才需要绘制真实插画，避免首段隐藏的插画仍每帧合成。</summary>
        internal bool NeedsPaper => !_playing || _time >= PageRevealTime;

        /// <summary>观察当前入场是否还在显示硬壳，面板可和自己的合书封面合并报告。</summary>
        internal bool CoverVisible => _playing && _time < GameBookOpeningGraphic.CoverEnd;

        /// <summary>起播前封住阅读内容和按钮。结束后恢复面板原位，再让调用方兑现打开回调。</summary>
        internal void Play(Action onDone)
        {
            Stop();
            _playing = true;
            _paperColor = _paper.color;
            RectTransform title = (RectTransform)_title.transform;
            _titleScale = title.localScale;
            _titleRotation = title.localRotation;
            _titlePosition = title.anchoredPosition;

            // 两个面板的文字和按钮均为正式纸面的同级节点。保留背景和原绑定路径。
            Transform parent = _root.parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child != _backdrop && child != _paper.transform && child != _cover.transform &&
                    child != title && child != _root && child.gameObject.activeSelf)
                {
                    _hidden.Add(child.gameObject);
                    child.gameObject.SetActive(false);
                }
            }
            _cover.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
            _root.gameObject.SetActive(true);
            Apply(0f);
            _tween = DOVirtual.Float(0f, Duration, Duration, Apply)
                .SetEase(Ease.Linear).SetUpdate(true).SetRecyclable(false).OnComplete(() =>
                {
                    _tween = null;
                    Restore();
                    onDone();
                });
        }

        /// <summary>关闭或退域时取消在途演出并恢复原界面，未开始时可重复调用。</summary>
        internal void Stop()
        {
            _tween?.Kill();
            _tween = null;
            Restore();
        }

        /// <summary>释放面板拥有的临时绘制节点。贴图仍由原有面板的资源租约持有。</summary>
        internal void Dispose()
        {
            Stop();
            Object.Destroy(_root.gameObject);
        }

        /// <summary>返回某张纸的线性局部进度，零表示未抬起，一表示已落下。</summary>
        internal static float LeafProgress(float seconds, int index)
        {
            return Mathf.Clamp01((seconds - FirstLeafTime - index * LeafStagger) / LeafDuration);
        }

        /// <summary>各动作在自己的时间范围缓入缓出，所有阶段共用以秒为单位的时钟。</summary>
        internal static float Smooth(float from, float to, float time)
        {
            float t = Mathf.InverseLerp(from, to, time);
            return t * t * (3f - 2f * t);
        }

        /// <summary>用 CanvasRenderer 提交演出网格，图形层不抢输入，沿用书本已有的纹理。</summary>
        private GameBookOpeningGraphic CreateSurface(string name, Texture texture, bool binding)
        {
            var surface = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            var graphic = surface.AddComponent<GameBookOpeningGraphic>();
            graphic.gameObject.layer = _root.gameObject.layer;
            RectTransform rect = graphic.rectTransform;
            rect.SetParent(_root, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            rect.anchoredPosition = Vector2.zero;
            graphic.Bind(texture, binding);
            return graphic;
        }

        /// <summary>更新分镜。硬封面越过书脊时让出绘制顺序，摊平后才溶接正式页面。</summary>
        private void Apply(float seconds)
        {
            _time = seconds;
            _leaves.Pose(seconds);
            if (seconds < GameBookOpeningGraphic.CoverEnd)
            {
                _binding.gameObject.SetActive(true);
                int layer = seconds < GameBookOpeningGraphic.CoverEdgeTime ? 1 : 0;
                if (_binding.transform.GetSiblingIndex() != layer)
                {
                    _binding.transform.SetSiblingIndex(layer);
                }
                _binding.Pose(seconds);
            }
            else
            {
                _binding.gameObject.SetActive(false);
            }

            float reveal = Smooth(PageRevealTime, Duration, seconds);
            _graphics.alpha = 1f - reveal;
            _paper.color = new Color(_paperColor.r, _paperColor.g, _paperColor.b, _paperColor.a * reveal);
            _title.alpha = 1f - Smooth(.14f, .29f, seconds);
            if (_title.alpha > 0f)
            {
                float arrive = Smooth(0f, .34f, seconds);
                RectTransform title = (RectTransform)_title.transform;
                title.localScale = _titleScale * Mathf.Lerp(.50f, .57f, arrive);
                title.localRotation = _titleRotation * Quaternion.Euler(0f, 0f, Mathf.Lerp(-7f, -4f, arrive));
                title.anchoredPosition = _titlePosition + new Vector2(10f, Mathf.Lerp(-43f, -18f, arrive));
            }
        }

        /// <summary>成对归还暂存的显示状态。原封面在面板开始合书时才重新显示。</summary>
        private void Restore()
        {
            if (!_playing)
            {
                return;
            }
            _playing = false;
            _root.gameObject.SetActive(false);
            _paper.color = _paperColor;
            RectTransform title = (RectTransform)_title.transform;
            title.localScale = _titleScale;
            title.localRotation = _titleRotation;
            title.anchoredPosition = _titlePosition;
            _title.alpha = 0f;
            foreach (GameObject child in _hidden)
            {
                child.SetActive(true);
            }
            _hidden.Clear();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>只读报告当前时间轴及纸张进度。验收据此核对先后、完成与回收。</summary>
        internal Dictionary<string, object> Inspect()
        {
            int started = 0;
            int landed = 0;
            for (int index = 0; index < LeafCount; index++)
            {
                float progress = LeafProgress(_time, index);
                if (progress > 0f)
                {
                    started++;
                }
                if (progress >= 1f)
                {
                    landed++;
                }
            }
            return new Dictionary<string, object>
            {
                ["active"] = _root.gameObject.activeSelf,
                ["seconds"] = _time,
                ["startedLeaves"] = started,
                ["landedLeaves"] = landed,
                ["reveal"] = _playing ? Smooth(PageRevealTime, Duration, _time) : 1f
            };
        }
#endif
    }
}
