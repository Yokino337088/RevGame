// ============================================================
// HomePanel.cs —— 主界面入口。
// 界面不负责开战斗域，只向唯一的 GameFlow 提交「进入选关」请求。
// ============================================================
using System;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>大厅面板负责装配显示与按钮，业务状态从所属流程读取。</summary>
    [RevUIPanel(RevResPath.UI_Panel, RevUILayer.Normal)]
    public sealed partial class HomePanel : RevUIPanel
    {
        /// <summary>候选只归本次大厅。宿主退场后不允许后来者接管旧的隐藏对象。</summary>
        internal FrontPanelWarmup EntryWarmup => _menuWarmup;

        /// <summary>选阵页显示局内木牌与三枚主力棋子，打开前让底图和棋子的原图集都完成绑定。</summary>
        private static readonly string[] EndlessEntryAtlases = { "UIBattle", "UIMenus", "EndlessMenu", "PieceFrames" };
        /// <summary>围棋入口依赖的公共 UI 图集。</summary>
        private static readonly string[] PvpEntryAtlases = { "UIBattle", "UIMenus", "PvpMenu" };
        /// <summary>退出确认把正式表情 13 放左侧。右半边排一行提示，两枚按钮与提示同心。</summary>
        internal static readonly GameMessageBoxLayout QuitLayout = new GameMessageBoxLayout(
            panelSize: new Vector2(1140f, 514f), confirmPosition: new Vector2(372f, -131f),
            cancelPosition: new Vector2(38f, -131f),
            portrait: new GamePortraitReference { Atlas = "YayaExpressions", SpriteName = "YayaExpression_13" },
            portraitArea: new Rect(.025f, .06f, .34f, .88f),
            titleArea: new Rect(.37f, .525f, .62f, .20f), quit: true);
        /// <summary>无尽模式入口，保留原有文字节点以显示加载状态。</summary>
        [RevBind("btnEndless")] private Button _endlessEntry;
        /// <summary>九路对战入口，与无尽入口共用在途请求门禁。</summary>
        [RevBind("btnPvP")] private Button _pvpEntry;
        /// <summary>菜单请求代次。离开或重开大厅时作废，阻止跨界面落屏。</summary>
        private int _modeRequestVersion;
        /// <summary>正在加载的入口标题。非空表示本大厅已有一个模式菜单等待交付。</summary>
        private Text _loadingModeLabel;
        /// <summary>加载前的入口标题，交付、失败或离场时恢复。</summary>
        private string _loadingModeTitle;
        /// <summary>无法打开入口时的可关闭提示，随当前大厅退场销毁。</summary>
        private GameConfirmation _modeError;
        /// <summary>大厅本次退出请求，立绘加载中用同一票据防连点，离场时撤销。</summary>
        private GameConfirmation _quitPrompt;
        /// <summary>保持舞台与点击位置不变，标题先落位，入口按正式顺序依次显露。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            FrontMotion.Open(transform, "hall", onDone);
        }

        /// <summary>同时收回入口，关闭回执只交给本次面板生命周期。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            FrontMotion.Close(transform, "hall", onDone);
        }

        /// <summary>先安排公共入口，再由浏览器扩展复制底部按钮，最后把大厅放入安全区。</summary>
        protected override void OnBindView()
        {
            ButtonFeedback.Attach(transform, "btnPlay", "btnEndless", "btnPvP", "btnCottageStory", "btnMemories",
                "btnProjectOpenSource", "btnSettings", "btnQuit");
            // 浏览器要从原小屋按钮复制两份入口，复制后再分别生成各自的矢量图形。
            GameLobbyLayout.ConfigureContent(transform);
            BindCottageStoryEntry();
            SettingsInk.DressLobby(transform);
            GameMobileLayout.EnableSafePanel(transform);
        }

#if UNITY_EDITOR
        /// <summary>离屏预览可展示网页版最长底栏和两个未读点，不改正式存档或触发游戏流程。</summary>
        public void PreviewMenuArt(bool showExtras)
        {
            GameLobbyLayout.ConfigureContent(transform);
            if (showExtras)
            {
                _cottageStory = transform.Find("btnCottageStory").GetComponent<Button>();
                CreateBrowserStoryButton("btnReplayOpening", "回看序章", 1, null);
                CreateBrowserStoryButton("btnReplayTutorial", "重玩教学", 2, null);
                transform.Find("btnMemories/Unread").gameObject.SetActive(true);
                transform.Find("btnCottageStory/Unread").gameObject.SetActive(true);
            }
            SettingsInk.DressLobby(transform);
        }
#endif

        /// <summary>框架按按钮节点名自动接线，面板复用时不会叠加手动监听。</summary>
        [RevButtonClick("btnPlay")]
        private void OnPlay()
        {
            RevServices.GetRequired<GameFlow>().OpenLevels();
        }

        /// <summary>无尽入口等待圣坛图集和开局表就绪，再打开带棋阵预览的选阵页。</summary>
        [RevButtonClick("btnEndless")]
        private void OnEndless()
        {
            OpenLobbyModeAsync<RevGame.Endless.EndlessEntryPanel>(_endlessEntry, EndlessEntryAtlases, LoadEndlessFormationAsync).Forget();
        }

        /// <summary>读取正式开局表，选阵和之后的真实开局共用框架缓存。</summary>
        private static async RevTask LoadEndlessFormationAsync()
        {
            await RevDataTableManager.LoadAsync<EndlessFormationTable>();
        }

        /// <summary>标准围棋经过唯一流程入口进入专属场景，联网方式在模式面板中选择。</summary>
        [RevButtonClick("btnPvP")]
        private void OnPvP()
        {
            OpenLobbyModeAsync<RevGame.Pvp.PvpEntryPanel>(_pvpEntry, PvpEntryAtlases).Forget();
        }

        /// <summary>同一次大厅只预热一个模式菜单。图集及可选数据回来后重新核对大厅归属和遮挡。</summary>
        private async RevTask OpenLobbyModeAsync<TPanel>(Button entry, string[] atlases, Func<RevTask> loadData = null) where TPanel : RevUIPanel
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (_loadingModeLabel != null || _openingBook || _modeError?.IsOpen == true || !CanPresentModeEntry(flow))
            {
                return;
            }
            FrontFrameTrace.Mark(entry == _endlessEntry ? "endlessRequest" : "pvpRequest");
            int version = ++_modeRequestVersion;
            _loadingModeLabel = entry.GetComponentInChildren<Text>(true);
            _loadingModeTitle = _loadingModeLabel.text;
            _loadingModeLabel.text = "正在打开…";
            try
            {
                // 可选包必须先于入口图集、表格和面板加载。
                if (!await GameDownloads.RequireAsync(entry == _endlessEntry ? "Endless" : "Pvp") ||
                    version != _modeRequestVersion || !CanPresentModeEntry(flow))
                {
                    return;
                }
                // 图集像素交付后才创建菜单。玩家可能已去了选关或设置，旧请求此时直接收尾。
                using var prefab = FrontPanelWarmup.BeginPrefab<TPanel>();
                var service = RevServices.GetRequired<GameSpriteAtlasService>();
                if (entry == _endlessEntry)
                {
                    await service.PrepareEntryAtlasesAsync(atlases);
                }
                else if (!service.HasReadyAtlases(atlases, GameSpriteAtlasService.BindingVersion))
                {
                    await service.PreloadAsync(atlases);
                }
                FrontFrameTrace.Mark("modeAtlases");
                if (version != _modeRequestVersion || !CanPresentModeEntry(flow))
                {
                    return;
                }
                if (loadData != null)
                {
                    await loadData();
                    if (version != _modeRequestVersion || !CanPresentModeEntry(flow))
                    {
                        return;
                    }
                }
                var ticket = RevUI.OpenTracked<TPanel>(deferAssembly: true);
                _menuWarmup?.ClaimGrid(ticket);
                TPanel panel = await FrontPanelWarmup.OpenAsync<TPanel>(ticket);
                if (panel == null && version == _modeRequestVersion && CanPresentModeEntry(flow))
                {
                    throw new InvalidOperationException("入口面板未能打开");
                }
            }
            catch (Exception error)
            {
                if (version == _modeRequestVersion && CanPresentModeEntry(flow))
                {
                    RevLog.Warn(_loadingModeTitle + "入口打开失败：" + error.Message, "RevGame");
                    _modeError = new GameConfirmation("暂时无法打开" + _loadingModeTitle,
                        "请关闭提示，再点击入口重试。", null, "关闭", null);
                }
            }
            finally
            {
                if (version == _modeRequestVersion)
                {
                    RestoreModeLabel();
                }
            }
        }

        /// <summary>入口只归当前未被覆盖的大厅。迟到结果不得盖到其它玩家页面上。</summary>
        private bool CanPresentModeEntry(GameFlow flow)
        {
            return this != null && State == RevUIPanelState.Opened && !IsCovered
                && flow.Screen == GameScreen.Home && !flow.IsGameplayBlocked && _quitPrompt?.IsOpen != true
                && !RevUI.IsOpen<RevGame.Endless.EndlessEntryPanel>() && !RevUI.IsOpen<RevGame.Pvp.PvpEntryPanel>();
        }

        /// <summary>结束当前请求的等待文案并解锁两枚模式按钮。</summary>
        private void RestoreModeLabel()
        {
            if (_loadingModeLabel != null)
            {
                _loadingModeLabel.text = _loadingModeTitle;
            }
            _loadingModeLabel = null;
            _loadingModeTitle = null;
        }

        /// <summary>正式请求和编辑器预览共享告别文案。</summary>
        internal const string QuitTitle = "要退出游戏吗？";
        /// <summary>由鸦鸦告别，避免用指责性文案催促玩家。</summary>
        internal const string QuitMessage = "下次见，冒险家。鸦鸦会在小屋等你。";

        /// <summary>从大厅入口打开退出确认。只有确认且仍属于本次大厅才调用正式退出流程。</summary>
        [RevButtonClick("btnQuit")]
        private void OnQuit()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (_openingBook || _loadingModeLabel != null || _modeError?.IsOpen == true || !CanPresentModeEntry(flow))
            {
                return;
            }
            _quitPrompt = new GameConfirmation(QuitTitle, QuitMessage, "退出游戏", "留下来吧", () =>
            {
                if (this != null && IsOpened && flow.Screen == GameScreen.Home && !flow.IsTransitioning)
                {
                    GameFlow.RequestQuit();
                }
            }, layout: QuitLayout);
        }
        /// <summary>在设置回调中更新大厅相关状态。</summary>
        [RevButtonClick("btnSettings")]
        private void OnSettings() { RevServices.GetRequired<GameFlow>().OpenAudioSettings(); }
    }
}
