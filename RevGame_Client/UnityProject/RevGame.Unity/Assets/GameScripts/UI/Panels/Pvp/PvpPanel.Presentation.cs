using System;
using DG.Tweening;
using RevGame.UI;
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

        /// <summary>沿用生效入节点层级作为当前击败可见，从同一处读取该值。</summary>
        internal bool DefeatVisible => _defeat.activeInHierarchy;

        /// <summary>关闭击败。</summary>
        [RevButtonClick("closeDefeat")]
        private void CloseDefeat()
        {
            Show(_defeat, false);
        }
        /// <summary>保存反馈版本，供对战界面读取；保存对话气泡版本，供对战界面读取；保存提示版本，供对战界面读取；保存移动光标，供对战界面读取；保存提子数，供对战界面读取；保存眼位版本，供对战界面读取。</summary>
        private int _feedbackVersion, _speechVersion, _hintVersion, _moveCursor, _captures, _eyeVersion;
        /// <summary>保存下一个嘲讽，供对战界面读取。</summary>
        private float _nextTaunt;
        /// <summary>跟踪对战界面的计数中是否成立；跟踪对战界面的结算中是否成立。</summary>
        private bool _counting, _settling;
        /// <summary>负责显示结果标题的文字控件。</summary>
        private Text _outcomeTitle;
        /// <summary>单独控制文字透明度，结算标题淡入淡出时底色始终不透明。</summary>
        private CanvasGroup _outcomeGroup;
        /// <summary>胜负大字背后的全屏黑底，随对局面板创建，演出停止或复用时隐藏。</summary>
        private GameObject _outcomeBackdrop;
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

        /// <summary>建立独立的全屏底色和居中文字，文字复用已有结果文字的字体与材质。</summary>
        private void BindOutcomeTitle()
        {
            _outcomeBackdrop = new GameObject("outcomeBackdrop", typeof(RectTransform), typeof(Image)) { layer = gameObject.layer };
            var backdrop = _outcomeBackdrop.GetComponent<Image>();
            backdrop.rectTransform.SetParent(transform, false);
            GameMobileLayout.StretchToParent(backdrop.rectTransform);
            GameMobileLayout.UseBlackBackdrop(backdrop);
            Show(_outcomeBackdrop, false);

            _outcomeTitle = Instantiate(_resultText, transform, false);
            _outcomeTitle.name = "outcomeTitle";
            _outcomeTitle.raycastTarget = false;
            _outcomeTitle.alignment = TextAnchor.MiddleCenter;
            _outcomeTitle.resizeTextForBestFit = false;
            _outcomeTitle.fontSize = 112;
            var rect = _outcomeTitle.rectTransform;
            rect.anchorMin = new Vector2(.2f, .36f);
            rect.anchorMax = new Vector2(.8f, .64f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            if (!_outcomeTitle.TryGetComponent(out Outline outline))
            {
                outline = _outcomeTitle.gameObject.AddComponent<Outline>();
            }
            outline.effectColor = new Color(.07f, .05f, .08f, 1f);
            outline.effectDistance = new Vector2(4f, -4f);
            _outcomeGroup = _outcomeTitle.gameObject.AddComponent<CanvasGroup>();
            _outcomeGroup.blocksRaycasts = false;
            Show(_outcomeTitle.gameObject, false);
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
            Show(_defeat, false);
            _moveCursor = _captures = _eyeVersion = 0;
            _feedbackVersion = _speechVersion = _hintVersion = 0;
            _nextTaunt = 0;
            _counting = _settling = false;
            Show(_outcomeTitle.gameObject, false);
            Show(_outcomeBackdrop, false);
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

        /// <summary>刷新匹配反馈。</summary>
        private void RefreshMatchFeedback(PvpService service, bool playing)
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

            if (_feedbackVersion != service.FeedbackVersion)
            {
                _feedbackVersion = service.FeedbackVersion;
                PopToast(service.Feedback);
            }
            RefreshSounds(service, core);

            Show(_portrait.gameObject, playing);
            if (playing)
            {
                RefreshSpeech(service, starting);
            }
            else
            {
                _speechTween?.Kill(false);
                _speechTween = null;
                Show(_bubble.gameObject, false);
                _portrait.sprite = _idlePortrait;
            }

            if (core.Phase == GoPhase.Finished && !ReferenceEquals(_countCore, core))
            {
                BeginResult(service, core);
            }
            // 大字退场后才展示败北面板。关闭后同一局不会再次弹出。
            if (!_settling && core.Phase == GoPhase.Finished && service.MySide != GoSide.Empty &&
                core.Winner == GoCore.Opponent(service.MySide) && !ReferenceEquals(_shownDefeat, core))
            {
                _shownDefeat = core;
                Show(_defeat, true);
            }
        }

        /// <summary>接收本帧的建议或事件，按 Excel 台词组轮换，同一报告只播一次。</summary>
        private void RefreshSpeech(PvpService service, bool starting)
        {
            if (RefreshAnalysisSpeech(service))
            {
                _hintVersion = service.HintRevision;
                _speechVersion = service.SpeechVersion;
                return;
            }
            string cue = "";
            string point = "";
            if (starting && service.IsComputerGame)
            {
                cue = "Opening";
            }
            else if (_hintVersion != service.HintRevision)
            {
                cue = service.HintSource;
                if (service.SuggestionCount > 0)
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
            else if (service.IsComputerGame && Time.unscaledTime >= _nextTaunt && !_bubble.gameObject.activeSelf)
            {
                cue = "Taunt";
            }
            _hintVersion = service.HintRevision;
            _speechVersion = service.SpeechVersion;
            if (!string.IsNullOrEmpty(cue))
            {
                _analysisSpeech = false;
                _hintSpeech = cue.StartsWith("Hint", StringComparison.Ordinal);
                ShowYayaLine(cue, point);
            }
        }

        /// <summary>自动和手动建议使用同一气泡，整行读取停留时间和表情，坐标只填入最终着手。</summary>
        private void ShowYayaLine(string cue, string point)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            LastCue = cue;
#endif
            var line = _yayaLines.Take(cue);
            Set(_speech, line.Line.Replace("{point}", point));
            // 用当前宽度测量换行后的正文。从底边向上留空间，台词再长也维持固定字号。
            var bubbleRect = (RectTransform)_bubble.transform;
            float height = Mathf.Ceil(_speech.preferredHeight + _speech.rectTransform.offsetMin.y - _speech.rectTransform.offsetMax.y);
            float normalHeight = ((RectTransform)transform).rect.height * (bubbleRect.anchorMax.y - bubbleRect.anchorMin.y);
            bubbleRect.sizeDelta = new Vector2(bubbleRect.sizeDelta.x, Mathf.Max(0, height - normalHeight));
            _speechTween?.Kill(false);
            // 先停旧动画再换表情，避免旧回调把新台词的立绘切回默认图。
            _portrait.sprite = GetMatchPortrait(line.Expression);
            _speechTween = SlideMessage(_bubble, 50, line.Seconds, () => _portrait.sprite = _idlePortrait);
            _nextTaunt = Time.unscaledTime + TauntGapSeconds;
        }

        /// <summary>执行弹出短提示，处理本次对战界面操作。</summary>
        private void PopToast(string text)
        {
            if (_battleVisible && !string.IsNullOrEmpty(text))
            {
                Set(_toastText, text);
                _toastTween?.Kill(false);
                _toastTween = SlideMessage(_toast, -92, 1.7f);
            }
        }

        /// <summary>返回对战界面的 Slide 消息结果。</summary>
        private static Tween SlideMessage(CanvasGroup group, float offset, float seconds, Action onHidden = null)
        {
            var rect = (RectTransform)group.transform;
            group.alpha = 0;
            rect.anchoredPosition = new Vector2(offset, rect.anchoredPosition.y);
            Show(group.gameObject, true);
            return DOTween.Sequence().SetUpdate(true)
                .Append(rect.DOAnchorPosX(0, .34f).SetEase(Ease.OutBack))
                .Join(group.DOFade(1, .20f))
                .AppendInterval(seconds)
                .Append(group.DOFade(0, .24f))
                .Join(rect.DOAnchorPosX(offset * .30f, .24f))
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

        /// <summary>使用房间快照中的计分文案开始本局结算演出，棋盘计分仍读取权威模型。</summary>
        private void BeginResult(PvpService service, GoCore core)
        {
            _countCore = core;
            _countTween?.Kill(false);
            _settling = true;
            Sequence sequence = DOTween.Sequence().SetUpdate(true);
            _countTween = sequence;
            if (core.EndReason == GoEndReason.Scored)
            {
                if (core.AutomaticScoring)
                {
                    string notice = core.PlacementLimitReached ? "落子已满 · 强制结算" : "双方停一手 · 自动计分";
                    PvpNoticePanel.ShowMessage(notice, ScoreNoticeSeconds);
                    // 顶部弹幕先进入并退场，再开始逐棋子表现。规则在本手已经完成结算。
                    sequence.AppendInterval(ScoreNoticeSeconds + .25f);
                }
                AppendScoreCount(sequence, core);
            }
            else
            {
                Set(_resultText, service.RoomSnapshot.ResultText);
            }
            AppendOutcome(sequence, service, core);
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

        /// <summary>计分结束后显示全屏黑底，胜负标题弹入、停留并退场，随后交回对局结算控件。</summary>
        private void AppendOutcome(Sequence sequence, PvpService service, GoCore core)
        {
            bool draw = core.Winner == GoSide.Empty;
            bool won = !draw && core.Winner == service.MySide;
            _outcomeTitle.text = draw ? "和棋" : service.MySide == GoSide.Empty
                ? core.Winner == GoSide.Black ? "黑方胜" : "白方胜"
                : won ? "胜利" : "败北";
            _outcomeTitle.color = draw || won || service.MySide == GoSide.Empty ? new Color(1f, .83f, .45f) : new Color(1f, .64f, .70f);
            RectTransform rect = _outcomeTitle.rectTransform;
            rect.localScale = Vector3.one * .25f;
            _outcomeGroup.alpha = 0;
            sequence.AppendCallback(() =>
            {
                // 顶层提示在独立画布上，胜负交付时收掉仍可见的对局提示。
                RevUI.Close<PvpNoticePanel>();
                // 先铺黑底，再把标题提到同一画布最上方。标题透明度变化时下面仍是纯黑。
                _outcomeBackdrop.transform.SetAsLastSibling();
                rect.SetAsLastSibling();
                Show(_outcomeBackdrop, true);
                Show(_outcomeTitle.gameObject, true);
                if (core.EndReason != GoEndReason.Scored)
                {
                    PlayMatchSound(ResultSound, .52f);
                }
            });
            sequence.Append(rect.DOScale(1f, .34f).SetEase(Ease.OutBack))
                .Join(_outcomeGroup.DOFade(1f, .18f))
                .AppendInterval(OutcomeHoldSeconds)
                .Append(rect.DOScale(.25f, .25f).SetEase(Ease.InBack))
                .Join(_outcomeGroup.DOFade(0f, .23f))
                .OnComplete(() =>
                {
                    Show(_outcomeTitle.gameObject, false);
                    Show(_outcomeBackdrop, false);
                    _settling = false;
                    RefreshView();
                });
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
            Set(_resultText, "<color=#FFD586><b>" + stage + "</b></color>\n" +
                "黑  " + score.BlackStones + " 子 + " + score.BlackTerritory + " 空 = " + score.BlackArea + "\n" +
                "白  " + score.WhiteStones + " 子 + " + score.WhiteTerritory + " 空 + " + komi.ToString("0.0") + "\n" +
                "<color=#BDEEFF>白方合计 " + whiteTotal.ToString("0.0") + " 目</color>  ·  中立 " + score.Neutral);
        }
    }
}
