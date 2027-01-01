using DG.Tweening;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Endless
{
    /// <summary>三个固定位置及两个附加按钮的点击意图，由 HUD 按当前业务阶段消费。</summary>
    internal enum EndlessModalCommand
    {
        /// <summary>左侧选项，对应现有业务序号 0。</summary>
        Left = 0,
        /// <summary>中间选项，对应现有业务序号 1。</summary>
        Middle = 1,
        /// <summary>右侧选项，对应现有业务序号 2。</summary>
        Right = 2,
        /// <summary>暂停页的关闭或返回，对应继续本局。</summary>
        Resume,
        /// <summary>尝试重抽升级候选。</summary>
        Reroll,
        /// <summary>暂停时切换当前震屏偏好，棋局继续停在暂停页。</summary>
        ToggleScreenShake
    }

    /// <summary>暂停和三选一弹层各自绑定独立的节点，复用按钮命令、弹出动画与返回逻辑。</summary>
    internal sealed class EndlessRunModalPart : RevUIPart
    {
        /// <summary>由 HUD 选好的阶段标题或状态说明。</summary>
        [RevBind("title")] private Text _title;

        /// <summary>左侧选项，也会被 HUD 用作确认弹层的样式来源。</summary>
        [RevBind("choice0")] private Button _left;

        /// <summary>中间选项，也会被 HUD 用作返回确认的样式来源。</summary>
        [RevBind("choice1")] private Button _middle;

        /// <summary>右侧选项，也会被 HUD 用作结束确认的样式来源。</summary>
        [RevBind("choice2")] private Button _right;

        /// <summary>左侧按钮的运行时文案。</summary>
        [RevBind("choice0/label")] private Text _leftText;

        /// <summary>中间按钮的运行时文案。</summary>
        [RevBind("choice1/label")] private Text _middleText;

        /// <summary>右侧按钮的运行时文案。</summary>
        [RevBind("choice2/label")] private Text _rightText;

        /// <summary>共用底部辅助按钮，升级页用来换一批，暂停页用来切换屏幕抖动。</summary>
        [RevBind("reroll")] private GameObject _secondary;

        /// <summary>底部辅助按钮的文字，暂停时直接显示屏幕抖动的当前状态。</summary>
        [RevBind("reroll/label")] private Text _secondaryText;

        /// <summary>暂停专用的右位勾选滑块。升级页和旧版资源没有这个节点。</summary>
        private Transform _shakeOn;
        /// <summary>暂停专用的左位关闭滑块，和开启图互斥显示。</summary>
        private Transform _shakeOff;

        /// <summary>仅暂停页允许关闭按钮和框架返回键。</summary>
        [RevBind("modalClose")] private GameObject _close;

        /// <summary>由当前 HUD 持有的整屏点击面，与弹层一起显隐，位置和缩放独立于弹出动画。</summary>
        private GameObject _inputSurface;

        /// <summary>宿主本轮要求显示弹层。HUD 框架打开与实际业务显示分别维护。</summary>
        public bool IsVisible { get; private set; }

        /// <summary>最近一次同步通知宿主的玩家意图。</summary>
        public EndlessModalCommand RequestedCommand { get; private set; }

        /// <summary>装配时缓存可选的震屏图标，并为每套弹层建立独立的透明点击面。</summary>
        protected override void OnBindView()
        {
            RevGame.UI.ButtonFeedback.Attach(transform, "choice0", "choice1", "choice2", "reroll", "modalClose");
            _shakeOn = _secondary.transform.Find("on");
            _shakeOff = _secondary.transform.Find("off");
            _inputSurface = new GameObject(_shakeOn != null ? "pauseMenuInput" : "runModalInput",
                typeof(RectTransform), typeof(Image)) { layer = gameObject.layer };
            var image = _inputSurface.GetComponent<Image>();
            image.rectTransform.SetParent(transform.parent, false);
            GameMobileLayout.StretchToParent(image.rectTransform);
            GameMobileLayout.EnableRootCanvasInput(image);
            _inputSurface.SetActive(false);
        }

        /// <summary>框架打开宿主时也会激活子节点。没有业务内容时立即恢复隐藏。</summary>
        protected override void OnPartOpen()
        {
            _inputSurface.SetActive(IsVisible);
            gameObject.SetActive(IsVisible);
        }

        /// <summary>绘制 HUD 提交的阶段内容。暂停时在三键下方显示震屏状态，升级时按重抽资格显示辅助按钮。</summary>
        public void Present(string title, string left, string middle, string right, bool reroll, bool canResume, bool screenShake, bool result = false)
        {
            bool wasVisible = IsVisible;
            IsVisible = true;
            gameObject.SetActive(true);
            if (!wasVisible)
            {
                // 背景手牌与暂停键都在点击面下方，弹出的卡片和关闭按钮继续接收输入。
                _inputSurface.transform.SetAsLastSibling();
                transform.SetAsLastSibling();
                _inputSurface.SetActive(true);
                if (!result)
                {
                    RevUIAnim.PopIn((RectTransform)transform, .32f, null, this);
                }
            }

            // 先铺上内容并启用目标按钮，再开始各自的动画。空选项保持隐藏。
            _title.text = title;
            PresentChoice(_left, _leftText, left, 0, result);
            PresentChoice(_middle, _middleText, middle, 1, result);
            PresentChoice(_right, _rightText, right, 2, result);
            if (canResume)
            {
                SetScreenShakeLabel(screenShake);
            }
            else if (reroll)
            {
                _secondaryText.text = "换一批";
            }
            _secondary.SetActive(canResume || reroll);
            _close.SetActive(canResume);
            if (result && !wasVisible)
            {
                FrontMotion.Open(transform, "result", null);
            }
        }

        /// <summary>只在震屏状态变化时切换图标；没有滑块的旧版面板仍用文字指示状态。</summary>
        public void SetScreenShakeLabel(bool enabled)
        {
            if (_shakeOn != null && _shakeOff != null)
            {
                if (_shakeOn.gameObject.activeSelf != enabled)
                {
                    _shakeOn.gameObject.SetActive(enabled);
                    _shakeOff.gameObject.SetActive(!enabled);
                }
                return;
            }
            string label = enabled ? "屏幕抖动：开启" : "屏幕抖动：关闭";
            if (_secondaryText.text != label)
            {
                _secondaryText.text = label;
            }
        }

        /// <summary>一个选项只在有内容时参与显示和点击。动画间隔沿用原 HUD。</summary>
        private static void PresentChoice(Button button, Text label, string text, int index, bool result)
        {
            Transform target = button.transform;
            target.DOKill(false);
            if (text == null)
            {
                target.localScale = Vector3.one;
                button.gameObject.SetActive(false);
                return;
            }
            label.text = text;
            button.gameObject.SetActive(true);
            if (result)
            {
                // 战绩由整卡统一显露，保存回执变化只换文字。
                target.localScale = Vector3.one;
                return;
            }
            target.localScale = Vector3.zero;
            target.DOScale(1f, .3f).SetDelay(.08f + index * .07f).SetEase(Ease.OutBack).SetUpdate(true);
        }

        /// <summary>阶段变化时隐藏内容并还原动画，供同一 HUD 下一次展现其它业务。</summary>
        public void Hide()
        {
            _inputSurface.SetActive(false);
            if (IsVisible)
            {
                IsVisible = false;
                RevUIAnim.StopAllOf(this);
                transform.localScale = Vector3.one;
                ResetChoice(_left);
                ResetChoice(_middle);
                ResetChoice(_right);
            }
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        /// <summary>停止单个选项尚未结束的动画，下一次打开以完整尺寸开始。</summary>
        private static void ResetChoice(Button button)
        {
            Transform target = button.transform;
            target.DOKill(false);
            target.localScale = Vector3.one;
        }

        /// <summary>宿主退场、回池或重开时不会延续上一局的弹层。</summary>
        protected override void OnPartClose()
        {
            Hide();
        }

        /// <summary>暂停使用同一个继续入口。必须作出选择的弹层拦住返回，保留宿主和业务状态。</summary>
        protected override bool OnPartBack()
        {
            if (!IsVisible)
            {
                return false;
            }
            if (_close.activeSelf)
            {
                Send(EndlessModalCommand.Resume);
            }
            return true;
        }

        /// <summary>通知当前宿主处理意图，Part 自身不改变对局、存档或切场。</summary>
        private void Send(EndlessModalCommand command)
        {
            if (!IsVisible)
            {
                return;
            }
            RequestedCommand = command;
            NotifyHost();
        }

        /// <summary>转发玩家选择的左侧选项。</summary>
        [RevButtonClick("choice0")]
        private void ChooseLeft()
        {
            Send(EndlessModalCommand.Left);
        }

        /// <summary>转发玩家选择的中间选项。</summary>
        [RevButtonClick("choice1")]
        private void ChooseMiddle()
        {
            Send(EndlessModalCommand.Middle);
        }

        /// <summary>转发玩家选择的右侧选项。</summary>
        [RevButtonClick("choice2")]
        private void ChooseRight()
        {
            Send(EndlessModalCommand.Right);
        }

        /// <summary>转发暂停页关闭请求。</summary>
        [RevButtonClick("modalClose")]
        private void Resume()
        {
            Send(EndlessModalCommand.Resume);
        }

        /// <summary>转发底部辅助按钮意图。关闭按钮只在暂停页显示，可用它判断当前命令。</summary>
        [RevButtonClick("reroll")]
        private void ChooseSecondary()
        {
            if (_secondary.activeSelf)
            {
                Send(_close.activeSelf ? EndlessModalCommand.ToggleScreenShake : EndlessModalCommand.Reroll);
            }
        }
    }
}
