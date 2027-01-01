using System;
using DG.Tweening;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战面板中的表现相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpPanel
    {
        /// <summary>预制体中 boardToast 对应的短提示节点，由面板在绑定阶段取得。</summary>
        [RevBind("boardToast")] private CanvasGroup _toast;
        /// <summary>预制体中 boardToast/text 的文字控件，用来显示短提示。</summary>
        [RevBind("boardToast/text")] private Text _toastText;
        /// <summary>预制体中 yayaPortrait 对应的立绘节点，由面板在绑定阶段取得。</summary>
        [RevBind("yayaPortrait")] private Image _portrait;
        /// <summary>预制体中 yayaBubble 对应的气泡节点，由面板在绑定阶段取得。</summary>
        [RevBind("yayaBubble")] private CanvasGroup _bubble;
        /// <summary>预制体中 yayaBubble/text 的文字控件，用来显示对话气泡。</summary>
        [RevBind("yayaBubble/text")] private Text _speech;
        /// <summary>预制体中 result 对应的结果分组节点，由面板在绑定阶段取得。</summary>
        [RevBind("result")] private CanvasGroup _resultGroup;

        // 这些时长只控制镜头内反馈，取消动画不会改变时钟、棋谱或胜负。
        private const float TauntGapSeconds = 11f;
        /// <summary>落子音效使用的固定文字或标识。</summary>
        private const string PlaceSound = "Pvp/PvpPlace";
        /// <summary>捕获音效使用的固定文字或标识。</summary>
        private const string CaptureSound = "Pvp/PvpCapture";
        /// <summary>眼位音效使用的固定文字或标识。</summary>
        private const string EyeSound = "Pvp/PvpEye";
        /// <summary>结果音效使用的固定文字或标识。</summary>
        private const string ResultSound = "Pvp/PvpResult";
        /// <summary>保存匹配音效的一组值，由对战界面按索引使用。</summary>
        private static readonly string[] MatchSounds = { PlaceSound, CaptureSound, EyeSound, ResultSound };

        /// <summary>保存鸦鸦行，供对战界面读取。</summary>
        private PvpYayaLines _yayaLines;
        /// <summary>保存空闲立绘，供对战界面读取。</summary>
        private Sprite _idlePortrait;
        /// <summary>保存匹配音效，供对战界面读取。</summary>
        private RevSoundScope _matchSound;
        /// <summary>保存短提示补间动画的动画引用，供对战界面停止或替换本次播放；保存对话气泡补间动画的动画引用，供对战界面停止或替换本次播放；保存数量补间动画的动画引用，供对战界面停止或替换本次播放。</summary>
        private Tween _toastTween, _speechTween, _countTween;
        /// <summary>保存上次已显示，供对战界面读取；保存数量核心，供对战界面读取；保存已显示击败，供对战界面读取。</summary>
        private GoCore _lastPresented, _countCore, _shownDefeat;
        /// <summary>预制体中 defeat 对应的击败节点，由面板在绑定阶段取得。</summary>
        [RevBind("defeat")] private GameObject _defeat;

        /// <summary>结算入口同时提供无图标的青玉按钮模板。</summary>
        [RevBind("defeat/closeDefeat")] private Button _scoreAction;

        /// <summary>沿用生效入节点层级作为当前击败可见，从同一处读取该值。</summary>
        internal bool DefeatVisible => _defeat.activeInHierarchy;

        /// <summary>退场只回收本局的败北页，新的结算不会被旧回调隐藏。</summary>
        [RevButtonClick("closeDefeat")]
        private void CloseDefeat()
        {
            if (!_defeatLeaving)
            {
                _defeatLeaving = true;
                FrontMotion.Close(_defeat.transform, "result", FinishDefeat);
            }
        }

        /// <summary>合并同一败北页的连续关闭。</summary>
        private bool _defeatLeaving;

        /// <summary>退场完成后恢复原本的计分操作。</summary>
        private void FinishDefeat()
        {
            _defeatLeaving = false;
            Show(_defeat, false);
        }
        /// <summary>保存反馈版本，供对战界面读取；保存对话气泡版本，供对战界面读取；保存提示版本，供对战界面读取；保存移动光标，供对战界面读取；保存提子数，供对战界面读取；保存眼位版本，供对战界面读取。</summary>
        private int _feedbackVersion, _speechVersion, _hintVersion, _moveCursor, _captures, _eyeVersion;
        // 试落和扩张反馈只解释当前棋面，确认落子后立即收起旧提示。
        private int _feedbackSequence = -1;
        /// <summary>保存下一个嘲讽，供对战界面读取。</summary>
        private float _nextTaunt;
        /// <summary>分别表示棋盘正在清点和仍在展示终局演出，用于控制棋盘结算动作。</summary>
        private bool _counting, _settling;
        /// <summary>负责显示结果标题的文字控件。</summary>
        private Text _outcomeTitle;
        /// <summary>让立绘和标题同步淡入淡出，组外的结算底色始终不透明。</summary>
        private CanvasGroup _outcomeGroup;
        /// <summary>胜负大字背后的全屏黑底，随对局面板创建，演出停止或复用时隐藏。</summary>
        private GameObject _outcomeBackdrop;
        /// <summary>九路围棋胜利时显示现有鸦鸦立绘。Image 只持有本次结算使用的图集 Sprite 副本。</summary>
        private Image _outcomeArt;
        /// <summary>胜利标题入场结束后显示的返厅与查看结算按钮组，随胜利页一起隐藏。</summary>
        private GameObject _victoryActions;
        /// <summary>从胜局确认起借用的决斗图集。胜利演出结束、棋局重置或离场时归还。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _victoryAtlas;
        /// <summary>结果停留，单位为秒。</summary>
        private const float OutcomeHoldSeconds = 1.5f;
        /// <summary>积分提示，单位为秒。</summary>
        private const float ScoreNoticeSeconds = 1.2f;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>保存音效 Evidence 的一组值，由对战界面按索引使用。</summary>
        private readonly RevSoundHandle[] _soundEvidence = new RevSoundHandle[MatchSounds.Length];
        /// <summary>读取当前已完成音效遮罩，由所属对象在状态变化时更新。</summary>
        internal int CompletedSoundMask
        {
            get;
            private set;
        }
        /// <summary>读取当前上次提示，由所属对象在状态变化时更新。</summary>
        internal string LastCue
        {
            get;
            private set;
        } = "";
#endif

        // 测试查询直接读取视图当前的可见事实，避免把播放请求当成渲染成功。
        internal bool PortraitVisible => _portrait.gameObject.activeInHierarchy && _portrait.sprite != null;
        /// <summary>对战界面读取的气泡可见，由当前实例提供。</summary>
        internal bool BubbleVisible => _bubble.gameObject.activeInHierarchy && _bubble.alpha > .01f;
        /// <summary>对战界面读取的短提示可见，由当前实例提供。</summary>
        internal bool ToastVisible => _toast.gameObject.activeInHierarchy && _toast.alpha > .01f;
        /// <summary>对战界面读取的可见对话气泡，由当前实例提供。</summary>
        internal string VisibleSpeech => BubbleVisible ? _speech.text : "";
        /// <summary>对战界面读取的可见短提示，由当前实例提供。</summary>
        internal string VisibleToast => ToastVisible ? _toastText.text : "";
        /// <summary>对战界面读取的计数中，由当前实例提供。</summary>
        internal bool Counting => _counting;
        /// <summary>对战界面读取的结算中，由当前实例提供。</summary>
        internal bool Settling => _settling;
        /// <summary>对战界面读取的可见结果，由当前实例提供。</summary>
        internal string VisibleOutcome => _outcomeGroup != null && _outcomeGroup.gameObject.activeInHierarchy && _outcomeGroup.alpha > .01f ? _outcomeTitle.text : "";
        /// <summary>沿用生效入节点层级作为当前积分 Confirmation 可见，从同一处读取该值。</summary>
        internal bool ScoreConfirmationVisible => _scoring.activeInHierarchy;
        /// <summary>对战界面读取的回放可见，由当前实例提供。</summary>
        internal bool ReplayVisible => !DefeatVisible && _result.activeInHierarchy && _previous.gameObject.activeInHierarchy;
        /// <summary>对战界面读取的可见结果，由当前实例提供。</summary>
        internal string VisibleResult => _result.activeInHierarchy ? _resultText.text : "";
        /// <summary>沿用棋盘作为当前棋盘适用检查，从同一处读取该值。</summary>
        internal PvpBoardView BoardForCheck => _board;
        /// <summary>对战界面读取的立绘精灵图适用检查，由当前实例提供。</summary>
        internal string PortraitSpriteForCheck => PortraitVisible ? _portrait.sprite.name : "";
        /// <summary>对战界面读取的立绘已打包适用检查，由当前实例提供。</summary>
        internal bool PortraitPackedForCheck => PortraitVisible && _portrait.sprite.packed;
        /// <summary>对战界面读取的气泡宽度比例，由当前实例提供。</summary>
        internal float BubbleWidthFraction => ((RectTransform)_bubble.transform).rect.width / ((RectTransform)transform).rect.width;
        /// <summary>比较气泡与立绘相对各自设计锚点的横向位移，宽屏下两者应同步。</summary>
        internal float BubbleAnchorDelta => ((RectTransform)_bubble.transform).anchoredPosition.x - _portrait.rectTransform.anchoredPosition.x;
        /// <summary>对战界面读取的气泡高度比例，由当前实例提供。</summary>
        internal float BubbleHeightFraction => ((RectTransform)_bubble.transform).rect.height / ((RectTransform)transform).rect.height;
        /// <summary>对战界面读取的气泡已有标题，由当前实例提供。</summary>
        internal bool BubbleHasTitle => _bubble.transform.Find("name") != null;
        /// <summary>对战界面读取的对话气泡上限字体尺寸，由当前实例提供。</summary>
        internal int SpeechMaxFontSize => _speech.resizeTextForBestFit ? _speech.resizeTextMaxSize : _speech.fontSize;
        /// <summary>对战界面读取的对话气泡 Fits，由当前实例提供。</summary>
        internal bool SpeechFits => !BubbleVisible || _speech.preferredHeight <= _speech.rectTransform.rect.height + 1;

        /// <summary>执行准备匹配音效，处理本次对战界面操作。</summary>
        private void PrepareMatchSound()
        {
            _matchSound = RevSound.OpenScope();
            RevSound.Preload(MatchSounds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RevSound.VoiceFinished += ObserveSoundFinished;
#endif
        }

        /// <summary>为胜负演出建立全屏底色及共用内容组，独立布置立绘和复用字体的标题。</summary>
        private void BindOutcomeTitle()
        {
            _outcomeBackdrop = new GameObject("outcomeBackdrop", typeof(RectTransform), typeof(Image)) { layer = gameObject.layer };
            var backdrop = _outcomeBackdrop.GetComponent<Image>();
            backdrop.rectTransform.SetParent(transform, false);
            GameMobileLayout.StretchToParent(backdrop.rectTransform);
            GameMobileLayout.UseBlackBackdrop(backdrop);
            Show(_outcomeBackdrop, false);

            var content = new GameObject("outcomeContent", typeof(RectTransform), typeof(CanvasGroup)) { layer = gameObject.layer };
            var contentRect = (RectTransform)content.transform;
            contentRect.SetParent(transform, false);
            GameMobileLayout.StretchToParent(contentRect);
            _outcomeGroup = content.GetComponent<CanvasGroup>();
            _outcomeGroup.blocksRaycasts = false;

            var art = new GameObject("victoryArt", typeof(RectTransform), typeof(Image)) { layer = gameObject.layer };
            _outcomeArt = art.GetComponent<Image>();
            _outcomeArt.rectTransform.SetParent(contentRect, false);
            PvpTutorialControls.SetRect(_outcomeArt.rectTransform, .13f, .055f, .53f, .945f);
            _outcomeArt.preserveAspect = true;
            _outcomeArt.raycastTarget = false;
            _outcomeArt.enabled = false;

            _outcomeTitle = Instantiate(_resultText, contentRect, false);
            _outcomeTitle.name = "outcomeTitle";
            _outcomeTitle.raycastTarget = false;
            _outcomeTitle.alignment = TextAnchor.MiddleCenter;
            _outcomeTitle.resizeTextForBestFit = false;
            _outcomeTitle.fontSize = 112;
            if (!_outcomeTitle.TryGetComponent(out Outline outline))
            {
                outline = _outcomeTitle.gameObject.AddComponent<Outline>();
            }
            outline.effectColor = new Color(.07f, .05f, .08f, 1f);
            outline.effectDistance = new Vector2(4f, -4f);
            BindOutcomeActions(contentRect);
            Show(content, false);
        }

        /// <summary>复用对局按钮样式装配两个结果页的动作。返回大厅走现有退场入口。</summary>
        private void BindOutcomeActions(RectTransform victory)
        {
            RectTransform actions = PvpTutorialControls.Rect("actions", victory, 0f, 0f, 1f, 1f);
            _victoryActions = actions.gameObject;
            _victoryActions.layer = gameObject.layer;
            PvpTutorialControls.Button("returnHome", _newGame, actions, "返回大厅", .55f, .19f, .72f, .265f, Back);
            PvpTutorialControls.Button("viewScore", _scoreAction, actions, "查看结算", .74f, .19f, .91f, .265f, FinishOutcome);
            PvpTutorialControls.Button("returnHome", _newGame, _defeat.transform, "返回大厅", .76f, .22f, .93f, .29f, Back);
            Show(_victoryActions, false);
        }

        /// <summary>收起演出并先解除 Image 引用，再归还当前胜局占用的立绘资源。</summary>
        private void HideOutcome()
        {
            Show(_outcomeGroup.gameObject, false);
            Show(_outcomeBackdrop, false);
            Show(_victoryActions, false);
            ReleaseVictoryArt();
        }

        /// <summary>离开全屏演出并恢复原来的计分和复盘操作。败北演出退场时由刷新继续显示败北页。</summary>
        private void FinishOutcome()
        {
            HideOutcome();
            _settling = false;
            RefreshView();
        }

        /// <summary>释放图集 Sprite 副本和图集租约。直接销毁或等待加载时也允许调用。</summary>
        private void ReleaseVictoryArt()
        {
            if (_outcomeArt != null)
            {
                Sprite sprite = _outcomeArt.sprite;
                _outcomeArt.enabled = false;
                _outcomeArt.sprite = null;
                if (sprite != null)
                {
                    Destroy(sprite);
                }
            }
            _victoryAtlas?.Dispose();
            _victoryAtlas = null;
        }

        /// <summary>归还匹配音效。</summary>
        private void ReleaseMatchSound()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RevSound.VoiceFinished -= ObserveSoundFinished;
#endif
            _matchSound?.Dispose();
            _matchSound = null;
            foreach (string sound in MatchSounds)
            {
                RevSound.Unload(sound);
            }
        }

        /// <summary>面板和池租约均可复用。取消各自的Tween后恢复透明度与位移，旧完成回调不能隐藏新气泡。</summary>
        private void ResetMatchFeedback()
        {
            ResetAnalysisHud();
            _toastTween?.Kill(false);
            _speechTween?.Kill(false);
            _countTween?.Kill(false);
            _toastTween = _speechTween = _countTween = null;
            _lastPresented = _countCore = _shownDefeat = null;
            _defeatLeaving = false;
            Show(_defeat, false);
            _moveCursor = _captures = _eyeVersion = 0;
            _feedbackVersion = _speechVersion = _hintVersion = 0;
            _feedbackSequence = -1;
            _nextTaunt = 0;
            _counting = _settling = false;
            HideOutcome();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            CompletedSoundMask = 0;
            LastCue = "";
            Array.Clear(_soundEvidence, 0, _soundEvidence.Length);
#endif
            _resultGroup.alpha = 1;
            ((RectTransform)_resultGroup.transform).anchoredPosition = Vector2.zero;
            Show(_toast.gameObject, false);
            Show(_bubble.gameObject, false);
            _portrait.sprite = _idlePortrait;
            Show(_portrait.gameObject, false);
            if (_board != null)
            {
                _board.ResetScoreCount();
            }
        }

        /// <summary>普通落子和扩张均交付鸦鸦提示，其它阶段清理气泡和立绘。</summary>
        private void RefreshMatchFeedback(PvpService service, bool showSpeech)
        {
            GoCore core = service.Core;
            if (!_battleVisible || core == null || _yayaLines == null)
            {
                if (_lastPresented != null)
                {
                    ResetMatchFeedback();
                }
                return;
            }

            bool starting = _lastPresented == null || core.Sequence < _lastPresented.Sequence;
            if (starting)
            {
                ResetMatchFeedback();
                _moveCursor = service.Moves.Count;
                _captures = core.BlackCaptures + core.WhiteCaptures;
                _eyeVersion = _board.EyeVersion;
                _feedbackVersion = service.FeedbackVersion;
                _speechVersion = service.SpeechVersion;
                _hintVersion = service.HintRevision;
            }
            _lastPresented = core;

            bool newFeedback = _feedbackVersion != service.FeedbackVersion && service.FeedbackSequence == core.Sequence;
            _feedbackVersion = service.FeedbackVersion;
            if (_feedbackSequence >= 0 && (_feedbackSequence != core.Sequence || service.ReplayStep >= 0))
            {
                _feedbackSequence = -1;
                _speechTween?.Kill(false);
                Show(_bubble.gameObject, false);
                _portrait.sprite = _idlePortrait;
            }
            RefreshSounds(service, core);

            Show(_portrait.gameObject, showSpeech);
            if (showSpeech)
            {
                // 模型赛已有逐手解说。普通对局优先回应玩家刚点的棋格，避免同帧闲聊覆盖。
                if (newFeedback && !service.ModelMatch && service.ReplayStep < 0 && !string.IsNullOrEmpty(service.Feedback))
                {
                    ShowBoardFeedback(service, service.Feedback);
                }
                else
                {
                    RefreshSpeech(service, starting);
                }
            }
            else
            {
                _speechTween?.Kill(false);
                _speechTween = null;
                Show(_bubble.gameObject, false);
                _portrait.sprite = _idlePortrait;
                if (newFeedback && !service.ModelMatch)
                {
                    PopToast(service.Feedback);
                }
            }

            if (core.Phase == GoPhase.Finished && !ReferenceEquals(_countCore, core))
            {
                BeginResult(service, core);
            }
            // 大字退场后才展示败北面板。关闭后同一局不会再次弹出。
            if (!service.ModelMatch && !_settling && core.Phase == GoPhase.Finished && service.MySide != GoSide.Empty &&
                core.Winner == GoCore.Opponent(service.MySide) && !ReferenceEquals(_shownDefeat, core))
            {
                _shownDefeat = core;
                Show(_defeat, true);
                FrontMotion.Open(_defeat.transform, "result", null);
            }
        }

        /// <summary>接收本帧的建议或事件，按 Excel 台词组轮换，同一报告只播一次。</summary>
        private void RefreshSpeech(PvpService service, bool starting)
        {
            if (service.ModelMatch)
            {
                if (service.ReplayStep < 0 && (starting || _speechVersion != service.SpeechVersion))
                {
                    _speechVersion = service.SpeechVersion;
                    ShowYayaLine(service, service.CastHand == 0 ? "Opening" : service.SpeechCue,
                        service.SpeechPoint, service.CastDirection);
                }
                return;
            }
            // 自动分析等操作提示读完再说，玩家主动请求的建议可以立即接管。
            if (_feedbackSequence >= 0 && _bubble.gameObject.activeSelf && _hintVersion == service.HintRevision)
            {
                return;
            }
            if (RefreshAnalysisSpeech(service))
            {
                _hintVersion = service.HintRevision;
                _speechVersion = service.SpeechVersion;
                return;
            }
            string cue = "";
            string point = "";
            string direction = "";
            // 旧版开场白只适合人机。真人联机仅在新局开始时打招呼，避开回放和中途重连。
            bool networkOpening = _yayaLines.HasRoleLines && service.Mode != PvpConnectionMode.Local &&
                service.ReplayStep < 0 && service.Moves.Count == 0;
            if (starting && (service.IsComputerGame || networkOpening) && service.Core.Phase == GoPhase.Playing)
            {
                cue = "Opening";
            }
            else if (_hintVersion != service.HintRevision)
            {
                cue = service.HintSource;
                if (service.ExpansionHint is GoExpansion expansion)
                {
                    point = PvpService.FormatPoint(expansion.Anchor % GoCore.BoardSize, expansion.Anchor / GoCore.BoardSize);
                    direction = service.ExpansionHintDirection;
                }
                else if (service.SuggestionCount > 0)
                {
                    var hint = service.Suggestions[0];
                    point = PvpService.FormatPoint(hint.X, hint.Y);
                }
            }
            else if (_speechVersion != service.SpeechVersion)
            {
                cue = service.SpeechCue;
                point = service.SpeechPoint;
            }
            else if (service.Core.Phase == GoPhase.Playing && service.IsComputerGame && Time.unscaledTime >= _nextTaunt && !_bubble.gameObject.activeSelf)
            {
                cue = "Taunt";
            }
            _hintVersion = service.HintRevision;
            _speechVersion = service.SpeechVersion;
            if (!string.IsNullOrEmpty(cue))
            {
                _analysisSpeech = false;
                _hintSpeech = cue.StartsWith("Hint", StringComparison.Ordinal);
                ShowYayaLine(service, cue, point, direction);
            }
        }

        /// <summary>保留模型名首尾，避免富文本或过长标识撑出气泡。</summary>
        private static string CastName(string name)
        {
            string value = (name ?? "").Replace('<', '＜').Replace('>', '＞').Replace('{', '｛').Replace('}', '｝');
            return value.Length <= 32 ? value : value.Substring(0, 17) + "…" + value.Substring(value.Length - 12);
        }

        /// <summary>共用气泡显示建议，从 Excel 取停留时间与表情，填入已验证的坐标和扩张方向。</summary>
        private void ShowYayaLine(PvpService service, string cue, string point, string direction = "")
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            LastCue = cue;
#endif
            var line = service.ModelMatch ? _yayaLines.Commentary(cue) : _yayaLines.TakeMatch(cue, service.IsComputerGame);
            if (string.IsNullOrEmpty(line.Line))
            {
                return;
            }
            string words = line.Line.Replace("{point}", point ?? "").Replace("{direction}", direction ?? "");
            if (service.ModelMatch)
            {
                words = words.Replace("{hand}", service.CastHand.ToString())
                    .Replace("{side}", service.CastSide == GoSide.Black ? "黑方" : "白方")
                    .Replace("{count}", service.CastCaptured.ToString()).Replace("{air}", service.CastAir.ToString())
                    .Replace("{size}", service.CastSize.ToString()).Replace("{black}", CastName(service.BlackName))
                    .Replace("{white}", CastName(service.WhiteName)).Replace("{model}", CastName(service.CastModel));
            }
            _feedbackSequence = -1;
            PresentSpeech(words, GetMatchPortrait(line.Expression), line.Seconds);
        }

        /// <summary>把棋盘操作结果交给鸦鸦，沿用业务原文中的提子数、禁着原因和确认要求。</summary>
        private void ShowBoardFeedback(PvpService service, string text)
        {
            _analysisSpeech = _hintSpeech = false;
            _feedbackSequence = service.Core.Sequence;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            LastCue = "BoardFeedback";
#endif
            PresentSpeech(text.Replace('<', '＜').Replace('>', '＞'), _idlePortrait, 2.6f);
        }

        /// <summary>操作反馈和表格对白共用文字测量、表情与退场动画。</summary>
        private void PresentSpeech(string words, Sprite portrait, float seconds)
        {
            Set(_speech, words);
            // 用当前宽度测量换行后的正文。从底边向上留空间，台词再长也维持固定字号。
            var bubbleRect = (RectTransform)_bubble.transform;
            float height = Mathf.Ceil(_speech.preferredHeight + _speech.rectTransform.offsetMin.y - _speech.rectTransform.offsetMax.y);
            float normalHeight = ((RectTransform)transform).rect.height * (bubbleRect.anchorMax.y - bubbleRect.anchorMin.y);
            bubbleRect.sizeDelta = new Vector2(bubbleRect.sizeDelta.x, Mathf.Max(0, height - normalHeight));
            _speechTween?.Kill(false);
            // 先停旧动画再换表情，避免旧回调把新台词的立绘切回默认图。
            _portrait.sprite = portrait;
            _speechTween = FadeMessage(_bubble, seconds, () => _portrait.sprite = _idlePortrait);
            _nextTaunt = Time.unscaledTime + TauntGapSeconds;
        }

        /// <summary>对局中由鸦鸦提示，计分等立绘隐藏的阶段才使用独立提示。</summary>
        private void PopToast(string text)
        {
            if (_battleVisible && !string.IsNullOrEmpty(text))
            {
                if (PortraitVisible && Service.Core != null && Service.Tutorial == null && Service.Core.Phase != GoPhase.Finished)
                {
                    ShowBoardFeedback(Service, text);
                    return;
                }
                Set(_toastText, text);
                _toastTween?.Kill(false);
                _toastTween = FadeMessage(_toast, 1.7f);
            }
        }

        /// <summary>安全区布局独占横坐标。切换对白时从当前透明度接续，避免覆盖宽屏偏移。</summary>
        private static Tween FadeMessage(CanvasGroup group, float seconds, Action onHidden = null)
        {
            if (!group.gameObject.activeSelf)
            {
                group.alpha = 0;
            }
            Show(group.gameObject, true);
            return DOTween.Sequence().SetUpdate(true)
                .Append(group.DOFade(1, .20f))
                .AppendInterval(seconds)
                .Append(group.DOFade(0, .24f))
                .OnComplete(() =>
                {
                    Show(group.gameObject, false);
                    onHidden?.Invoke();
                });
        }

        /// <summary>刷新音效。</summary>
        private void RefreshSounds(PvpService service, GoCore core)
        {
            // 只消费已提交棋谱；悬停、试下、复盘不会触发落子和提子音效。
            for (; _moveCursor < service.Moves.Count; _moveCursor++)
            {
                if ((GoAction)service.Moves[_moveCursor].kind == GoAction.Play)
                {
                    PlayMatchSound(PlaceSound, .55f);
                }
            }
            int captures = core.BlackCaptures + core.WhiteCaptures;
            if (captures > _captures)
            {
                PlayMatchSound(CaptureSound, .49f);
            }
            _captures = captures;
            if (_eyeVersion != _board.EyeVersion && core.Phase == GoPhase.Playing)
            {
                PlayMatchSound(EyeSound, .42f);
            }
            _eyeVersion = _board.EyeVersion;
        }

        /// <summary>播放匹配音效。</summary>
        private void PlayMatchSound(string sound, float volume)
        {
            RevSoundHandle handle = _matchSound?.Play(sound, volume) ?? RevSoundHandle.Empty;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (!handle.IsEmpty)
            {
                _soundEvidence[Array.IndexOf(MatchSounds, sound)] = handle;
            }
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>试听验收记录框架真实播完回调，而不是按钮、落子或资源加载次数。</summary>
        private void ObserveSoundFinished(RevSoundHandle handle)
        {
            for (int i = 0; i < _soundEvidence.Length; i++)
            {
                if (handle.Equals(_soundEvidence[i]))
                {
                    CompletedSoundMask |= 1 << i;
                }
            }
        }
#endif

        /// <summary>开始本局结算。胜局可在棋盘清点期间借用已有立绘，计分始终读取权威模型。</summary>
        private void BeginResult(PvpService service, GoCore core)
        {
            _countCore = core;
            _countTween?.Kill(false);
            HideOutcome();
            _settling = true;
            int version = _leaseVersion;
            if (service.ModelMatch)
            {
                // 最后一手的气泡已在本次刷新启动，接在原退场回调之后，保留 Excel 配置的完整播报时间。
                if (_speechTween != null && _speechTween.IsActive() && _bubble.gameObject.activeSelf)
                {
                    _speechTween.onComplete += () =>
                    {
                        if (IsCurrentOutcome(core, version) && ReferenceEquals(service.Core, core))
                        {
                            _speechTween = null;
                            FinishModelCommentary(service, core);
                            RefreshView();
                        }
                    };
                }
                else
                {
                    FinishModelCommentary(service, core);
                }
                return;
            }
            // 双人共屏用胜方名称展示胜局。平局和本方败北继续使用各自的结果表现。
            if (core.Winner != GoSide.Empty && (core.Winner == service.MySide || service.MySide == GoSide.Empty))
            {
                _victoryAtlas = RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas("DuelHud");
            }
            if (core.EndReason != GoEndReason.Scored)
            {
                Set(_resultText, service.RoomSnapshot.ResultText);
                ShowOutcomeAsync(service, core, version).Forget();
                return;
            }

            Sequence sequence = DOTween.Sequence().SetUpdate(true);
            _countTween = sequence;
            if (core.AutomaticScoring)
            {
                string notice = core.PlacementLimitReached ? "落子已满 · 强制结算" : "双方停一手 · 自动计分";
                PvpNoticePanel.ShowMessage(notice, ScoreNoticeSeconds);
                // 顶部弹幕先退场，再开始逐棋子表现。权威规则在本手已经完成结算。
                sequence.AppendInterval(ScoreNoticeSeconds + .25f);
            }
            AppendScoreCount(sequence, core);
            sequence.OnComplete(() => ShowOutcomeAsync(service, core, version).Forget());
        }

        /// <summary>观战没有玩家胜负立绘，先收净播报再一次性展示终局棋面和计分卡。</summary>
        private void FinishModelCommentary(PvpService service, GoCore core)
        {
            Show(_bubble.gameObject, false);
            Show(_portrait.gameObject, false);
            if (core.EndReason == GoEndReason.Scored)
            {
                _board.BeginScoreCount(core);
                _board.SetScoreProgress(GoCore.PointCount + 4);
            }
            Set(_resultText, service.RoomSnapshot.ResultText);
            PlayMatchSound(ResultSound, .52f);
            _settling = false;
        }

        /// <summary>执行 Append 积分数量，处理本次对战界面操作。</summary>
        private void AppendScoreCount(Sequence sequence, GoCore core)
        {
            sequence.AppendCallback(() =>
            {
                _counting = true;
                _board.BeginScoreCount(core);
                RenderCount(0);
                PlayMatchSound(ResultSound, .52f);
                RefreshView();
            });
            // 同一进度先逐子、再逐空、最后滚入贴目。盘面闪光与面板小计由同一份进度驱动。
            float progress = 0;
            sequence.Append(DOTween.To(() => progress, value =>
            {
                progress = value;
                RenderCount(value);
            }, GoCore.PointCount, 4.05f).SetEase(Ease.Linear));
            float komi = 0;
            sequence.Append(DOTween.To(() => komi, value =>
            {
                komi = value;
                RenderCount(GoCore.PointCount, value);
            }, core.Score.KomiHalfPoints / 2f, .72f).SetEase(Ease.OutCubic));
            sequence.AppendCallback(() =>
            {
                _counting = false;
                RenderCount(GoCore.PointCount, komi);
                // 扫光只经过最近四格，结束后推进表现游标，让中立格高亮退去。
                _board.SetScoreProgress(GoCore.PointCount + 4);
                RefreshView();
            });
        }

        /// <summary>计分或即时终局后等待本局立绘，并保证迟到的加载结果不能显示到下一局。</summary>
        private async RevTask ShowOutcomeAsync(PvpService service, GoCore core, int version)
        {
            var atlas = _victoryAtlas;
            if (atlas != null)
            {
                try
                {
                    await atlas.WaitReadyAsync();
                    if (IsCurrentOutcome(core, version))
                    {
                        _outcomeArt.sprite = atlas.GetPackedSprite("DuelVictoryArt");
                        _outcomeArt.enabled = true;
                    }
                }
                catch (Exception error)
                {
                    if (IsCurrentOutcome(core, version))
                    {
                        // 单张画面资源异常时把结算标题和后续复盘操作交给玩家。
                        RevLog.Warn("围棋胜利立绘加载失败：" + error.Message, "PvP");
                        ReleaseVictoryArt();
                    }
                }
            }
            if (IsCurrentOutcome(core, version))
            {
                PlayOutcome(service, core);
            }
        }

        /// <summary>确认异步加载仍属于当前面板租约及当前正在演出的棋局。</summary>
        private bool IsCurrentOutcome(GoCore core, int version)
        {
            return this != null && _opening && version == _leaseVersion && ReferenceEquals(_countCore, core);
        }

        /// <summary>用黑底显示胜负内容。胜利页在标题入场后等玩家选择，败北大字退场后交给败北页。</summary>
        private void PlayOutcome(PvpService service, GoCore core)
        {
            bool draw = core.Winner == GoSide.Empty;
            bool won = !draw && core.Winner == service.MySide;
            bool showVictoryPage = !draw && (won || service.MySide == GoSide.Empty);
            _outcomeTitle.text = draw ? "和棋" : service.MySide == GoSide.Empty
                ? core.Winner == GoSide.Black ? "黑方胜" : "白方胜"
                : won ? "胜利" : "败北";
            _outcomeTitle.color = draw || won || service.MySide == GoSide.Empty ? new Color(1f, .83f, .45f) : new Color(1f, .64f, .70f);
            RectTransform rect = _outcomeTitle.rectTransform;
            bool hasArt = _outcomeArt.enabled;
            PvpTutorialControls.SetRect(rect, hasArt ? .50f : .2f, .36f, hasArt ? .96f : .8f, .64f);
            rect.localScale = Vector3.one;
            _outcomeGroup.alpha = 0;
            _outcomeGroup.blocksRaycasts = showVictoryPage;
            Sequence sequence = DOTween.Sequence().SetUpdate(true).SetRecyclable(false).SetLink(gameObject);
            _countTween = sequence;
            sequence.AppendCallback(() =>
            {
                // 顶层提示在独立画布上，胜负交付时收掉仍可见的对局提示。
                RevUI.Close<PvpNoticePanel>();
                // 先铺黑底，再把标题提到同一画布最上方。标题透明度变化时下面仍是纯黑。
                _outcomeBackdrop.transform.SetAsLastSibling();
                _outcomeGroup.transform.SetAsLastSibling();
                Show(_outcomeBackdrop, true);
                Show(_outcomeGroup.gameObject, true);
                FrontMotion.Enter(rect, "result");
                if (core.EndReason != GoEndReason.Scored)
                {
                    PlayMatchSound(ResultSound, .52f);
                }
            });
            float reveal = FrontMotion.Enabled ? FrontMotion.Duration("result", true) : 0f;
            sequence.Append(_outcomeGroup.DOFade(1f, reveal * .55f)).AppendInterval(reveal * .45f);
            if (showVictoryPage)
            {
                // 成绩落稳后再交付操作，返回时不再次播放立绘与胜负提示。
                sequence.AppendCallback(() =>
                {
                    Show(_victoryActions, true);
                    FrontMotion.Enter(_victoryActions.transform, "panel");
                });
                return;
            }
            sequence.AppendInterval(OutcomeHoldSeconds)
                .Append(_outcomeGroup.DOFade(0f, FrontMotion.Enabled ? FrontMotion.Duration("result", false) : 0f))
                .OnComplete(FinishOutcome);
        }

        /// <summary>渲染数量。</summary>
        private void RenderCount(float progress, float komi = 0)
        {
            _board.SetScoreProgress(progress);
            GoScore score = _board.CountedScore;
            float whiteTotal = score.WhiteArea + komi;
            string stage = _counting
                ? progress < _board.CountStoneTotal ? "逐子清点" : progress < GoCore.PointCount ? "逐格清点" : "白方贴目"
                : _countCore.Winner == GoSide.Empty ? "和棋" :
                    (_countCore.Winner == GoSide.Black ? "黑方胜  " : "白方胜  ") + (Math.Abs(_countCore.Score.DifferenceHalfPoints) / 2f).ToString("0.0") + " 目";
            PaintScoreCard(_counting ? score : _countCore.Score, komi, _counting ? stage : null);
            Set(_resultText, "<color=#FFD586><b>" + stage + "</b></color>\n" +
                "黑  " + score.BlackStones + " 子 + " + score.BlackTerritory + " 空 = " + score.BlackArea + "\n" +
                "白  " + score.WhiteStones + " 子 + " + score.WhiteTerritory + " 空 + " + komi.ToString("0.0") + "\n" +
                "<color=#BDEEFF>白方合计 " + whiteTotal.ToString("0.0") + " 目</color>  ·  中立 " + score.Neutral);
        }
    }
}
