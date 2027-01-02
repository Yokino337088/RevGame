using System;
using System.Collections.Generic;
using DG.Tweening;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>收藏书的打开、拖页、落页与关闭。资源、纸面材质和转场全部随面板回收。</summary>
    [RevUIPanel("UI/Panel/YayaMemories", RevUILayer.Popup, ExclusiveGroup = "LobbyBook", CacheMode = RevUICacheMode.DestroyOnClose)]
    public sealed class YayaMemoryBookPanel : RevUIPanel, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        /// <summary>开收藏书前需要预热的主题图集。</summary>
        internal static readonly string[] ThemeAtlases = { "UIYayaMemories" };
        /// <summary>插画在纸面内占用的 UV 矩形，左下与右上。采样尺寸和着色器使用同一份坐标。</summary>
        private static readonly Vector4 PhotoRect = new Vector4(.18369f, .2116f, .81631f, .84422f);
        /// <summary>记录整本书和单页翻动的阶段，确保读页按钮和拖拽互斥。</summary>
        private enum Phase {
            // 整本书展开中，等待入场演出和首张插画。
            Opening,
            // 当前插画页已落稳，可以浏览或合书。
            Idle,
            // 正在处理一个指针的书角手势。
            Dragging,
            // 正在翻到目标页或回弹到原页。
            Turning,
            // 正在从当前书面合回封面，之后归还插画资源。
            // 书已合拢，保留当前页，等待重读或关闭。
            Folded,
            Closing }

        /// <summary>收藏书配置资产，提供章节页内容和插画定义。</summary>
        [SerializeField] private YayaMemoryBook book;
        /// <summary>插画场景合成用的材质模板，每个面板实例持有自己的副本。</summary>
        [SerializeField] private Material sceneTemplate;

        /// <summary>展示书底和章节插画的纸面节点。</summary>
        [RevBind("Paper")] private RawImage _paper;
        /// <summary>整本书开合使用的封面图层。</summary>
        [RevBind("Cover")] private RawImage _cover;
        /// <summary>随封面开合淡入淡出的标题组。</summary>
        [RevBind("CoverTitle")] private CanvasGroup _coverTitle;
        /// <summary>纸页落屏时成组显示的章节文字。</summary>
        [RevBind("Words")] private CanvasGroup _words;
        /// <summary>展示当前章节名称的文字。</summary>
        [RevBind("Words/Chapter")] private Text _title;
        /// <summary>展示当前插画旁白的文字。</summary>
        [RevBind("Words/Caption")] private Text _caption;
        /// <summary>展示该页尚未开放或插画不可用时的提示。</summary>
        [RevBind("Words/Unavailable")] private Text _unavailable;
        /// <summary>显示当前阅读位置和总页数。</summary>
        [RevBind("PageNumber")] private Text _pageNumber;
        /// <summary>返回上一章收藏页的按钮。</summary>
        [RevBind("btnPrevious")] private Button _previousButton;
        /// <summary>进入下一章收藏页的按钮。</summary>
        [RevBind("btnNext")] private Button _nextButton;
        /// <summary>只有收藏锁页显示的挑战入口，复用本书的导航按钮样式。</summary>
        private Button _challenge;
        /// <summary>合书后交给真实选关流程的章号，零表示普通合书。</summary>
        private int _challengeChapter;
        /// <summary>承载翻页受限等短提示的显隐组。</summary>
        [RevBind("Notice")] private CanvasGroup _notice;
        /// <summary>显示本次短提示的实际文案。</summary>
        [RevBind("Notice/Label")] private Text _noticeText;

        /// <summary>缓存纸面卷页进度的着色器属性标识。</summary>
        private static readonly int Progress = Shader.PropertyToID("_Progress");
        /// <summary>缓存纸面翻动方向的着色器属性标识。</summary>
        private static readonly int Direction = Shader.PropertyToID("_Direction");
        /// <summary>缓存纸角卷曲斜率的着色器属性标识。</summary>
        private static readonly int Tilt = Shader.PropertyToID("_Tilt");
        /// <summary>缓存纸面当前插画输入的着色器属性标识。</summary>
        private static readonly int Current = Shader.PropertyToID("_Current");
        /// <summary>缓存纸面目标插画输入的着色器属性标识。</summary>
        private static readonly int Next = Shader.PropertyToID("_Next");
        /// <summary>告诉纸面材质当前插画是否就绪的属性标识。</summary>
        private static readonly int HasCurrent = Shader.PropertyToID("_HasCurrent");
        /// <summary>告诉卷页材质目标插画是否就绪的属性标识。</summary>
        private static readonly int HasNext = Shader.PropertyToID("_HasNext");

        /// <summary>按章节缓存本次阅读持有的插画对象，关闭书本时统一释放。</summary>
        private readonly Dictionary<int, YayaMemoryIllustration> _chapters = new Dictionary<int, YayaMemoryIllustration>();
        /// <summary>记录收藏页访问许可和已阅状态的进度服务。</summary>
        private YayaMemoryProgress _progress;
        /// <summary>只供当前面板更新章节贴图和卷页参数的纸面材质。</summary>
        private Material _paperMaterial;
        /// <summary>只供当前开合时间轴驱动封面用的材质实例。</summary>
        private Material _coverMaterial;
        /// <summary>在当前面板中合成插画层使用的材质实例。</summary>
        private Material _sceneMaterial;
        /// <summary>开合共用的正视书本演出，独立于阅读翻页和插画租约。</summary>
        private GameBookOpening _opening;
        /// <summary>当前处于开合、阅读还是翻页，供按钮和手势共用判定。</summary>
        private Phase _phase;
        /// <summary>单页翻动或回弹的在途动画，重入和关闭时取消。</summary>
        private Tween _transition;
        /// <summary>当前章节文字表现的动画引用，换页前可停止旧内容。</summary>
        private Tween _barrage;
        /// <summary>请求代次，新的开合使旧异步回调失效。</summary>
        private int _version;
        /// <summary>已经交付到纸面的章节号，从一开始。</summary>
        private int _chapter;
        /// <summary>当前翻动要到达的章节号，零表示没有待交付页。</summary>
        private int _target;
        /// <summary>发起拖页的指针标识，用于屏蔽同时发生的其他触点。</summary>
        private int _dragPointer;
        /// <summary>当前翻向下一页还是上一页，供手势和纸面材质共用。</summary>
        private int _direction;
        /// <summary>当前卷页的归一化进度，零表示平放。</summary>
        private float _amount;
        /// <summary>本次书角拖动开始时的纸面横坐标。</summary>
        private float _dragStart;
        /// <summary>插画播放的实时起点，后续用当前时间与它的差值驱动场景。</summary>
        private float _clockStart;

        /// <summary>锁页挑战沿用翻页图案，只有中段随长文案伸展。提示条同样保持两端圆角。</summary>
        private void BindBookPlates()
        {
            AgentButtonCaps.Fit(transform.Find("Notice/Fill"), .55f);
            _challenge = Instantiate(_nextButton, _nextButton.transform.parent, false);
            _challenge.name = "btnChallenge";
            var challengeRect = (RectTransform)_challenge.transform;
            challengeRect.anchorMin = challengeRect.anchorMax = new Vector2(.5f, .405f);
            challengeRect.anchoredPosition = Vector2.zero;
            challengeRect.sizeDelta = new Vector2(310f, 70f);
            AgentButtonCaps.Fit(challengeRect, .58f);
            // 原翻页键只容纳三个字。加宽文字区，左侧图标仍单独绘制。
            var label = _challenge.GetComponentInChildren<Text>(true).rectTransform;
            label.sizeDelta = new Vector2(216, label.sizeDelta.y);
            _challenge.onClick = new Button.ButtonClickedEvent();
            _challenge.onClick.AddListener(ChallengeChapter);
            _challenge.gameObject.SetActive(false);
        }

#if UNITY_EDITOR
        /// <summary>只在离屏书页上展示锁页入口和短提示，不读取进度或加载章节插画。</summary>
        public void PreviewBookPlates()
        {
            _nextButton = transform.Find("btnNext").GetComponent<Button>();
            BindBookPlates();
            _challenge.GetComponentInChildren<Text>(true).text = "去挑战第 2 章";
            _challenge.gameObject.SetActive(true);
            transform.Find("Notice").gameObject.SetActive(true);
            transform.Find("Notice/Label").GetComponent<Text>().text = "通关后解锁这一页回忆";
        }
#endif

        /// <summary>先装配书页控件再接入按压反馈，避免挑战按钮继承翻页按钮的网格动画。</summary>
        protected override void OnBindView()
        {
            BindBookPlates();
            ButtonFeedback.Attach(transform, "btnPrevious", "btnNext", "btnClose", "btnChallenge");
            FrontFrameTrace.Mark("memoryBind");
        }

        /// <summary>在框架的隐藏容器中分别装配材质和开书层。退场时只释放已经创建的对象。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            await RevTask.Yield();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            _paperMaterial = new Material(_paper.material);
            _coverMaterial = new Material(_cover.material);
            _sceneMaterial = new Material(sceneTemplate);
            // 插画保持 16:9，位置对应放大后的无框纸面，避免沿用旧相框的区域。
            _paperMaterial.SetVector("_PhotoRect", PhotoRect);
            _paper.material = _paperMaterial;
            _cover.material = _coverMaterial;
            FrontFrameTrace.Mark("memoryMaterials");
            await RevTask.Yield();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            _opening = new GameBookOpening(_paper, _cover, _coverTitle, transform.Find("btnClose").GetComponent<Button>(), CloseSelf);
            FrontFrameTrace.Mark("memoryReady");
            var home = RevUI.Get<HomePanel>();
            return home != null && home.IsOpened && !home.IsCovered && !RevServices.GetRequired<RevGame.Flow.GameFlow>().IsGameplayBlocked;
        }

        /// <summary>从上次阅读的位置打开。首张插画和入场并行，纸落稳后才允许翻页和提交已读。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            // 保留原有四页开合时间线与拖页阈值，只接管书页按钮的反馈。
            ButtonFeedback.AttachTree(transform);
            StopAnimations();
            _phase = Phase.Opening;
            _clockStart = Time.unscaledTime;
            _progress = RevServices.GetRequired<YayaMemoryProgress>();
            _chapter = _progress.OpeningChapter();
            _target = 0;
            SetAmount(0f);
            SetNavigation();
            int version = ++_version;
            Page(_chapter);
            FrontFrameTrace.Mark("memoryReveal");
            _opening.Play(() => FinishOpening(version, onDone).Forget());
        }

        /// <summary>书摊平后等待同一次打开的插画请求完成，被关书打断时直接结束旧回调。</summary>
        private async RevTask FinishOpening(int version, Action onDone)
        {
            var page = Page(_chapter);
            while (version == _version && page.Waiting)
            {
                await RevTask.Yield();
            }
            // 只允许当前这一轮开书交付结果，关闭和重新打开都已经更换了代次。
            if (version != _version)
            {
                return;
            }
            // 隐藏准备阶段不会标记已读。只有当前开书完成并且画面可读后才发布这一页。
            LandOnPage();
            onDone();
        }

        /// <summary>失效待完成的开书请求，按当前位置逐张反向合页，并在关窗时统一回收插画。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            if (_opening.Folded)
            {
                _phase = Phase.Closing;
                _opening.FadeOut(onDone);
                return;
            }
            // 先使旧的首图请求回调失效，再倒放当前开合进度，避免等待图时已关闭的书重新落屏。
            ++_version;
            StopPageMotion();
            _phase = Phase.Closing;
            _target = 0;
            SetAmount(0f);
            SetNavigation();
            int chapter = _challengeChapter;
            _challengeChapter = 0;
            _opening.Close(() =>
            {
                onDone();
                if (chapter > 0)
                {
                    var flow = RevServices.GetRequired<GameFlow>();
                    if (flow.OpenLevels())
                    {
                        flow.EnterBattle(chapter);
                    }
                }
            });
        }

        /// <summary>合书完成后交还本次阅读持有的章节插画。</summary>
        protected override void OnClose()
        {
            ReleasePages();
        }

        /// <summary>退出时先停书本和插画制作，再销毁面板持有的绘制资源。</summary>
        protected override void OnRelease()
        {
            ReleasePages();
            _opening?.Dispose();
            Destroy(_paperMaterial);
            Destroy(_coverMaterial);
            Destroy(_sceneMaterial);
        }

        /// <summary>更新阅读纸面。入场和合书接管纸面时，跳过正式插画合成。</summary>
        private void LateUpdate()
        {
            if (_progress != null && _opening.NeedsPaper)
            {
                UpdatePaper();
                // 已经打开的锁页可以在 GM 解锁并绘制成功后原地显示，不必重新开书。
                if (_phase == Phase.Idle && _unavailable.gameObject.activeSelf && Page(_chapter).Image != null)
                {
                    StopBarrage();
                    ShowWords();
                    _progress.MarkRead(_chapter);
                }
            }
        }

        /// <summary>更新当前页和翻页目标，二者使用当前安全区内的同一插画像素宽度。</summary>
        private void UpdatePaper()
        {
            float now = Time.unscaledTime - _clockStart;
            float photoPixels = MeasurePhotoWidth();
            Texture current = Page(_chapter).Draw(_sceneMaterial, now, photoPixels);
            Texture next = _target == 0 ? null : Page(_target).Draw(_sceneMaterial, now, photoPixels);
            _paperMaterial.SetTexture(Current, current);
            _paperMaterial.SetTexture(Next, next);
            _paperMaterial.SetFloat(HasCurrent, current == null ? 0f : 1f);
            _paperMaterial.SetFloat(HasNext, next == null ? 0f : 1f);
        }

        /// <summary>将照片两侧投影到屏幕，包含安全区、画布缩放及面板变换，返回实际横向像素数。</summary>
        private float MeasurePhotoWidth()
        {
            RectTransform paper = _paper.rectTransform;
            Rect rect = paper.rect;
            Canvas canvas = _paper.canvas?.rootCanvas;
            Camera camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector3 left = paper.TransformPoint(rect.xMin + rect.width * PhotoRect.x, rect.center.y, 0f);
            Vector3 right = paper.TransformPoint(rect.xMin + rect.width * PhotoRect.z, rect.center.y, 0f);
            return Vector2.Distance(RectTransformUtility.WorldToScreenPoint(camera, left),
                RectTransformUtility.WorldToScreenPoint(camera, right));
        }

        /// <summary>返回收藏书的页面结果。</summary>
        private YayaMemoryIllustration Page(int chapter)
        {
            bool unlocked = _progress.IsUnlocked(chapter);
            if (!_chapters.TryGetValue(chapter, out var page) || page.Unlocked != unlocked)
            {
                page?.Dispose();
                page = new YayaMemoryIllustration(chapter, unlocked);
                _chapters[chapter] = page;
            }
            return page;
        }

        /// <summary>只把已经完整落稳且有像素的插画记为已读。</summary>
        private void LandOnPage()
        {
            _target = 0;
            _phase = Phase.Idle;
            SetAmount(0f);
            SetNavigation();
            UpdatePaper();
            ShowWords();

            YayaMemoryIllustration page = Page(_chapter);
            if (page.Unlocked && page.Image != null)
            {
                _progress.MarkRead(_chapter);
            }
            else if (page.Unlocked)
            {
                ShowBarrage("插画加载失败，请合上书后再试");
            }

            // 前后页保持可拖起，已离开的合成图本帧即可释放。
            for (int chapter = 1; chapter <= YayaMemoryProgress.ChapterCount; chapter++)
            {
                if (chapter != _chapter && _chapters.TryGetValue(chapter, out var adjacent))
                {
                    adjacent.ReleaseImage();
                    if (Mathf.Abs(chapter - _chapter) > 1)
                    {
                        adjacent.Dispose();
                        _chapters.Remove(chapter);
                    }
                }
            }
            if (_chapter > 1)
            {
                Page(_chapter - 1);
            }
            if (_chapter < YayaMemoryProgress.ChapterCount)
            {
                Page(_chapter + 1);
            }
        }

        /// <summary>显示文字。</summary>
        private void ShowWords()
        {
            var entry = book.Chapters[_chapter - 1];
            var page = Page(_chapter);
            _title.text = "第" + _chapter + "章  ·  " + entry.Title;
            _caption.text = page.Image != null ? entry.Caption : "";
            _unavailable.text = page.Unlocked ? "插画暂时无法展开" : "通关第" + _chapter + "章后，这一页就会写满回忆";
            _unavailable.gameObject.SetActive(page.Image == null);
            _words.transform.Find("Locked")?.gameObject.SetActive(page.Image == null);
            _challenge.gameObject.SetActive(!page.Unlocked);
            if (!page.Unlocked)
            {
                _challenge.GetComponentInChildren<Text>(true).text = $"去挑战第 {ReachableChapter()} 章";
            }
            _pageNumber.text = _chapter.ToString("D2") + "  /  " + YayaMemoryProgress.ChapterCount.ToString("D2");
        }

        /// <summary>设置导航。</summary>
        private void SetNavigation()
        {
            _previousButton.interactable = _phase == Phase.Idle && _chapter > 1;
            _nextButton.interactable = _phase == Phase.Idle && _chapter < YayaMemoryProgress.ChapterCount;
            _challenge.interactable = _phase == Phase.Idle;
        }

        /// <summary>收藏后续章节尚未开放时，引导到玩家当前可挑战的最远章。</summary>
        private int ReachableChapter()
        {
            return Math.Min(_chapter, RevServices.GetRequired<IBattleService>().UnlockedChapter);
        }

        /// <summary>记录锁页选择，等待整本书真正关好再提交选关和入场。</summary>
        private void ChallengeChapter()
        {
            if (_phase != Phase.Idle || Page(_chapter).Unlocked)
            {
                return;
            }
            _challengeChapter = ReachableChapter();
            // 挑战需要离开书册并切换关卡，不能停在封面。
            RevUI.Close(this);
        }

        /// <summary>把上一个操作交给 Nudge，复用收藏书的原有处理。</summary>
        [RevButtonClick("btnPrevious")]
        private void Previous()
        {
            Nudge(-1);
        }

        /// <summary>把下一个页面操作交给 Nudge，复用收藏书的原有处理。</summary>
        [RevButtonClick("btnNext")]
        private void NextPage()
        {
            Nudge(1);
        }

        /// <summary>执行 Nudge，处理本次收藏书操作。</summary>
        private void Nudge(int direction)
        {
            if (BeginTurn(direction, direction > 0 ? -.28f : .28f))
            {
                FinishTurn(true, ++_version).Forget();
            }
        }

        /// <summary>阅读时合上书只回到封面，不弹出窗口栈；翻动期间不重复提交。</summary>
        [RevButtonClick("btnClose")]
        private void CloseBook()
        {
            if (_phase != Phase.Idle)
            {
                return;
            }
            StopPageMotion();
            _phase = Phase.Closing;
            _opening.Fold(() => _phase = Phase.Folded, () => _phase = Phase.Opening, LandOnPage);
        }

        /// <summary>启动手番。</summary>
        private bool BeginTurn(int direction, float tilt)
        {
            int target = _chapter + direction;
            if (_phase != Phase.Idle || target < 1 || target > YayaMemoryProgress.ChapterCount)
            {
                return false;
            }

            _direction = direction;
            _target = target;
            _phase = Phase.Dragging;
            StopBarrage();
            _paperMaterial.SetFloat(Direction, direction);
            _paperMaterial.SetFloat(Tilt, tilt);
            SetNavigation();
            return true;
        }

        /// <summary>拖动开始时记录本次手势的起点和目标。</summary>
        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left ||
                !PagePoint(eventData.pressPosition, eventData, out Vector2 uv))
            {
                return;
            }

            int direction = uv.x >= .5f ? 1 : -1;
            if ((uv.x < .43f || uv.x > .57f) && BeginTurn(direction, (uv.y - .5f) * .65f))
            {
                _dragPointer = eventData.pointerId;
                _dragStart = uv.x;
                OnDrag(eventData);
            }
        }

        /// <summary>拖动期间读取指针位置并更新当前交互。</summary>
        public void OnDrag(PointerEventData eventData)
        {
            if (_phase == Phase.Dragging && eventData.pointerId == _dragPointer &&
                PagePoint(eventData.position, eventData, out Vector2 uv))
            {
                SetAmount(Mathf.Clamp01((_dragStart - uv.x) * _direction / .72f));
            }
        }

        /// <summary>根据拖动结果完成本次操作并清理手势状态。</summary>
        public void OnEndDrag(PointerEventData eventData)
        {
            if (_phase == Phase.Dragging && eventData.pointerId == _dragPointer)
            {
                FinishTurn(_amount >= .32f, ++_version).Forget();
            }
        }

        /// <summary>返回收藏书的页面点位结果。</summary>
        private bool PagePoint(Vector2 screenPoint, PointerEventData eventData, out Vector2 uv)
        {
            var rect = _paper.rectTransform;
            bool success = RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screenPoint, eventData.pressEventCamera, out var local);
            uv = (local - rect.rect.min) / rect.rect.size;
            return success;
        }

        /// <summary>完成手番。</summary>
        private async RevTask FinishTurn(bool commit, int version)
        {
            _phase = Phase.Turning;
            bool failed = false;
            if (commit)
            {
                // 向新页提交前先等目标插画完成；关书改变代次后这条等待不再继续提交。
                var target = Page(_target);
                while (version == _version && target.Waiting)
                {
                    await RevTask.Yield();
                }
                if (version != _version)
                {
                    return;
                }
                UpdatePaper();
                failed = target.Unlocked && target.Image == null;
                commit = !failed;
            }

            float end = commit ? 1f : 0f;
            float duration = commit ? Mathf.Lerp(.22f, .74f, 1f - _amount) : .29f;
            _transition = DOTween.To(() => _amount, SetAmount, end, duration)
                .SetUpdate(true).SetEase(Ease.OutCubic).SetRecyclable(false).OnComplete(() =>
                {
                    _transition = null;
                    if (commit)
                    {
                        _chapter = _target;
                        LandOnPage();
                    }
                    else
                    {
                        var unused = Page(_target);
                        unused.ReleaseImage();
                        if (failed)
                        {
                            unused.Dispose();
                            _chapters.Remove(_target);
                        }
                        _target = 0;
                        _phase = Phase.Idle;
                        SetNavigation();
                        if (failed)
                        {
                            ShowBarrage("这一页暂时无法展开，请再试一次");
                        }
                    }
                });
        }

        /// <summary>设置数值。</summary>
        private void SetAmount(float amount)
        {
            _amount = amount;
            _paperMaterial.SetFloat(Progress, amount);
            _words.alpha = 1f - Mathf.SmoothStep(0f, 1f, amount * 4f);
        }

        /// <summary>显示弹幕。</summary>
        private void ShowBarrage(string message)
        {
            StopBarrage();
            _noticeText.text = message;
            _notice.gameObject.SetActive(true);
            _notice.alpha = 0f;
            var rect = (RectTransform)_notice.transform;
            rect.anchoredPosition = new Vector2(260f, 0f);
            _barrage = DOTween.Sequence().SetUpdate(true).SetRecyclable(false)
                .Append(rect.DOAnchorPosX(0f, .33f).SetEase(Ease.OutCubic))
                .Join(_notice.DOFade(1f, .24f)).AppendInterval(2.3f)
                .Append(rect.DOAnchorPosX(-190f, .32f).SetEase(Ease.InCubic))
                .Join(_notice.DOFade(0f, .32f)).OnComplete(() =>
                {
                    _barrage = null;
                    _notice.gameObject.SetActive(false);
                });
        }

        /// <summary>停止弹幕，结束上一次操作留下的运行状态。</summary>
        private void StopBarrage()
        {
            _barrage?.Kill();
            _barrage = null;
            _notice.gameObject.SetActive(false);
        }

        /// <summary>退出时停止整本书的开合、实际翻页和提示，避免旧回调跨过本次窗口周期。</summary>
        private void StopAnimations()
        {
            _opening?.Stop();
            StopPageMotion();
        }

        /// <summary>停止阅读翻页和提示，保留当前书本演出的位置供合书倒放。</summary>
        private void StopPageMotion()
        {
            _transition?.Kill();
            _transition = null;
            StopBarrage();
        }

        /// <summary>归还页面，结束上一次操作留下的运行状态。</summary>
        private void ReleasePages()
        {
            ++_version;
            StopAnimations();
            _progress = null;
            if (_paperMaterial != null)
            {
                _paperMaterial.SetTexture(Current, null);
                _paperMaterial.SetTexture(Next, null);
            }
            foreach (var page in _chapters.Values)
            {
                page.Dispose();
            }
            _chapters.Clear();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>预制体中 Words/ChapterPlate 对应的章节 Plate 节点，由面板在绑定阶段取得。</summary>
        [RevBind("Words/ChapterPlate")] private Image _chapterPlate;
        /// <summary>预制体中 btnClose 对应的关闭按钮，面板绑定时装配。</summary>
        [RevBind("btnClose")] private Button _closeButton;

        /// <summary>只读落屏证据。通过真实按钮、真实拖拽和实际资源拿到这些状态。</summary>
        public Dictionary<string, object> Inspect()
        {
            var page = _chapters.TryGetValue(_chapter, out var found) ? found : null;
            var previous = ((Image)_previousButton.targetGraphic).sprite;
            var next = ((Image)_nextButton.targetGraphic).sprite;
            var close = ((Image)_closeButton.targetGraphic).sprite;
            Vector4 photoRect = _paperMaterial.GetVector("_PhotoRect");
            return new Dictionary<string, object>
            {
                ["chapter"] = _chapter, ["target"] = _target, ["phase"] = _phase.ToString(),
                ["amount"] = _amount, ["artReady"] = page?.Image != null, ["unlocked"] = page?.Unlocked == true,
                ["title"] = _title.text, ["caption"] = _caption.text,
                ["notice"] = _notice.gameObject.activeInHierarchy ? _noticeText.text : "",
                ["residentPages"] = _chapters.Count, ["coverVisible"] = _opening.CoverVisible || _cover.gameObject.activeInHierarchy,
                ["entrance"] = _opening.Inspect(),
                ["shader"] = _sceneMaterial.shader.name,
                ["prevSprite"] = previous.name, ["nextSprite"] = next.name, ["closeSprite"] = close.name,
                ["titleSprite"] = _chapterPlate.sprite.name,
                ["themePacked"] = previous.packed && next.packed && close.packed && _chapterPlate.sprite.packed,
                ["photoScreenPixels"] = Mathf.RoundToInt(MeasurePhotoWidth()),
                ["photoTextureWidth"] = page?.Image?.width ?? 0,
                ["photoTextureHeight"] = page?.Image?.height ?? 0,
                ["photoWidth"] = Mathf.RoundToInt((photoRect.z - photoRect.x) * 1000f),
                ["photoHeight"] = Mathf.RoundToInt((photoRect.w - photoRect.y) * 1000f)
            };
        }
#endif
    }
}
