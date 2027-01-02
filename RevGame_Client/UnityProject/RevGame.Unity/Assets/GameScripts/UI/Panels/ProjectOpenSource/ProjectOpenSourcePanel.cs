using System;
using DG.Tweening;
using RevGame.Data;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>在同一本纸书中查看项目资料和作者正文。纸卷使用收藏书的原画与材质。</summary>
    [RevUIPanel(RevResPath.UI_Panel + "ProjectOpenSource", RevUILayer.Popup, ExclusiveGroup = "LobbyBook", CacheMode = RevUICacheMode.DestroyOnClose)]
    public sealed partial class ProjectOpenSourcePanel : RevUIPanel, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        /// <summary>展示在项目总览上的简短仓库地址。</summary>
        public const string RepositoryAddress = "github.com/Yokino337088/RevGame";
        /// <summary>点击前往仓库或复制地址时使用的完整 HTTPS 链接。</summary>
        public const string RepositoryUrl = "https://" + RepositoryAddress;
        /// <summary>用于展示、复制和组装群名片链接的交流群号码。</summary>
        public const string GroupNumber = "1130932807";
        /// <summary>项目没有配置有效邀请链接时，用群号码打开 QQ 群名片。</summary>
        internal const string GroupCardUrl = "mqqapi://card/show_pslcard?src_type=internal&version=1&uin=" + GroupNumber + "&card_type=group&source=external";
        /// <summary>开窗前需要预热的项目开源和收藏书图集。</summary>
        internal static readonly string[] ThemeAtlases = { "UIProjectOpenSource", "UIYayaMemories" };

        /// <summary>区分整本开合、可阅读和单页翻动，回调按阶段决定能否接受新操作。</summary>
        private enum Phase
        {
            /// <summary>整本书正在展开，阅读内容待交付。</summary>
            Opening,
            // 当前页已落稳，可以进入链接或发起一次新翻页。
            Idle,
            // 正在跟踪发起翻页的那个指针。
            Dragging,
            // 纸页从当前卷曲位置完成翻转或回弹。
            Turning,
            // 整本书向回合拢，完成后释放面板。
            // 书已合拢，保留当前页，等待重读或关闭。
            Folded,
            Closing
        }

        /// <summary>预制体装配的配置，提供总览资料、作者正文和群邀请链接。</summary>
        [SerializeField] private ProjectOpenSourceConfig configuration;
        /// <summary>固定在阅读区的纸面节点，翻页材质只改变纸张显示。</summary>
        [RevBind("Paper")] private RawImage _paper;
        /// <summary>开合转场使用的封面原图节点。</summary>
        [RevBind("Cover")] private RawImage _cover;
        /// <summary>与封面一起淡入淡出的标题组。</summary>
        [RevBind("CoverTitle")] private CanvasGroup _coverTitle;
        /// <summary>展示项目资料、仓库和交流群入口的总览页。</summary>
        [RevBind("Pages/Overview")] private CanvasGroup _overview;
        /// <summary>展示作者正文的第二页。</summary>
        [RevBind("Pages/Author")] private CanvasGroup _author;
        /// <summary>作者正文的滚动区域，翻回该页时可恢复到起始阅读位置。</summary>
        [RevBind("Pages/Author/Message")] private ScrollRect _authorScroll;
        /// <summary>由项目配置填充的作者正文。</summary>
        [RevBind("Pages/Author/Message/Body")] private Text _authorBody;
        /// <summary>作者正文的右栏与左栏同步滚动。</summary>
        private Text _rightColumn;
        /// <summary>展示复制仓库地址、群号等操作反馈的提示文字。</summary>
        [RevBind("Pages/Overview/Notice")] private Text _notice;
        /// <summary>显示当前阅读页码的文字控件。</summary>
        [RevBind("Navigation/PageNumber")] private Text _pageNumber;
        /// <summary>作者页返回项目总览的按钮。</summary>
        [RevBind("Navigation/btnPrevious")] private Button _previous;
        /// <summary>项目总览继续读作者正文的按钮。</summary>
        [RevBind("Navigation/btnNext")] private Button _next;

        /// <summary>纸面材质卷页进度的属性标识，零为平整纸面。</summary>
        private static readonly int Progress = Shader.PropertyToID("_Progress");
        /// <summary>纸面材质翻动方向的属性标识，由当前阅读页确定。</summary>
        private static readonly int Direction = Shader.PropertyToID("_Direction");
        /// <summary>纸面材质卷起倾斜量的属性标识，整本开合使用另一处固定的正视控制。</summary>
        private static readonly int Tilt = Shader.PropertyToID("_Tilt");
        /// <summary>传给纸面材质的内容区域属性标识。</summary>
        private static readonly int PhotoRect = Shader.PropertyToID("_PhotoRect");

        /// <summary>当前面板独占的阅读纸面材质，换页参数可直接更新并随面板销毁。</summary>
        private Material _paperMaterial;
        /// <summary>当前面板独占的封面材质，由开合时间轴驱动。</summary>
        private Material _coverMaterial;
        /// <summary>与收藏书共享正视开合演出，本面板继续持有正文、按钮及阅读翻页。</summary>
        private GameBookOpening _opening;
        /// <summary>正在运行的单页翻动动画，关闭或再次接管前取消它。</summary>
        private Tween _transition;
        /// <summary>复制提示的自动消失计时器，连续复制时重置。</summary>
        private Tween _noticeTimer;
        /// <summary>面板当前的开合或阅读阶段，用来限制重复输入。</summary>
        private Phase _phase;
        /// <summary>已落稳的阅读页索引，零为总览，一为作者正文。</summary>
        private int _page;
        /// <summary>本次书角拖拽的指针标识，其他触点不参与这次翻页。</summary>
        private int _dragPointer;
        /// <summary>指针开始拖动时的纸面横向坐标，供后续计算卷起量。</summary>
        private float _dragStart;
        /// <summary>当前纸页卷起的归一化进度，翻页和回弹共用。</summary>
        private float _amount;

        /// <summary>按已提交页索引取得当前应当可读的内容组。</summary>
        private CanvasGroup CurrentPage => _page == 0 ? _overview : _author;
        /// <summary>取得另一页内容组，翻页时用它做目标。</summary>
        private CanvasGroup OtherPage => _page == 0 ? _author : _overview;
        /// <summary>总览向作者页时取正方向，返回总览时取反方向。</summary>
        private int TurnDirection => _page == 0 ? 1 : -1;

        /// <summary>绑定书本材质、正文和只在开合期间绘制的纸页层。</summary>
        protected override void OnBindView()
        {
            FrontFrameTrace.Mark("projectBind");
        }

        /// <summary>把原有绑定按依赖顺序放在不同帧。隐藏预备期间不发布赞助按钮或打开外部链接。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            await RevTask.Yield();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
#if UNITY_ANDROID || UNITY_EDITOR
            // 先创建按钮，再绑定点击反馈。正式桌面与网页版本沿用单个关闭按钮。
            BuildWeChatEntry();
#endif
            ButtonFeedback.Attach(transform, "Navigation/btnPrevious", "Navigation/btnNext", "Navigation/btnClose",
                "Pages/Overview/btnRepository", "Pages/Overview/btnCopyRepository", "Pages/Overview/btnJoinGroup",
                "Pages/Overview/btnCopyGroup");
            // 动画只修改当前实例。将相框区域移出 UV，保留纸张原图上的完整留白。
            _paperMaterial = new Material(_paper.material);
            _paperMaterial.SetVector(PhotoRect, new Vector4(2f, 2f, 3f, 3f));
            _coverMaterial = new Material(_cover.material);
            _paper.material = _paperMaterial;
            _cover.material = _coverMaterial;
            // 项目书没有照片定位依赖，整幅书景可随屏幕拉伸，正文和导航仍使用安全设计框。
            _opening = new GameBookOpening(_paper, _cover, _coverTitle, transform.Find("Navigation/btnClose").GetComponent<Button>(), CloseSelf, stretchArtwork: true);
            FrontFrameTrace.Mark("projectCover");
            await RevTask.Yield();
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            // 从配置中间附近的标点分栏，保留原文；两栏共用同一滚动内容，长文仍可阅读。
            string message = configuration.AuthorMessage ?? "";
            int cut = message.Length / 2;
            int next = message.IndexOfAny(new[] { '，', '。', '！', '？' }, cut);
            if (next >= 0 && next - cut < 24)
            {
                cut = next + 1;
            }
            _authorBody.text = message.Substring(0, cut);
            _authorBody.fontSize = 28;
            _authorBody.lineSpacing = 1.08f;
            _authorBody.alignment = TextAnchor.UpperLeft;
            RectTransform left = _authorBody.rectTransform;
            left.anchorMax = new Vector2(.438f,1f);
            _rightColumn = Instantiate(_authorBody,left,false);
            _rightColumn.name = "RightColumn";
            _rightColumn.text = message.Substring(cut);
            RectTransform right = _rightColumn.rectTransform;
            right.anchorMin = right.anchorMax = new Vector2(1f,1f);
            right.pivot = new Vector2(0f,1f);
            right.anchoredPosition = new Vector2(154,0);
            right.sizeDelta = new Vector2(692,0);
            _authorScroll.scrollSensitivity = 56f;
            FrontFrameTrace.Mark("projectReady");
            var home = RevUI.Get<HomePanel>();
            return home != null && home.IsOpened && !home.IsCovered && !RevServices.GetRequired<RevGame.Flow.GameFlow>().IsGameplayBlocked;
        }

        /// <summary>从封面和演出内页过渡到项目总览，纸落稳后才放行链接和阅读操作。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            // 保留原有四页开合时间线与拖页阈值，只接管书页按钮的反馈。
            ButtonFeedback.AttachTree(transform);
            StopMotion();
            _phase = Phase.Opening;
            _page = 0;
            ShowPage();
            FrontFrameTrace.Mark("projectReveal");
            _opening.Play(() =>
            {
                _phase = Phase.Idle;
                ShowPage();
                onDone();
            });
        }

        /// <summary>停止阅读翻页后从当前开书进度倒放，逐页合拢后交回关闭回调。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            HideSponsor();
            if (_opening.Folded)
            {
                _phase = Phase.Closing;
                _opening.FadeOut(onDone);
                return;
            }
            StopPageMotion();
            _phase = Phase.Closing;
            ShowPage();
            _opening.Close(onDone);
        }

        /// <summary>面板关闭后取消页内动画与提示计时器，避免旧回调恢复输入。</summary>
        protected override void OnClose()
        {
            StopMotion();
        }

        /// <summary>释放临时绘制节点和该面板持有的纸面材质。</summary>
        protected override void OnRelease()
        {
            StopMotion();
            _opening?.Dispose();
            Destroy(_paperMaterial);
            Destroy(_coverMaterial);
        }

        /// <summary>把卷页进度归零，显示已提交的那一页并刷新导航与输入。</summary>
        private void ShowPage()
        {
            _amount = 0f;
            _paperMaterial.SetFloat(Progress, 0f);
            SetPageInput(CurrentPage, _phase == Phase.Idle);
            SetPageInput(OtherPage, false);
            CurrentPage.gameObject.SetActive(true);
            CurrentPage.alpha = 1f;
            OtherPage.gameObject.SetActive(false);
            _previous.gameObject.SetActive(_page == 1);
            _next.gameObject.SetActive(_page == 0);
            _previous.interactable = _next.interactable = _phase == Phase.Idle;
            _pageNumber.text = _page == 0 ? "1 / 2" : "2 / 2";
        }

        /// <summary>同时切换控件可交互和射线命中，输入只交给当前可读页。</summary>
        private static void SetPageInput(CanvasGroup page, bool enabled)
        {
            page.interactable = page.blocksRaycasts = enabled;
        }

        /// <summary>翻页过程中关闭两套按钮的输入。原页文字先离场，新页随纸张落稳显现。</summary>
        private void PrepareTurn(Phase phase, float tilt)
        {
            _phase = phase;
            ClearNotice();
            SetPageInput(CurrentPage, false);
            SetPageInput(OtherPage, false);
            OtherPage.gameObject.SetActive(true);
            _previous.interactable = _next.interactable = false;
            _paperMaterial.SetFloat(Direction, TurnDirection);
            _paperMaterial.SetFloat(Tilt, tilt);
            SetAmount(0f);
        }

        /// <summary>用同一进度更新纸面卷动和阅读内容显隐，使拖页与按钮翻页一致。</summary>
        private void SetAmount(float amount)
        {
            _amount = amount;
            _paperMaterial.SetFloat(Progress, amount);
            CurrentPage.alpha = 1f - Mathf.SmoothStep(0f, 1f, amount / .22f);
            OtherPage.alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.68f, 1f, amount));
        }

        /// <summary>从当前卷起量播放到另一页或原页，动画完成后才提交页码。</summary>
        private void FinishTurn(bool commit, float duration)
        {
            // 进入单页转场后先关输入，等动画完成并通过提交条件后才换页。
            _phase = Phase.Turning;
            _transition = DOVirtual.Float(_amount, commit ? 1f : 0f, duration, SetAmount)
                .SetEase(Ease.OutCubic).SetUpdate(true).SetRecyclable(false).OnComplete(() =>
                {
                    _transition = null;
                    if (commit)
                    {
                        _page = 1 - _page;
                    }
                    _phase = Phase.Idle;
                    ShowPage();
                    if (commit && _page == 1)
                    {
                        FitAuthorPage();
                    }
                });
        }

        /// <summary>正文落页后按可见纸面核对行高。保留 24 像素下限，超长配置仍可滚动阅读。</summary>
        private void FitAuthorPage()
        {
            float available = _authorScroll.viewport.rect.height;
            while (_authorBody.fontSize > 24 && Mathf.Max(_authorBody.preferredHeight, _rightColumn.preferredHeight) > available)
            {
                _authorBody.fontSize--;
                _rightColumn.fontSize = _authorBody.fontSize;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(_authorBody.rectTransform);
            _authorBody.GetComponent<ContentSizeFitter>().enabled = false;
            _authorBody.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(_authorBody.preferredHeight, _rightColumn.preferredHeight));
            _authorScroll.StopMovement();
            _authorScroll.verticalNormalizedPosition = 1f;
        }

        /// <summary>总览页的下一页按钮，交给统一的页内翻动逻辑。</summary>
        [RevButtonClick("btnNext")]
        private void NextPage()
        {
            TurnFromButton(0);
        }

        /// <summary>作者页的上一页按钮，交给统一的页内翻动逻辑。</summary>
        [RevButtonClick("btnPrevious")]
        private void PreviousPage()
        {
            TurnFromButton(1);
        }

        /// <summary>只有当前页已落稳且正是按钮所属页时才开始翻动。</summary>
        private void TurnFromButton(int originPage)
        {
            if (_phase == Phase.Idle && _page == originPage)
            {
                PrepareTurn(Phase.Turning, .21f);
                FinishTurn(true, .53f);
            }
        }

        /// <summary>验证左键、阅读阶段和书角位置，再让本次指针独占拖页。</summary>
        public void OnBeginDrag(PointerEventData eventData)
        {
            if (transform.Find("Sponsor")?.gameObject.activeSelf == true || _phase != Phase.Idle || eventData.button != PointerEventData.InputButton.Left
                || !PagePoint(eventData.pressPosition, eventData, out Vector2 uv)
                || uv.y < 0f || uv.y > 1f || uv.x < 0f || uv.x > 1f)
            {
                return;
            }
            if ((_page == 0 && uv.x < .75f) || (_page == 1 && uv.x > .25f))
            {
                return;
            }
            _dragPointer = eventData.pointerId;
            _dragStart = uv.x;
            PrepareTurn(Phase.Dragging, (uv.y - .5f) * .65f);
            OnDrag(eventData);
        }

        /// <summary>仅用本次拖页的指针更新纸面进度，避免第二个触点打断。</summary>
        public void OnDrag(PointerEventData eventData)
        {
            if (_phase == Phase.Dragging && _dragPointer == eventData.pointerId && PagePoint(eventData.position, eventData, out Vector2 uv))
            {
                SetAmount(Mathf.Clamp01((_dragStart - uv.x) * TurnDirection / .72f));
            }
        }

        /// <summary>拖页松手后按卷起进度决定翻到另一页还是回到原页。</summary>
        public void OnEndDrag(PointerEventData eventData)
        {
            if (_phase == Phase.Dragging && _dragPointer == eventData.pointerId)
            {
                bool commit = _amount >= .32f;
                FinishTurn(commit, commit ? Mathf.Lerp(.20f, .47f, 1f - _amount) : .27f);
            }
        }

        /// <summary>将屏幕指针换算为纸面纹理坐标，供书角命中与拖动进度使用。</summary>
        private bool PagePoint(Vector2 point, PointerEventData eventData, out Vector2 uv)
        {
            RectTransform rect = _paper.rectTransform;
            bool hit = RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, point, eventData.pressEventCamera, out Vector2 local);
            uv = (local - rect.rect.min) / rect.rect.size;
            return hit;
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
            _opening.Fold(() => _phase = Phase.Folded, () => _phase = Phase.Opening, () =>
            {
                _phase = Phase.Idle;
                ShowPage();
            });
        }

#if UNITY_ANDROID || UNITY_EDITOR
        /// <summary>复用当前书页的青色按钮和图标。旧预制体缺少赞助层时跳过。</summary>
        private void BuildWeChatEntry()
        {
            var layer = transform.Find("Sponsor");
            if (layer == null || layer.Find("btnWeChat") != null)
            {
                return;
            }
            var close = (RectTransform)layer.Find("btnCloseSponsor");
            var template = transform.Find("Pages/Overview/btnRepository").GetComponent<Button>();
            var entry = Instantiate(template, layer, false);
            entry.name = "btnWeChat";
            var rect = (RectTransform)entry.transform;
            rect.sizeDelta = new Vector2(245f, 62f);
            rect.anchoredPosition = new Vector2(-110f, -426f);
            close.anchoredPosition = new Vector2(125f, -426f);
            entry.GetComponentInChildren<Text>(true).text = "前往微信";
            entry.onClick = new Button.ButtonClickedEvent();

            // 为同一手机上的扫码步骤留出一行，收款码等比缩放。
            var code = (RectTransform)layer.Find("Code");
            code.sizeDelta *= .94f;
            code.anchoredPosition = new Vector2(0f, 32f);
            var hint = Instantiate(layer.Find("Thanks").GetComponent<Text>(), layer, false);
            hint.name = "WeChatHint";
            hint.rectTransform.anchoredPosition = new Vector2(0f, -355f);
            hint.rectTransform.sizeDelta = new Vector2(680f, 46f);
            hint.resizeTextMaxSize = hint.fontSize = 25;
            hint.raycastTarget = false;
            hint.text = "请先截图，再到微信「扫一扫」从相册选择截图";
            entry.onClick.AddListener(() => OpenWeChat(hint));
            ButtonFeedback.Attach(layer, "btnWeChat");
        }

        /// <summary>限定微信包名并请求系统启动应用，付款由用户在微信内扫码确认。</summary>
        private static void OpenWeChat(Text hint)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.MAIN");
                using var target = intent.Call<AndroidJavaObject>("setPackage", "com.tencent.mm");
                using var launcher = intent.Call<AndroidJavaObject>("addCategory", "android.intent.category.LAUNCHER");
                using var flags = intent.Call<AndroidJavaObject>("addFlags", 0x10200000);
                activity.Call("startActivity", intent);
            }
            catch (Exception error)
            {
                Debug.LogWarning("微信启动失败：" + error.Message);
                hint.text = "无法打开微信，请检查是否已安装微信，或使用另一台设备扫码";
            }
#else
            hint.text = "安卓设备可前往微信，请先截图再从扫一扫的相册选择";
#endif
        }
#endif

        /// <summary>在总览页显示赞助弹层，保留当前书页。</summary>
        [RevButtonClick("btnSponsor")]
        private void ShowSponsor()
        {
            if (_phase == Phase.Idle && _page == 0)
            {
                Transform layer = transform.Find("Sponsor");
                if (layer != null)
                {
                    layer.gameObject.SetActive(true);
                    FrontMotion.Open(layer, "pop", null);
                }
            }
        }

        /// <summary>关闭赞助弹层并回到项目总览。</summary>
        [RevButtonClick("btnCloseSponsor")]
        private void HideSponsor()
        {
            Transform layer = transform.Find("Sponsor");
            if (layer != null && layer.gameObject.activeSelf)
            {
                if (IsOpened)
                {
                    FrontMotion.Close(layer, "pop", () => layer.gameObject.SetActive(false));
                }
                else
                {
                    layer.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>请求打开项目仓库的完整链接，走统一外链入口。</summary>
        [RevButtonClick("btnRepository")]
        private void OpenRepository()
        {
            OpenRepositoryLink();
        }

        /// <summary>开源书与小屋结尾共用固定仓库地址和预览拦截，只有点按后才请求浏览器。</summary>
        internal static void OpenRepositoryLink()
        {
            OpenExternal(RepositoryUrl);
        }

        /// <summary>把完整仓库链接放入系统剪贴板并显示反馈。</summary>
        [RevButtonClick("btnCopyRepository")]
        private void CopyRepository()
        {
            GUIUtility.systemCopyBuffer = RepositoryUrl;
            ShowNotice("已复制仓库地址");
        }

        /// <summary>优先打开配置中的群邀请链接，链接无效时使用群名片。</summary>
        [RevButtonClick("btnJoinGroup")]
        private void JoinGroup()
        {
            // 优先验证项目提供的完整邀请地址，无法解析时仍可通过群号码打开名片。
            if (Uri.TryCreate(configuration.GroupInviteUrl?.Trim(), UriKind.Absolute, out Uri invite) && invite.Scheme == Uri.UriSchemeHttps)
            {
                OpenExternal(invite.AbsoluteUri);
                return;
            }
            ShowNotice("若 QQ 没有打开，可复制群号后在 QQ 中搜索");
            OpenGroupCard();
        }

        /// <summary>小屋和开源书共用固定群名片，预览时沿用外链拦截，不额外加载开源书资源。</summary>
        internal static void OpenGroupCard()
        {
            OpenExternal(GroupCardUrl);
        }

        /// <summary>把交流群号码写入剪贴板并反馈复制成功。</summary>
        [RevButtonClick("btnCopyGroup")]
        private void CopyGroup()
        {
            GUIUtility.systemCopyBuffer = GroupNumber;
            ShowNotice("已复制群号");
        }

        /// <summary>通过统一入口请求打开外链，隔离验收可拦截并记录目标。</summary>
        private static void OpenExternal(string url)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (ProjectOpenSourceAutomation.RecordExternalLaunch(url))
            {
                return;
            }
#endif
            Application.OpenURL(url);
        }

        /// <summary>清除上一条短提示，再显示新提示并重新计时。</summary>
        private void ShowNotice(string message)
        {
            ClearNotice();
            _notice.text = message;
            _noticeTimer = DOVirtual.DelayedCall(3f, ClearNotice).SetRecyclable(false);
        }

        /// <summary>撤销提示定时并清空当前反馈文字。</summary>
        private void ClearNotice()
        {
            _noticeTimer?.Kill();
            _noticeTimer = null;
            _notice.text = "";
        }

        /// <summary>退出时取消整本书和阅读页的演出，确保旧回调不会恢复输入。</summary>
        private void StopMotion()
        {
            _opening?.Stop();
            StopPageMotion();
        }

        /// <summary>停止手动翻页和提示，合书时继续接管当前的开书进度。</summary>
        private void StopPageMotion()
        {
            _transition?.Kill();
            _transition = null;
            ClearNotice();
        }
    }
}
