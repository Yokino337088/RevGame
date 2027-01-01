using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.View;
using Revolution;
using Revolution.Gal;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RevGame.UI
{
    /// <summary>RevGame 专用的 Gal 交互。使用默认面板的舞台与打字机，按主线习惯推进并交由流程返回大厅。</summary>
    internal sealed class GalStoryPlayback : MonoBehaviour, IPointerClickHandler
    {
        /// <summary>保存输入中音效，供剧情面板读取。</summary>
        private readonly StoryTypingSound _typingSound = new StoryTypingSound();
        /// <summary>保存面板，供剧情面板读取。</summary>
        private RevGalPanel _panel;
        /// <summary>保存视图，供剧情面板读取。</summary>
        private RevGalView _view;
        /// <summary>保存会话，供剧情面板读取。</summary>
        private RevGalSession _session;
        /// <summary>剧情面板处理返回大厅时调用的回调。</summary>
        private Action _returnHome;
        /// <summary>保存 observation，供剧情面板读取。</summary>
        private IDisposable _observation;
        /// <summary>保存推进，供剧情面板读取。</summary>
        private UnityEngine.UI.Button _advance;
        /// <summary>保存关闭，供剧情面板读取。</summary>
        private UnityEngine.UI.Button _close;
        /// <summary>负责显示推进标签的文字控件。</summary>
        private UnityEngine.UI.Text _advanceLabel;
        /// <summary>负责绘制背景的图像控件。</summary>
        private UnityEngine.UI.Image _background;
        /// <summary>负责绘制左侧的图像控件。</summary>
        private UnityEngine.UI.Image _left;
        /// <summary>负责绘制中心的图像控件。</summary>
        private UnityEngine.UI.Image _center;
        /// <summary>负责绘制右侧的图像控件。</summary>
        private UnityEngine.UI.Image _right;
        /// <summary>保存阶段，供剧情面板读取。</summary>
        private RevGalStage _stage;
        /// <summary>保存推进文字，供剧情面板读取。</summary>
        private string _advanceText;
        /// <summary>保存可见长度，供剧情面板读取。</summary>
        private int _visibleLength;
        /// <summary>保存上次点击帧，供剧情面板读取。</summary>
        private int _lastClickFrame = -1;
        /// <summary>跟踪剧情面板的输入中是否成立。</summary>
        private bool _typing;
        /// <summary>跟踪剧情面板的可见是否成立。</summary>
        private bool _visible;
        /// <summary>跟踪剧情面板的首次音效待处理是否成立。</summary>
        private bool _firstSoundPending;
        /// <summary>保存立绘 Lookahead 的键值映射，供剧情面板按键重复查询。</summary>
        private Dictionary<string, string> _portraitLookahead;
        // 前台和下一处已知差分最多各持一张图集。翻页后归还不再需要的租约。
        private readonly Dictionary<string, GameSpriteAtlasService.ScopedAtlasLease> _portraitAtlases = new Dictionary<string, GameSpriteAtlasService.ScopedAtlasLease>(StringComparer.Ordinal);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>负责显示说话者适用测试的文字控件。</summary>
        private UnityEngine.UI.Text _speakerForTest;
#endif

        /// <summary>供流程判断首幕图片是否已交给可绘制的 Image。</summary>
        public bool StageReady => _stage != null && HasRequiredSprite(_background, _stage.Background)
            && HasRequiredSprite(_left, _stage.Left) && HasRequiredSprite(_center, _stage.Center)
            && HasRequiredSprite(_right, _stage.Right);

        /// <summary>首声获得实际播放句柄后为 true，换句时清零。</summary>
        public bool SubtitleSoundStarted => _typingSound.Started;

        /// <summary>默认面板打开后接管两个业务按钮。首屏仍被遮挡时完成安全区布局，再开始播放。</summary>
        public static GalStoryPlayback Attach(RevGalPanel panel, Action returnHome, RevGalDefinition portraitPlan)
        {
            Transform view = panel.transform.Find("View");
            Transform story = view?.Find("Story");
            var advance = story?.Find("DialogueDock/Advance")?.GetComponent<UnityEngine.UI.Button>();
            var close = story?.Find("Header/Close")?.GetComponent<UnityEngine.UI.Button>();
            var label = advance?.GetComponentInChildren<UnityEngine.UI.Text>(true);
            if (advance == null || close == null || label == null)
            {
                throw new InvalidOperationException("Gal 面板缺少继续或返回所需的按钮绑定");
            }

            var playback = view.gameObject.AddComponent<GalStoryPlayback>();
            playback._panel = panel;
            playback._view = view.GetComponent<RevGalView>();
            playback._session = panel.Data;
            playback._returnHome = returnHome;
            playback._portraitLookahead = BuildPortraitLookahead(portraitPlan);
            playback._background = story.Find("Background").GetComponent<UnityEngine.UI.Image>();
            playback._background.preserveAspect = true;
            GameMobileLayout.SeparateViewportVeil(view);
            GameMobileLayout.SeparateViewportVeil(view.Find("Backlog"));
            GameMobileLayout.SeparateViewportVeil(view.Find("SettingsOverlay"), showBackground: false);
            GameMobileLayout.EnableSafePanel(panel.transform, "View/Story/Background",
                "View/" + GameMobileLayout.ViewportVeil, "View/Backlog/" + GameMobileLayout.ViewportVeil,
                "View/SettingsOverlay/" + GameMobileLayout.ViewportVeil);
            playback._left = story.Find("Left").GetComponent<UnityEngine.UI.Image>();
            playback._center = story.Find("Center").GetComponent<UnityEngine.UI.Image>();
            playback._right = story.Find("Right").GetComponent<UnityEngine.UI.Image>();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            playback._speakerForTest = story.Find("DialogueDock/Speaker")?.GetComponent<UnityEngine.UI.Text>();
#endif
            playback._advance = advance;
            playback._close = close;
            playback._advanceLabel = label;
            playback._advanceText = label.text;
            advance.onClick.RemoveAllListeners();
            advance.onClick.AddListener(playback.OnAdvance);
            close.onClick.RemoveAllListeners();
            close.onClick.AddListener(playback.OnClose);
            // 首幕预加载和遮挡淡出时暂停 View 的打字机，关闭遮挡后才开始播放字幕。
            playback._view.enabled = false;
            playback._observation = playback._session.Observe(playback.OnFrame);
            return playback;
        }

        /// <summary>由场景流程在关闭过场后调用。已经落屏的首句字符也在这时播放第一声。</summary>
        public void BeginVisiblePlayback()
        {
            _visible = true;
            // 遮挡退完才显示对话框，不给全幅背景或打字时钟叠加转场。
            Transform view = _panel.transform.Find("View");
            ButtonFeedback.AttachTree(view);
            FrontMotion.Enter(view.Find("Story/DialogueDock"), "talk");
            _firstSoundPending = _session.Frame.Kind == RevGalNodeKind.Line && _session.Options.CharactersPerSecond > 0;
            _view.enabled = true;
        }

        /// <summary>按钮消费自己的点击，其余区域由 View 接收。选择、设置和历史区域保持各自的交互。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && _session?.Frame.Kind == RevGalNodeKind.Line)
            {
                OnAdvance();
            }
        }

        /// <summary>收到推进后把操作转交 TryAdvance，由它统一推进剧情面板。</summary>
        private void OnAdvance()
        {
            TryAdvance(true);
        }

        /// <summary>继续按钮、整屏点击和 GM 都消费当前帧。只有玩家的继续按钮可以在结尾发起返回。</summary>
        private bool TryAdvance(bool allowReturn)
        {
            if (!CanReceiveInput() || _lastClickFrame == Time.frameCount)
            {
                return false;
            }
            var frame = _session.Frame;
            if (frame.Kind != RevGalNodeKind.Line && (!allowReturn || frame.Kind != RevGalNodeKind.End))
            {
                return false;
            }
            // 同一帧的第二次点击不能重复推进，对白和结束节点各自走允许的入口。
            _lastClickFrame = Time.frameCount;
            if (frame.Kind == RevGalNodeKind.End)
            {
                _returnHome();
                return true;
            }
            try
            {
                return _session.Advance(frame.Token);
            }
            catch (Exception error)
            {
                RevLog.Exception(error, "Gal 推进失败", "RevGame");
                return false;
            }
        }

        /// <summary>面板关闭时收尾本页持有的显示状态和监听。</summary>
        private void OnClose()
        {
            if (CanReceiveInput())
            {
                _returnHome();
            }
        }

        /// <summary>判断当前状态是否允许接收输入，为剧情面板提供操作许可。</summary>
        private bool CanReceiveInput()
        {
            return _visible && _panel != null && _panel.State == RevUIPanelState.Opened && !_panel.IsCovered
                && _session != null && !_session.IsDisposed && !_panel.SettingsOpen && !_panel.HistoryOpen;
        }

        /// <summary>框架先显示当前帧，宿主随后把结尾的继续按钮改为显式返回大厅。</summary>
        private void OnFrame(RevGalFrame frame)
        {
            _typingSound.Reset();
            _visibleLength = 0;
            _firstSoundPending = false;
            _stage = frame.Stage;
            UpdatePortraitAtlases(frame);
            bool ended = frame.Kind == RevGalNodeKind.End;
            _typing = frame.Kind == RevGalNodeKind.Line && !_panel.TextComplete;
            _advanceLabel.text = ended ? "返回大厅" : _advanceText;
            _advance.interactable = ended || frame.Kind == RevGalNodeKind.Line;
        }

        /// <summary>只看两句以内已确定的后继。遇到选择或信号让 Gal 按实际分支加载。</summary>
        private static Dictionary<string, string> BuildPortraitLookahead(RevGalDefinition definition)
        {
            if (definition == null)
            {
                return null;
            }
            // 先按稳定节点标识建立索引，再沿后续可读节点查下一张需要预热的立绘。
            var nodes = new Dictionary<string, RevGalNode>(StringComparer.Ordinal);
            foreach (var node in definition.Nodes)
            {
                nodes.Add(node.Id, node);
            }
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var node in nodes.Values)
            {
                var current = node;
                for (int depth = 0; depth < 2 && current.Kind == RevGalNodeKind.Line && !string.IsNullOrEmpty(current.Next); depth++)
                {
                    if (!nodes.TryGetValue(current.Next, out current) || current.Kind != RevGalNodeKind.Line)
                    {
                        break;
                    }
                    string next = YayaPortraitGroups.AtlasFor(current.Stage?.Left);
                    if (next != null)
                    {
                        result.Add(node.Id, next);
                        break;
                    }
                }
            }
            return result;
        }

        /// <summary>更新立绘图集。</summary>
        private void UpdatePortraitAtlases(RevGalFrame frame)
        {
            if (_portraitLookahead == null)
            {
                return;
            }
            string current = YayaPortraitGroups.AtlasFor(frame.Stage.Left);
            _portraitLookahead.TryGetValue(frame.Id, out string next);
            Hold(current);
            Hold(next);
            while (_portraitAtlases.Count > (current == null ? 0 : 1) + (next == null || next == current ? 0 : 1))
            {
                string stale = null;
                foreach (string name in _portraitAtlases.Keys)
                {
                    if (name != current && name != next)
                    {
                        stale = name;
                        break;
                    }
                }
                _portraitAtlases[stale].Dispose();
                _portraitAtlases.Remove(stale);
            }

            // 执行停留，处理本次剧情面板操作。
            void Hold(string name)
            {
                if (name != null && !_portraitAtlases.ContainsKey(name))
                {
                    _portraitAtlases.Add(name, RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas(name));
                }
            }
        }

        /// <summary>检查当前剧情面板是否包含必需精灵图。</summary>
        private static bool HasRequiredSprite(UnityEngine.UI.Image image, string path)
        {
            return string.IsNullOrEmpty(path) || (image != null && image.enabled && image.sprite != null);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>确认当前句已完整显示，图片与本节点一致，淡入也已完成。截图应等到这个状态。</summary>
        internal bool FrameReadyForTest => CanReceiveInput() && _panel.TextComplete && _stage != null
            && SpriteReady(_background, _stage.Background) && SpriteReady(_left, _stage.Left)
            && SpriteReady(_center, _stage.Center) && SpriteReady(_right, _stage.Right);

        /// <summary>剧情面板读取的可见说话者适用测试，由当前实例提供。</summary>
        internal string VisibleSpeakerForTest => _speakerForTest != null && _speakerForTest.isActiveAndEnabled ? _speakerForTest.text : "";
        /// <summary>剧情面板读取的背景精灵图适用测试，由当前实例提供。</summary>
        internal string BackgroundSpriteForTest => VisibleSpriteName(_background);
        /// <summary>剧情面板读取的左侧精灵图适用测试，由当前实例提供。</summary>
        internal string LeftSpriteForTest => VisibleSpriteName(_left);
        /// <summary>剧情面板读取的中心精灵图适用测试，由当前实例提供。</summary>
        internal string CenterSpriteForTest => VisibleSpriteName(_center);
        /// <summary>剧情面板读取的右侧精灵图适用测试，由当前实例提供。</summary>
        internal string RightSpriteForTest => VisibleSpriteName(_right);

        /// <summary>推进适用测试。</summary>
        internal bool AdvanceForTest(string expectedNode)
        {
            if (!string.IsNullOrEmpty(expectedNode) && _session?.Frame.Id != expectedNode)
            {
                return false;
            }
            return TryAdvance(false);
        }

        /// <summary>返回剧情面板的精灵图就绪结果。</summary>
        private static bool SpriteReady(UnityEngine.UI.Image image, string path)
        {
            string name = VisibleSpriteName(image);
            if (string.IsNullOrEmpty(path))
            {
                return name.Length == 0;
            }
            string expected = path.Substring(path.LastIndexOf('/') + 1);
            return name == expected && image.canvasRenderer.GetAlpha() >= .99f;
        }

        /// <summary>返回剧情面板的可见精灵图名称结果。</summary>
        private static string VisibleSpriteName(UnityEngine.UI.Image image)
        {
            if (image == null || !image.isActiveAndEnabled || image.sprite == null)
            {
                return "";
            }
            const string suffix = "(Clone)";
            string name = image.sprite.name;
            return name.EndsWith(suffix, StringComparison.Ordinal) ? name.Substring(0, name.Length - suffix.Length) : name;
        }
#endif

        /// <summary>更新当前剧情面板。</summary>
        private void Update()
        {
            if (!CanReceiveInput())
            {
                _typingSound.Stop();
                return;
            }
            if (!_typing && !_firstSoundPending)
            {
                return;
            }

            int visibleLength = _panel.VisibleDialogue.Length;
            if (visibleLength > _visibleLength)
            {
                _typingSound.OnTextWritten();
            }
            _firstSoundPending = false;
            _visibleLength = visibleLength;
            _typing = !_panel.TextComplete;
        }

        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable()
        {
            _typingSound.Stop();
        }

        /// <summary>对象销毁时释放组件持有的资源和回调。</summary>
        private void OnDestroy()
        {
            _observation?.Dispose();
            _typingSound.Reset();
            foreach (var atlas in _portraitAtlases.Values)
            {
                atlas.Dispose();
            }
            _portraitAtlases.Clear();
            if (_advance != null)
            {
                _advance.onClick.RemoveListener(OnAdvance);
            }
            if (_close != null)
            {
                _close.onClick.RemoveListener(OnClose);
            }
        }
    }
}
