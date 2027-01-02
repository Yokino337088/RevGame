using System;
using RevGame.Core;
using RevGame.Flow;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>大厅首先打开的四选一入口。未选择模式前不创建Socket、不加载对局场景。</summary>
    [RevUIPanel("UI/Panel/Pvp/Menu", RevUILayer.Popup, ExclusiveGroup = "PvpMenu", Mask = RevUIMaskMode.None)]
    public sealed class PvpEntryPanel : RevUIPanel
    {
        /// <summary>只在本次对战菜单持有模型库与回放的额外资源。</summary>
        private FrontPanelWarmup _details;

        /// <summary>只在回放预制体已到达时用于装配休眠 Part。提前点击会清除标记。</summary>
        internal bool PreparingReplay { get; set; }

        /// <summary>面板随包持有的画境控件合图。</summary>
        [SerializeField] private Texture2D themeSheet;
        /// <summary>背景选择器与本面板同寿命，复用时只需收起窗口。</summary>
        private PvpThemePicker _themePicker;
        // 复用现有对战入口的按钮样式，文字跟随本机下局控制方案。
        private Text _duelControlsLabel;
        // 说明和确认框随本入口销毁，离场时撤销迟到的选择回调。
        private GameConfirmation _duelControlsDialog;

        /// <summary>先让框架按本次进度决定是否显示首次教学，再让可见控件入场。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            onDone?.Invoke();
            if (this != null && IsOpened)
            {
                FrontMotion.Open(transform, _tutorialChoice.activeSelf ? "dialog" : "page", null);
                _details?.Dispose();
                _details = new FrontPanelWarmup(this);
            }
        }

        /// <summary>退出时保留底图和边框，教学与常规菜单各自沿用进入时的动作。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            FrontMotion.Close(transform, _tutorialChoice.activeSelf ? "dialog" : "page", onDone);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>只允许从当前可见入口检查或切换主题。</summary>
        internal string ThemeControl(int command)
        {
            return _themePicker != null && _themePicker.Launcher.activeInHierarchy
                ? _themePicker.Inspect(command) : "背景入口未显示";
        }
#endif

        /// <summary>关闭菜单时收回背景选择浮层。</summary>
        protected override void OnClose()
        {
            _details?.Dispose();
            PreparingReplay = false;
            _details = null;
            _themePicker?.Close();
            _duelControlsDialog?.Dispose();
            _duelControlsDialog = null;
        }

        /// <summary>晴昼原画铺满视口，横牌和教学询问保留在等比安全框里。</summary>
        protected override void OnBindView()
        {
            RevGame.UI.ButtonFeedback.Attach(transform, "local", "computer", "lan", "server", "agentSettings", "duelReplays",
                "tutorialReplay", "back");
            FrontFrameTrace.Mark("pvpBind");
        }

        /// <summary>沿用框架隐藏容器。先装画境选择，再装教学与决斗控件；缓存重开只刷新选择。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            if (_tutorialChoice == null)
            {
                await RevTask.Yield();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
                if (themeSheet != null)
                {
                    _themePicker = new PvpThemePicker(transform, themeSheet);
                }
                FrontFrameTrace.Mark("pvpTheme");
                await RevTask.Yield();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
                BindMenu();
            }
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.Screen == GameScreen.Home && (flow.IsGameplayBlocked || !RevUI.IsOpen<HomePanel>()))
            {
                return false;
            }
            PaintDuelControls();
            ShowTutorialChoice(flow.Screen == GameScreen.Home && flow.ShouldPromptPvpTutorial);
            FrontFrameTrace.Mark("pvpReady");
            return true;
        }

        /// <summary>依照原节点顺序挂载交互，所有入口齐备后再统一处理安全区。</summary>
        private void BindMenu()
        {
            BindTutorialChoice();
            BindDuelControls();
            SetEntryTitle("server", PvpServerPanel.PageTitle, "在线匹配");
            SetEntryTitle("lan", "局域网联机", "同一 Wi-Fi");
            SetEntryTitle("computer", "本地人机", "离线练习");
            SetEntryTitle("local", "本地双人", "同一设备轮流下");
            GameMobileLayout.EnableFramedPanel(transform, new[]
            {
                "themeOverlay/" + GameMobileLayout.ViewportVeil, "screenBackground", "tutorialChoice/" + GameMobileLayout.ViewportVeil
            }, "westBorder");
        }

        /// <summary>复用奶白按钮的底板与圆角，隐藏副本中的返回箭头，文字在整块按钮内居中。</summary>
        private void BindDuelControls()
        {
            var template = transform.Find("back").GetComponent<Button>();
            Button selector = PvpTutorialControls.Button("duelControls", template, transform, "",
                .070f, .846f, .240f, .935f, OpenDuelControls);
            selector.transform.Find("westIcon")?.gameObject.SetActive(false);
            _duelControlsLabel = selector.GetComponentInChildren<Text>(true);
            _duelControlsLabel.alignment = TextAnchor.MiddleCenter;
            _duelControlsLabel.fontSize = _duelControlsLabel.resizeTextMaxSize = 32;
            PvpTutorialControls.SetRect(_duelControlsLabel.rectTransform, .06f, .12f, .94f, .94f);
            ButtonFeedback.Attach(selector);
            Array.Resize(ref _menuContent, _menuContent.Length + 1);
            _menuContent[_menuContent.Length - 1] = selector.gameObject;
        }

        /// <summary>玩家确认后才切换下局方案。两种方案都保留沉踢和挑羽的下压指令。</summary>
        private void OpenDuelControls()
        {
            if (_entering || _duelControlsDialog?.IsOpen == true)
            {
                return;
            }
            bool next = !PvpService.DuelTechniquePreference;
            const string commands = "下 + 普攻  沉踢（二段踢后）\n下 + 鸦袭  挑羽（近身或旋踢后）\n技巧模式可用 236J、214J、236236J、623K。";
            _duelControlsDialog = new GameConfirmation("决斗操作", commands,
                next ? "启用技巧" : "使用经典", "取消", () =>
                {
                    PvpService.SetDuelTechniquePreference(next);
                    PaintDuelControls();
                });
        }

        /// <summary>首次打开和确认选择后回读本机偏好。当前对局已经冻结的方案不受此处影响。</summary>
        private void PaintDuelControls()
        {
            _duelControlsLabel.text = PvpService.DuelTechniquePreference ? "决斗操作 · 技巧" : "决斗操作 · 经典";
        }

        /// <summary>为常规菜单说明各模式需要的连接和设备，首次教学询问仍沿用自己的文字。</summary>
        private void SetEntryTitle(string path, string title, string detail = null)
        {
            Text label = transform.Find(path).GetComponentInChildren<Text>(true);
            string tint = path == "server" ? "#D5F3DD" : "#527871";
            label.text = detail == null ? title : title + "\n<size=27><color=" + tint + ">" + detail + "</color></size>";
        }

        /// <summary>入口的转场接单锁，防止连点打开两个页面。</summary>
        private bool _entering;
        /// <summary>普通菜单的底板、文字和操作。教学询问出现时一起隐藏，避免两张卡和焦点重叠。</summary>
        private GameObject[] _menuContent;
        /// <summary>教学确认窗与入口面板同寿命。</summary>
        private GameObject _tutorialChoice;
        /// <summary>把 AI 助手设置操作交给 PvpAgentSettingsPanel.OpenSettings，复用对战界面的原有处理。</summary>
        [RevButtonClick("agentSettings")]
        private void AgentSettings()
        {
            PvpAgentSettingsPanel.OpenSettings();
        }

        /// <summary>把服务端操作交给 Enter，复用对战界面的原有处理。</summary>
        [RevButtonClick("server")]
        private void Server()
        {
            Enter("Server");
        }
        /// <summary>把局域网操作交给 Enter，复用对战界面的原有处理。</summary>
        [RevButtonClick("lan")]
        private void Lan()
        {
            Enter("Lan");
        }
        /// <summary>把电脑棋手操作交给 Enter，复用对战界面的原有处理。</summary>
        [RevButtonClick("computer")]
        private void Computer()
        {
            Enter("Computer");
        }
        /// <summary>通过既有转场锁进入已授权的模型赛。</summary>
        internal void StartModelMatch()
        {
            Enter("ModelMatch");
        }

        /// <summary>把本地操作交给 Enter，复用对战界面的原有处理。</summary>
        [RevButtonClick("local")]
        private void Local()
        {
            Enter("Local");
        }

        /// <summary>每次启用仅重置输入锁，教学显示等候首屏装配。</summary>
        protected override void OnOpen()
        {
            _entering = false;
        }

        /// <summary>装配首次教学询问卡及其透明输入面，登记随切换隐藏的普通菜单内容。</summary>
        private void BindTutorialChoice()
        {
            RectTransform choice = PvpTutorialControls.Rect("tutorialChoice", transform, 0, 0, 1, 1);
            _tutorialChoice = choice.gameObject;
            // 框外拦住射线，卡内按钮独立接收输入。先克隆完成，再随状态切换隐藏普通菜单。
            RectTransform input = PvpTutorialControls.Rect(GameMobileLayout.ViewportVeil, choice, 0, 0, 1, 1);
            GameMobileLayout.ClearInputSurface(input.gameObject.AddComponent<Image>());
            var plate = Instantiate(transform.Find("background").GetComponent<Image>(), choice, false);
            plate.enabled = true;
            PvpTutorialControls.SetRect(plate.rectTransform, .15f, .12f, .85f, .88f);
            // 教学卡比菜单宽，单独保护双线框的四角，防止插画和按钮外的底板被横向拉长。
            PvpPanelFrame.Fit(plate, 64);
            RectTransform popup = plate.rectTransform;
            var heading = Instantiate(transform.Find("heading").GetComponent<Text>(), popup, false);
            // 首次教学借用标题文字，普通菜单则使用独立标题切片。
            heading.enabled = true;
            heading.color = new Color32(18, 63, 61, 255);
            heading.fontSize = 43;
            PvpTutorialControls.SetRect(heading.rectTransform, .12f, .71f, .88f, .87f);
            heading.text = "开始九路围棋";
            var subtitle = Instantiate(transform.Find("subtitle").GetComponent<Text>(), popup, false);
            PvpTutorialControls.SetRect(subtitle.rectTransform, .19f, .59f, .81f, .72f);
            subtitle.text = "可以先跟鸦鸦练几手，也可以直接选对战方式。";
            Button local = transform.Find("local").GetComponent<Button>();
            Button computer = transform.Find("computer").GetComponent<Button>();
            Button back = transform.Find("back").GetComponent<Button>();
            PvpTutorialControls.Button("tutorialBeginner", computer, popup, "跟鸦鸦学", .25f, .43f, .75f, .56f, OpenTutorial, illustrated: true);
            PvpTutorialControls.Button("tutorialExpert", local, popup, "直接选对战方式", .25f, .28f, .75f, .41f, ChooseExpert, illustrated: true);
            PvpTutorialControls.Button("tutorialLater", back, popup, "返回大厅", .37f, .13f, .63f, .24f, Back);
            // 询问卡较窄，复用横牌时把单行文案限制在两侧插画之间。
            foreach (Text label in popup.GetComponentsInChildren<Text>(true))
            {
                if (label.transform.parent != popup)
                {
                    label.fontSize = label.resizeTextMaxSize = 27;
                    label.alignment = TextAnchor.MiddleCenter;
                    // 复制的横牌按教学弹窗宽度重新限定文字区域。
                    PvpTutorialControls.SetRect(label.rectTransform, .2f, .06f, .88f, .94f);
                }
            }
            _menuContent = new[]
            {
                transform.Find("titleTrim").gameObject, transform.Find("heading").gameObject,
                transform.Find("subtitle").gameObject,
                transform.Find("server").gameObject, transform.Find("lan").gameObject,
                computer.gameObject, local.gameObject, transform.Find("agentSettings").gameObject, back.gameObject,
                transform.Find("tutorialReplay").gameObject, transform.Find("duelReplays").gameObject
            };
            _tutorialChoice.SetActive(false);
        }

#if UNITY_EDITOR
        /// <summary>为离屏预览补上运行时生成的两个入口，只读取当前操作偏好。</summary>
        public void PreviewMenuControls()
        {
            BindTutorialChoice();
            BindDuelControls();
            PaintDuelControls();
            if (themeSheet != null)
            {
                _themePicker = new PvpThemePicker(transform, themeSheet);
            }
        }

        /// <summary>编辑器只装配离屏教学卡，不读取或写入首次教学进度。</summary>
        public void PreviewTutorialChoice()
        {
            BindTutorialChoice();
            ShowTutorialChoice(true);
        }
#endif

        /// <summary>在首次询问和常规模式菜单之间交割输入。</summary>
        private void ShowTutorialChoice(bool visible)
        {
            foreach (GameObject item in _menuContent)
            {
                item.SetActive(!visible);
            }
            _themePicker?.Launcher.SetActive(!visible);
            _tutorialChoice.SetActive(visible);
            if (visible)
            {
                _tutorialChoice.transform.SetAsLastSibling();
            }
        }

        /// <summary>从玩家对战菜单打开独立美术的本机回放库，关闭后回到当前菜单。</summary>
        [RevButtonClick("duelReplays")]
        private void OpenReplayLibrary()
        {
            DuelReplayLibraryPart.Open(this);
        }

        /// <summary>记录直接进入对战菜单的选择，之后仍可点围棋教学。</summary>
        private void ChooseExpert()
        {
            if (_entering)
            {
                return;
            }
            RevServices.GetRequired<GameFlow>().SkipPvpTutorial();
            FrontMotion.Reset(transform);
            ShowTutorialChoice(false);
            FrontMotion.Open(transform, "page", null);
        }

        /// <summary>将入口交给开场剧情，接单后关闭菜单。拒绝时保留原菜单供玩家重试。</summary>
        [RevButtonClick("tutorialReplay")]
        private void OpenTutorial()
        {
            if (_entering)
            {
                return;
            }
            var flow = RevServices.GetRequired<GameFlow>();
            _entering = flow.EnterPvpTutorial();
            if (_entering)
            {
                CloseSelf();
            }
            else
            {
                PvpNoticePanel.ShowMessage(flow.LastError);
            }
        }

        /// <summary>核对当前转场锁与首次询问，然后转发玩家选择的对战模式。</summary>
        private void Enter(string destination)
        {
            if (_entering || _tutorialChoice.activeSelf)
            {
                return;
            }
            FrontFrameTrace.Mark("destination");
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.Screen == GameScreen.Pvp)
            {
                RevUI.Get<PvpPanel>().ShowDestination(destination);
                return;
            }
            _entering = flow.EnterPvp(destination);
            if (_entering)
            {
                CloseSelf();
            }
            else
            {
                PvpNoticePanel.ShowMessage(flow.LastError);
            }
        }

        /// <summary>关闭选择或返回大厅，关闭本次询问时保留未来的教学选择。</summary>
        [RevButtonClick("back")]
        private void Back()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (flow.Screen == GameScreen.Pvp)
            {
                flow.ReturnHome();
            }
            CloseSelf();
        }
    }

}
