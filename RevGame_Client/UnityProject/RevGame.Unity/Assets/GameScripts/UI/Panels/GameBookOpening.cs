using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RevGame.UI
{
    /// <summary>两个大厅书本共用的正视开合演出。面板持有播放器，完成或取消时归还阅读节点。</summary>
    internal sealed class GameBookOpening
    {
        /// <summary>从封面到阅读界面的原始时间轴长度。合书沿同一条时间轴倒放。</summary>
        private const float TimelineDuration = 1.82f;

        /// <summary>整段开合的播放倍率。封面、四张纸和阅读交接随同一时间轴一起提速。</summary>
        private const float PlaybackSpeed = 2f;

        /// <summary>开合演出使用的纸页数，与实际可阅读页数独立。</summary>
        internal const int LeafCount = 4;

        /// <summary>第一张纸从右向左开始翻动的时间轴位置。</summary>
        private const float FirstLeafTime = .46f;

        /// <summary>相邻纸页的起动间隔，留少量交错以形成连贯节奏。</summary>
        private const float LeafStagger = .23f;

        /// <summary>单张纸从一侧书叠翻到另一侧占用的时间轴长度。</summary>
        private const float LeafDuration = .36f;

        /// <summary>首帧展示完整封面，停留少量时间后开始卷动。</summary>
        private const float CoverHold = .10f;

        /// <summary>封面已完全卷开的时间；合书时从这一点逆序显现封面。</summary>
        private const float CoverEnd = .46f;

        /// <summary>四张纸均落下后，演出纸面开始与实际阅读内容交接。</summary>
        private const float PageRevealTime = 1.57f;

        /// <summary>原封面卷页材质读取的动画进度，零为完整封面。</summary>
        private static readonly int Progress = Shader.PropertyToID("_Progress");

        /// <summary>原封面的卷动斜率，正视演出始终使用零。</summary>
        private static readonly int Tilt = Shader.PropertyToID("_Tilt");

        /// <summary>原封面的卷动方向，开合通过时间顺放或倒放控制。</summary>
        private static readonly int Direction = Shader.PropertyToID("_Direction");

        /// <summary>与面板阅读框等大的演出层，围绕固定的 UI 书脊绘制。</summary>
        private readonly GameBookOpeningGraphic _leaves;

        /// <summary>阅读交接时在实际内容上溶接演出，书底始终覆盖同一个矩形。</summary>
        private readonly CanvasGroup _graphics;

        /// <summary>与纸面共用设计框的封面和对应的专用材质。</summary>
        private readonly RawImage _cover;

        /// <summary>在封面合拢时显示的原有标题，沿用面板上的位置和字号。</summary>
        private readonly CanvasGroup _title;

        /// <summary>背景节点独立于书面，交接过程中始终由面板持有。</summary>
        private readonly Transform _backdrop;

        /// <summary>安全框外的深青色衬底，随面板销毁，开合书时始终可见。</summary>
        private readonly Transform _matte;

        /// <summary>记录本次原本激活的阅读画面，进入卷页时暂停其绘制，交接时恢复。</summary>
        private readonly List<GameObject> _readingNodes = new List<GameObject>();

        /// <summary>无视游戏时间缩放的单次 Tween，换方向前取消旧回调。</summary>
        private Tween _tween;

        /// <summary>从合拢到打开的时间轴位置，单位秒。</summary>
        private float _time;

        /// <summary>是否仍持有本次开合的绘制层和阅读节点快照。</summary>
        private bool _playing;

        /// <summary>当前演出沿时间轴倒放，纸页从左侧回到右侧。</summary>
        private bool _closing;

        /// <summary>记录阅读节点的当前可见性，只在演出交接的边界切换。</summary>
        private bool _showReading;

        /// <summary>封面中央重新阅读的点击区，只在合书完成后显示。</summary>
        private readonly Button _read;
        /// <summary>封面右上角独立退出按钮，复用书内按钮样式。</summary>
        private readonly Button _exit;
        /// <summary>整本书统一淡出，包含书衣、标题、背景与操作按钮。</summary>
        private readonly CanvasGroup _window;
        /// <summary>停在封面时面板仍在窗口栈内，只有退出按钮才启动关窗。</summary>
        internal bool Folded { get; private set; }

        /// <summary>贴着原纸面的安全区装配绘制层。叶片位于阅读内容之上、原封面之下。</summary>
        internal GameBookOpening(RawImage paper, RawImage cover, CanvasGroup title, Button close, Action exit, bool stretchArtwork = false)
        {
            _cover = cover;
            _title = title;
            _window = paper.transform.parent.GetComponent<CanvasGroup>();
            // 使用画幅内的相对锚点，避免宽屏下关闭按钮跑到封面图的外侧。
            _exit = Object.Instantiate(close, cover.transform, false);
            _exit.name = "ExitBook";
            var corner = (RectTransform)_exit.transform;
            corner.anchorMin = corner.anchorMax = new Vector2(.925f, .925f);
            corner.anchoredPosition = Vector2.zero;
            _exit.GetComponentInChildren<Text>(true).text = "关闭";
            _exit.onClick = new Button.ButtonClickedEvent();
            _exit.onClick.AddListener(() => exit());
            _exit.gameObject.SetActive(false);

            var hit = new GameObject("ReadBook", typeof(RectTransform), typeof(Image), typeof(Button));
            hit.layer = cover.gameObject.layer;
            var area = (RectTransform)hit.transform;
            area.SetParent(cover.transform, false);
            area.anchorMin = new Vector2(.272f, .05f);
            area.anchorMax = new Vector2(.724f, .95f);
            area.offsetMin = area.offsetMax = Vector2.zero;
            hit.GetComponent<Image>().color = Color.clear;
            _read = hit.GetComponent<Button>();
            _read.transition = Selectable.Transition.None;
            hit.SetActive(false);
            Transform parent = paper.transform.parent;
            _backdrop = parent.Find("Backdrop");
            var surface = new GameObject("BookOpening", typeof(RectTransform), typeof(CanvasRenderer), typeof(CanvasGroup));
            _leaves = surface.AddComponent<GameBookOpeningGraphic>();
            _graphics = surface.GetComponent<CanvasGroup>();
            surface.layer = paper.gameObject.layer;
            RectTransform rect = _leaves.rectTransform;
            RectTransform reference = paper.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = reference.anchorMin;
            rect.anchorMax = reference.anchorMax;
            rect.pivot = reference.pivot;
            rect.sizeDelta = reference.sizeDelta;
            rect.anchoredPosition3D = reference.anchoredPosition3D;
            rect.SetSiblingIndex(cover.transform.GetSiblingIndex());
            // 衬底放在最下层，用于透明区域和过场。开源书的四层画面必须一起延伸，避免侧边露出第二幅山景。
            var matte = new GameObject("BookMatte", typeof(RectTransform), typeof(Image));
            matte.layer = parent.gameObject.layer;
            _matte = matte.transform;
            _matte.SetParent(parent, false);
            _matte.SetAsFirstSibling();
            var fill = matte.GetComponent<Image>();
            fill.color = new Color32(19, 59, 55, 255);
            fill.raycastTarget = _backdrop.GetComponent<RawImage>().raycastTarget;
            if (stretchArtwork)
            {
                // 只对底色应用常规背景策略。书景节点仅反算整屏锚点，保留完整 UV，翻页网格和手势共用纸面边界。
                GameMobileLayout.EnableFramedPanel(parent, new[] { matte.name }, _backdrop.name, paper.name, cover.name, surface.name);
            }
            else
            {
                // 回忆书的相片与纸面有固定对位，继续使用原来的安全框。
                GameMobileLayout.EnableSafePanel(parent, matte.name);
            }
            _leaves.Bind(paper.texture);

            _cover.material.SetFloat(Tilt, 0f);
            _cover.material.SetFloat(Direction, 1f);
            surface.SetActive(false);
        }

        /// <summary>演出纸面接管期间可以跳过正式插画的每帧合成。</summary>
        internal bool NeedsPaper => !_playing || _showReading;

        /// <summary>当前是否处于封面卷动范围，供面板和自动化查询。</summary>
        internal bool CoverVisible => _playing && _time < CoverEnd;

        /// <summary>从占满阅读区的封面开始，按页序向左翻开，完成后交回面板。</summary>
        internal void Play(Action onDone)
        {
            Stop();
            _window.alpha = 1f;
            TakeReadingNodes();
            _closing = false;
            Animate(0f, TimelineDuration, onDone);
        }

        /// <summary>停在合拢的最后一帧，保留原页和资源。再次点击书衣时沿原时间轴展开。</summary>
        internal void Fold(Action settled, Action reopening, Action resumed)
        {
            Close(() =>
            {
                Folded = true;
                _leaves.gameObject.SetActive(false);
                _exit.gameObject.SetActive(true);
                _read.gameObject.SetActive(true);
                _read.onClick.AddListener(() =>
                {
                    if (!Folded)
                    {
                        return;
                    }
                    reopening();
                    Play(resumed);
                });
                settled();
            });
        }

        /// <summary>已合书时不再倒放一次。退出期间屏蔽重复点击，完成后交给面板回收资源。</summary>
        internal void FadeOut(Action done)
        {
            _read.interactable = _exit.interactable = false;
            _tween = _window.DOFade(0f, .28f).SetEase(Ease.InOutSine).SetUpdate(true).SetRecyclable(false)
                .OnComplete(() =>
                {
                    _tween = null;
                    done();
                });
        }

        /// <summary>从当前画面逆序向右翻页。若打开中途返回，从已播到的时刻原地倒放。</summary>
        internal void Close(Action onDone)
        {
            _tween?.Kill();
            _tween = null;
            if (!_playing)
            {
                TakeReadingNodes();
                _time = TimelineDuration;
            }

            _closing = true;
            Animate(_time, 0f, onDone);
        }

        /// <summary>取消在途演出及其回调，恢复该面板原有的阅读节点。</summary>
        internal void Stop()
        {
            _tween?.Kill();
            _tween = null;
            Folded = false;
            _read.onClick.RemoveAllListeners();
            _read.gameObject.SetActive(false);
            _exit.gameObject.SetActive(false);
            _read.interactable = _exit.interactable = true;
            if (_playing)
            {
                Restore();
            }
        }

        /// <summary>释放面板拥有的临时图层。贴图和封面材质仍归面板持有。</summary>
        internal void Dispose()
        {
            Stop();
            Object.Destroy(_leaves.gameObject);
        }

        /// <summary>返回指定纸页在正向时间轴上的进度，零在右侧，一在左侧。</summary>
        internal static float LeafProgress(float seconds, int index)
        {
            return Mathf.Clamp01((seconds - FirstLeafTime - index * LeafStagger) / LeafDuration);
        }

        /// <summary>使各阶段在同一时间轴范围内自然接续，值和速度在端点平滑变化。</summary>
        internal static float Smooth(float from, float to, float time)
        {
            float t = Mathf.InverseLerp(from, to, time);
            return t * t * (3f - 2f * t);
        }

        /// <summary>仅快照播放前激活的阅读节点，未打开的分页、提示等保持原状态。</summary>
        private void TakeReadingNodes()
        {
            Transform parent = _leaves.transform.parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child != _matte && child != _backdrop && child != _cover.transform && child != _title.transform
                    && child != _leaves.transform && child.gameObject.activeSelf)
                {
                    _readingNodes.Add(child.gameObject);
                }
            }

            _showReading = true;
            _playing = true;
            _title.gameObject.SetActive(true);
            _leaves.gameObject.SetActive(true);
        }

        /// <summary>按播放倍率推进或倒放同一时间轴。合书完成时保留封面直到面板关闭。</summary>
        private void Animate(float from, float to, Action onDone)
        {
            Apply(from);
            float seconds = Mathf.Abs(to - from) / PlaybackSpeed;
            if (!FrontMotion.Enabled || FrontMotion.Reduced || seconds <= .001f)
            {
                Apply(to);
                Complete(onDone);
                return;
            }

            _tween = DOVirtual.Float(from, to, seconds, Apply)
                .SetEase(Ease.Linear).SetUpdate(true).SetRecyclable(false).OnComplete(() => Complete(onDone));
        }

        /// <summary>开书完成时交回阅读权，合书完成时直接由面板回收本次绘制。</summary>
        private void Complete(Action onDone)
        {
            _tween = null;
            if (!_closing)
            {
                Restore();
            }

            onDone();
        }

        /// <summary>只更新纸页和原封面。纸底与读书时使用同一块 UI 矩形，不写相机或整书变换。</summary>
        private void Apply(float seconds)
        {
            _time = seconds;
            float reveal = Smooth(PageRevealTime, TimelineDuration, seconds);
            SetReadingVisible(seconds >= PageRevealTime);
            _graphics.alpha = 1f - reveal;
            _leaves.Pose(seconds);

            bool coverVisible = seconds < CoverEnd;
            if (coverVisible || _cover.gameObject.activeSelf)
            {
                _cover.material.SetFloat(Progress, Smooth(CoverHold, CoverEnd, seconds));
                _cover.gameObject.SetActive(coverVisible);
            }

            _title.alpha = 1f - Smooth(CoverHold, .24f, seconds);
        }

        /// <summary>只有正在与阅读画面交接时才恢复其节点。演出画面遮住它们时停止额外绘制。</summary>
        private void SetReadingVisible(bool visible)
        {
            if (_showReading == visible)
            {
                return;
            }

            _showReading = visible;
            foreach (GameObject item in _readingNodes)
            {
                item.SetActive(visible);
            }
        }

        /// <summary>归还本次接管的节点，后续正常阅读和重复打开都从完整界面开始。</summary>
        private void Restore()
        {
            SetReadingVisible(true);
            _readingNodes.Clear();
            _cover.gameObject.SetActive(false);
            _title.alpha = 0f;
            _leaves.gameObject.SetActive(false);
            _playing = false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取实际播放秒数、方向、纸张进度和绘制范围，供开合回归核对。</summary>
        internal Dictionary<string, object> Inspect()
        {
            int started = 0;
            int landed = 0;
            for (int index = 0; index < LeafCount; index++)
            {
                float progress = LeafProgress(_time, index);
                if (_closing)
                {
                    progress = 1f - progress;
                }

                if (progress > 0f)
                {
                    started++;
                }

                if (progress >= 1f)
                {
                    landed++;
                }
            }

            Rect rect = _leaves.rectTransform.rect;
            return new Dictionary<string, object>
            {
                ["active"] = _playing && !Folded,
                ["folded"] = Folded,
                ["seconds"] = (_closing ? TimelineDuration - _time : _time) / PlaybackSpeed,
                ["direction"] = _closing ? "LeftToRight" : "RightToLeft",
                ["startedLeaves"] = started,
                ["landedLeaves"] = landed,
                ["reveal"] = Smooth(PageRevealTime, TimelineDuration, _time),
                ["width"] = rect.width,
                ["height"] = rect.height
            };
        }
#endif
    }
}
