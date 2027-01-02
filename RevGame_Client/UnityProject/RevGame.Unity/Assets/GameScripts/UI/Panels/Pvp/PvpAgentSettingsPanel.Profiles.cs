using System;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine.EventSystems;
using RevGame.Pvp.Agent;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;
using Newtonsoft.Json.Linq;

using static RevGame.Pvp.AgentLibraryUI;

namespace RevGame.Pvp
{
    /// <summary>局外连接、模型目录和分席设置。</summary>
    public sealed partial class PvpAgentSettingsPanel
    {
        // 自定义页面共用的双色标题。
        private Text _pageTitle;
        // 原始标题图包含首页文字和左右金线星饰。
        private GameObject _homeTitle;
        // 裁剪出的装饰随自定义标题一起显示。
        private GameObject _titleDecor;

        /// <summary>从 1080 × 142 原图两端各取 210 像素，保持星饰与首页位置一致。</summary>
        private void BuildHeading()
        {
            var trim = transform.Find("agentTrim");
            var original = trim.Find("westHeading");
            _homeTitle = original.gameObject;
            var decor = MenuNode(trim, "modelTitleDecor");
            Place(decor, 0, 469, 1080, 142);
            _titleDecor = decor.gameObject;
            for (int side = -1; side <= 1; side += 2)
            {
                var clip = MenuNode(decor, side < 0 ? "leftStar" : "rightStar");
                Place(clip, side * 435, 0, 210, 142);
                clip.gameObject.AddComponent<RectMask2D>();
                var artwork = Instantiate(original, clip);
                Place(artwork, -side * 435, 0, 1080, 142);
                artwork.gameObject.SetActive(true);
            }

            // 独立标题避免说明文本的自动缩放改变字号。
            _pageTitle = transform.Find("heading").GetComponent<Text>();
            Place(_pageTitle.transform, 0, 456, 740, 120);
            _pageTitle.alignment = TextAnchor.MiddleCenter;
            _pageTitle.alignByGeometry = true;
            _pageTitle.resizeTextForBestFit = false;
            _pageTitle.fontSize = 58;
            _pageTitle.supportRichText = true;
            _pageTitle.color = Color.white;
            _pageTitle.raycastTarget = false;
            _pageTitle.gameObject.AddComponent<AgentHeadingOutline>();
            _pageTitle.enabled = true;
        }

        // 本次打开的服务商及其模型清单。
        private AgentProfile _draft;
        // 当前连接是否已经入库。
        private bool _existing;
        // 页面容器和保存提示。
        private RectTransform _body;
        // 字段与预制体输入控件分离，保留密码框的平台实现。
        private InputField _name, _url, _search;
        /// <summary>可视区域固定为 336 像素，每行 85 像素。最多五个相交行，首尾各预留一个。</summary>
        private const int ModelWindow = 7;
        /// <summary>本页的滚动组件。切页前先解除旧回调。</summary>
        private ScrollRect _modelScroll;
        /// <summary>一次装配并随本页回收的标尺滑块。</summary>
        private RectTransform _modelThumb;
        /// <summary>筛选结果复用引用，不复制凭据或改动已勾选集合。</summary>
        private readonly List<string> _matches = new List<string>();
        /// <summary>可见行的重新绑定入口，跨一行滚动只替换离屏的那个槽。</summary>
        private readonly Action<int>[] _bindRows = new Action<int>[ModelWindow];
        /// <summary>上次绘制的窗口首行，像素级滚动只需更新标尺。</summary>
        private int _firstModel = -1;
        // 搜索和刷新不改变勾选集合。
        private readonly List<string> _catalogNames = new List<string>();
        // 用户希望保存的模型。
        private readonly HashSet<string> _chosen = new HashSet<string>();
        // 格式探测只用于被测试的模型，避免覆盖同服务商其他模型。
        private readonly Dictionary<string, (string mode, bool plainAnalysis)> _formats = new Dictionary<string, (string, bool)>();
        // 明确编辑高级选项时，将连接默认格式应用于当前组。
        private bool _formatChanged;
        // 只有主动修改连接超时时才覆盖旧版模型的不同超时。
        private bool _timeoutChanged;
        // 高级设置区域。
        private bool _advanced;
        // 防止一次误触删除密钥。
        private bool _confirm;
        // 当前布局页。
        private enum Page { Library, Providers, Connection, Models, Seats, SeatOptions }
        // 返回操作按当前页决定。
        private Page _page;
        /// <summary>同页只替换内容和点击反馈。换页才展开正文，输入框与浏览器焦点保持原位。</summary>
        private bool _changingPage;
        // 当前操作状态。
        private string _notice;
        // 连接测试、模型目录和本机目录请求。
        private IGoAgentRequest _probe;
        private UnityWebRequest _catalog;
        private TCodexRequest _localCatalog;
        // 异步请求的版本。
        private int _generation;
        // 常驻服务。
        private PvpService Service => RevServices.GetRequired<PvpService>();
        // 使用项目中文字库。
        private Font Face => _keyLabel.font;

        /// <summary>引用预制体里的正式图集切片，按源稿画布原尺寸摆放。</summary>
        private Sprite Art(string name)
        {
            return transform.Find("libraryArt/" + name).GetComponent<Image>().sprite;
        }

        /// <summary>静态画稿不拦截输入，按钮仅用画稿边界作为点击区。</summary>
        private Image Slice(Transform parent, string key, float x, float y, string name = null,
            UnityEngine.Events.UnityAction click = null)
        {
            var sprite = Art(key);
            var node = MenuNode(parent, name ?? key, x, y, sprite.rect.width, sprite.rect.height);
            var image = node.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = click != null;
            if (click != null)
            {
                var button = node.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.onClick.AddListener(click);
            }
            return image;
        }

        /// <summary>图标直接使用审核稿同源的透明 PNG。</summary>
        private void Emblem(Transform parent, string kind, float x, float y, float scale)
        {
            string key = kind == "DeepSeek" ? "whale" : kind == "本机网关" ? "home" :
                kind == "OpenAI" ? "flower" : kind == "Claude" ? "sun" : "bridge";
            Slice(parent, key, x, y).transform.localScale = Vector3.one * scale;
        }

        /// <summary>装配标题与动态区域，隐藏旧版固定表单。</summary>
        private void BuildProfiles()
        {
            BuildHeading();
            _homeTitle.SetActive(false);
            _titleDecor.SetActive(true);
            _disclosure.gameObject.SetActive(false);
            foreach (string name in new[] { "westRule", "modelLabel", "keyLabel", "enable", "disable", "westActive" })
            {
                transform.Find(name).gameObject.SetActive(false);
            }
            _state.supportRichText = false;
            _state.resizeTextForBestFit = true;
            _state.resizeTextMinSize = 15;
            _state.resizeTextMaxSize = 23;
            _body = MenuNode(transform, "modelLibrary");
            _name = CloneField("displayName", 30);
            _url = CloneField("baseUrl", 512);
            _search = CloneField("modelSearch", 128);
            foreach (var field in new[] { _name, _url, _key, _search })
            {
                BindCaret(field);
            }
            _url.onValueChanged.AddListener(value =>
            {
                StopProbe();
                _key.SetTextWithoutNotify("");
#if UNITY_WEBGL && !UNITY_EDITOR
                RevGame_SetAgentKey("");
#endif
                _draft.key = "";
                _formats.Clear();
                _draft.exact = false;
                if (value.EndsWith("/messages", StringComparison.Ordinal))
                {
                    _draft.protocol = "Claude";
                }
                else if (value.EndsWith("/responses", StringComparison.Ordinal) || AgentProfile.IsTCodex(value))
                {
                    _draft.protocol = "Responses";
                }
                else if (value.EndsWith("/chat/completions", StringComparison.Ordinal))
                {
                    _draft.protocol = "Chat";
                }
                _protocolLabel.text = ProtocolText();
                Notice("地址已修改，请核对协议并重新填写密钥");
            });
            _search.onValueChanged.AddListener(value =>
            {
                if (_page == Page.Models)
                {
                    DrawModels();
                }
            });
            _key.onValueChanged.AddListener(value => StopProbe());
            _name.onValueChanged.AddListener(value => StopProbe());
        }

        /// <summary>输入框复用正式资源。</summary>
        private InputField CloneField(string name, int limit)
        {
            var field = Instantiate(_model, transform);
            field.name = name;
            field.characterLimit = limit;
            return field;
        }

        /// <summary>只在编辑期间让原生光标呼吸，选区、滚动和插入位置仍由输入框管理。</summary>
        internal static void BindCaret(InputField field)
        {
            var ink = new Color32(0, 107, 91, 255);
            field.customCaretColor = true;
            field.caretColor = ink;
            field.caretWidth = 4;
            field.caretBlinkRate = 0;
            Tween pulse = null;
            var select = new EventTrigger.Entry { eventID = EventTriggerType.Select };
            // 同一字段再次选中时从亮色开始，避免暂停游戏时光标也停止。
            select.callback.AddListener(_ =>
            {
                if (field.readOnly || !field.isActiveAndEnabled)
                {
                    return;
                }
                pulse?.Kill();
                field.caretColor = ink;
                pulse = DOTween.ToAlpha(() => field.caretColor, color => field.caretColor = color, .18f, .55f)
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true)
                    .SetLink(field.gameObject, LinkBehaviour.KillOnDisable);
            });
            field.gameObject.AddComponent<EventTrigger>().triggers.Add(select);
            // 失焦和提交都会结束编辑，切页禁用由 SetLink 兜底。
            field.onEndEdit.AddListener(_ =>
            {
                pulse?.Kill();
                pulse = null;
                field.caretColor = ink;
            });
        }

        /// <summary>让正文及光标显示在表单切片上方，只隐藏预制体中的旧图标。</summary>
        private void Field(InputField field, string value, float x, float y, float w, float height = 84)
        {
            field.gameObject.SetActive(true);
            field.GetComponent<Image>().color = Color.clear;
            field.transform.SetAsLastSibling();
            field.transform.Find("westIcon")?.gameObject.SetActive(false);
            Place(field.transform, x, y, w, height);
            Place(field.textComponent.transform, 0, 3, w - 70, height - 12);
            field.textComponent.supportRichText = false;
            field.textComponent.fontSize = 28;
            field.SetTextWithoutNotify(value);
        }

        /// <summary>切页前撤销旧回执和原生输入层。</summary>
        private void BeginPage(Page page, string first, string last)
        {
            StopProbe();
            HidePassword();
            _changingPage = _page != page;
            FrontMotion.Reset(_body);
            FrontMotion.Reset(_state.transform);
            _page = page;
            _state.alignment = TextAnchor.MiddleCenter;
            _confirm = false;
            _pageTitle.text = $"<color=#FFF9DF>{first}</color><color=#FFD061>{last}</color>";
            if (_modelScroll != null)
            {
                _modelScroll.onValueChanged.RemoveListener(ScrollModels);
                _modelScroll = null;
                _modelThumb = null;
                _matches.Clear();
                Array.Clear(_bindRows, 0, _bindRows.Length);
            }
            // 首屏服务商和模型行先在不可见的原容器里装配，避免每添加一个文字都注册一轮布局。
            if (page == Page.Library || page == Page.Models)
            {
                _body.gameObject.SetActive(false);
            }
            Clear(_body);
            int title = page == Page.Providers ? 1 : page == Page.Library ? 2 : page == Page.Models ? 3 : page == Page.Connection ? 5 : 0;
            _pageTitle.gameObject.SetActive(title == 0);
            _titleDecor.SetActive(title == 0);
            if (title != 0)
            {
                Slice(_body, "Title" + title, 0, 469);
            }
            var back = transform.Find("back").GetComponent<Image>();
            back.sprite = Art(page == Page.Providers ? "BackPlain" : "Back");
            Place(back.transform, page == Page.Providers ? -445 : -450, -442.5f, back.sprite.rect.width, 95);
            foreach (Transform child in back.transform)
            {
                child.gameObject.SetActive(false);
            }
            foreach (var field in new[] { _key, _model, _name, _url, _search })
            {
                field.gameObject.SetActive(false);
            }
            Place(_state.transform, 0, -319, 1000, 48);
            Notice("");
        }

        /// <summary>在新按钮与列表全部就绪后再绑定。首次模型库由宿主开场负责，筛选不重播列表。</summary>
        private void RevealPage()
        {
            _body.gameObject.SetActive(true);
            if (!_changingPage)
            {
                ButtonFeedback.AttachTree(_body);
                return;
            }
            _changingPage = false;
            string kind = _page == Page.SeatOptions ? "sheet" : _page == Page.Models ? "list" : "route";
            FrontMotion.Enter(_body, kind);
        }

        /// <summary>页面按钮按设计坐标放置。</summary>
        private Button ButtonAt(string name, string title, float x, float y, float w, UnityEngine.Events.UnityAction click, bool primary = false)
        {
            return ActionButton(_body, Face, name, title, x, y, w, 71, click, primary);
        }

        /// <summary>按稳定连接标识分组，保留现有授权的模型选择。</summary>
        private void Library()
        {
            // 返回列表时本页已经发布，沿用同步刷新，避免留下半页可点击的旧项。
            foreach (int completed in LibraryBatches())
            {
                continue;
            }
        }

        /// <summary>首屏先生成公共栏，再按服务商逐批建行。只在隐藏的初次装配阶段让帧。</summary>
        private IEnumerable<int> LibraryBatches()
        {
            BeginPage(Page.Library, "我的", "模型库");
            _draft = null;
            _formats.Clear();
            _formatChanged = false;
            Slice(_body, "LibraryHeading", -255, 310);
            Slice(_body, "Add", 381, 309, "addProvider", Providers);
            Slice(_body, "Battle", 363, -442.5f, "modelSeats", OpenSeats);
            var settings = Service.AgentSettings;
            Place(_state.transform, 0, -341, 950, 42);
            var groups = settings.Profiles.GroupBy(item => item.GroupId)
                .OrderBy(group => group.First().Kind == "DeepSeek" ? 0 : group.First().Local ? 2 : 1).ToList();
            if (groups.Count == 0)
            {
                Emblem(_body, "DeepSeek", 0, 66, 1.2f);
                ButtonAt("firstProvider", "添加第一个服务商", 0, -100, 400, Providers);
                RevealPage();
                yield break;
            }
            var active = settings.Active;
            var bar = Slice(_body, "ActiveBar", 0, 225, "activeModel", DefaultModels).transform;
            Label(bar, Face, "当前启用", -395, 0, 140, 26, true, Green);
            Label(bar, Face, active.model, -112, 0, 365, 33);
            Label(bar, Face, active.Title, 182, 0, 236, 25, false, Green);
            Label(bar, Face, "切换模型  ›", 411, 0, 160, 25, true, Green);
            var rows = ListArea(_body, 0, -70, 1056, 472, groups.Count * 158);
            yield return 0;
            double started = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < groups.Count; i++)
            {
                var entries = groups[i].ToList();
                if (entries.IndexOf(active) >= 3)
                {
                    entries.Remove(active);
                    entries.Insert(0, active);
                }
                var item = entries[0];
                var card = Slice(rows, "CompactCard", 0, Row(rows, 79 + 158 * i), "provider" + i, () => Manage(item)).transform;
                Emblem(card, item.Kind, -439, 3, .82f);
                Label(card, Face, item.Title, -229, 37, 256, 32);
                Label(card, Face, new Uri(item.url).Authority, 116, 37, 408, 24, false, new Color32(77,114,105,255));
                float left = -357;
                for (int j = 0; j < Mathf.Min(3, entries.Count); j++)
                {
                    var model = entries[j];
                    bool more = j == 2 && entries.Count > 3;
                    string caption = more ? "+" + (entries.Count - 2) : model.model;
                    bool selected = !more && model.id == active.id;
                    float width = selected ? 245 : Mathf.Clamp(caption.Length * 13 + 44, 95, 223);
                    var tag = MenuNode(card, "tag" + j, left + width / 2, -28, width, 49);
                    Graphic art = selected ? (Graphic)Slice(tag, "ActiveTag", 0, 0) :
                        Plate(tag, new Color32(225,242,232,255), Color.clear, 14);
                    art.raycastTarget = true;
                    var button = tag.gameObject.AddComponent<Button>();
                    button.targetGraphic = art;
                    button.onClick.AddListener(() =>
                    {
                        if (more)
                        {
                            DefaultModels();
                        }
                        else
                        {
                            UseDefault(model).Forget();
                        }
                    });
                    Label(tag, Face, caption, selected ? 14 : 0, 0, width - (selected ? 45 : 14), 22, true, selected ? Paper : Green);
                    left += width + 14;
                }
                // 大目录也不能独占一帧。单张卡片是不可拆分的绑定单位。
                if (i + 1 < groups.Count && ((i + 1) % 3 == 0 || Time.realtimeSinceStartupAsDouble - started >= .0015))
                {
                    yield return i + 1;
                    started = Time.realtimeSinceStartupAsDouble;
                }
            }
            RevealPage();
        }

        /// <summary>默认模型可跨供应商选取。</summary>
        private void DefaultModels()
        {
            _choosingSeat = false;
            BeginPage(Page.SeatOptions, "默认", "模型");
            SavedChoices(Service.AgentSettings.Active.id, item => UseDefault(item).Forget());
        }

        /// <summary>确认授权落盘后再返回首页。</summary>
        private async RevTask UseDefault(AgentProfile item)
        {
            var lifetime = CaptureLifetime();
            bool saved = await Service.SelectSavedAgent(item.id);
            if (lifetime.IsCurrent && saved)
            {
                Library();
                Notice("默认模型 · " + item.model);
            }
        }

        /// <summary>主推服务商单独占一行，其他入口两列排列。</summary>
        private void Providers()
        {
            BeginPage(Page.Providers, "添加", "服务商");
            Slice(_body, "PresetHeading", 0, 317);
            Provider("DeepSeek", "DeepSeek", "DeepSeek", "https://api.deepseek.com", 0, 175.5f);
            Provider("本机网关", "Local", "Responses", AgentProfile.LocalGateway, -266, -17.5f);
            Provider("中转站", "Relay", "Chat", "", 266, -17.5f);
            Provider("OpenAI", "OpenAI", "Responses", "https://api.openai.com/v1", -266, -205.5f);
            Provider("Claude", "Claude", "Claude", "https://api.anthropic.com/v1", 266, -205.5f);
            RevealPage();
        }

        /// <summary>卡片文字、插图、装饰和背景均来自同一份矢量源稿。</summary>
        private void Provider(string title, string key, string protocol, string url, float x, float y)
        {
            Slice(_body, key, x, y, title, () =>
            {
                _existing = false;
                _advanced = false;
                _chosen.Clear();
                _catalogNames.Clear();
                _draft = new AgentProfile { id = Guid.NewGuid().ToString("N"), providerId = Guid.NewGuid().ToString("N"),
                    displayName = title, url = url, model = "", protocol = protocol, mode = protocol == "Chat" ? "JSON" :
                    AgentProfile.IsTCodex(url) ? "Text" : "Tool" };
                Connection();
            });
        }

        // 协议提示在识别到完整地址时同步更新。
        private Text _protocolLabel;
        // 选中数量独立于可见筛选结果。
        private Text _counter;

        /// <summary>从已有连接恢复多选状态，编辑副本不覆盖正式授权。</summary>
        private void Manage(AgentProfile item)
        {
            _draft = item.Copy();
            _timeoutChanged = false;
            _draft.providerId = item.GroupId;
            _draft.displayName = item.Title;
            _existing = true;
            _advanced = false;
            _chosen.Clear();
            _catalogNames.Clear();
            foreach (var entry in Service.AgentSettings.Profiles.Where(entry => entry.GroupId == item.GroupId))
            {
                _catalogNames.Add(entry.model);
                _chosen.Add(entry.model);
            }
            Models();
        }

        /// <summary>显示请求协议，允许在自动识别后修正。</summary>
        private string ProtocolText()
        {
            return (_draft.protocol == "Chat" ? "OpenAI 兼容" : _draft.protocol);
        }

#if UNITY_EDITOR || UNITY_STANDALONE
        /// <summary>玩家主动点击时才读取剪贴板，用完整单行密钥替换旧值，避免截断后误提交。</summary>
        private void PasteKey()
        {
            string value = GUIUtility.systemCopyBuffer?.Trim();
            if (string.IsNullOrEmpty(value) || value.Length > _key.characterLimit ||
                value.Contains("\r") || value.Contains("\n") || value.Contains("\0"))
            {
                Notice("请复制完整的单行 API Key（最多 512 个字符）");
                return;
            }
            _key.text = value;
            Notice("已粘贴密钥，请验证并获取模型");
            _key.Select();
            _key.ActivateInputField();
        }
#endif

        /// <summary>地址和密钥只在连接页填写一次。</summary>
        private void Connection()
        {
            BeginPage(Page.Connection, "编辑", "连接");
            Emblem(_body, _draft.protocol == "DeepSeek" ? "DeepSeek" :
                _draft.Local ? "本机网关" : _draft.ValidAddress() ? _draft.Kind : "中转站", -465, 297, .8f);
            Label(_body, Face, _draft.displayName, _advanced ? -307 : -102, 313, _advanced ? 180 : 590, 34);
            if (!_advanced)
            {
                Label(_body, Face, "同一密钥可供多个模型使用", -102, 268, 590, 24, false, Green);
            }
            Slice(_body, "Fields", 0, -8.5f);
            Field(_name, _draft.displayName, 116, 139, 780);
            Field(_url, _draft.url, 116, 26, 780);
            _url.readOnly = _draft.protocol == "DeepSeek";
#if UNITY_EDITOR || UNITY_STANDALONE
            Field(_key, _draft.key, 56, -87, 660);
            ActionButton(_body, Face, "pasteKey", "粘贴", 438, -87, 110, 62, PasteKey);
#else
            Field(_key, _draft.key, 116, -87, 780);
#endif
#if UNITY_WEBGL && !UNITY_EDITOR
            OpenBrowserKey(_draft.key);
#endif
            var protocol = ButtonAt("protocol", ProtocolText(), 116, -200, 780, () =>
            {
                StopProbe();
                _formats.Clear();
                _draft.protocol = _draft.protocol == "Responses" ? "Claude" : _draft.protocol == "Claude" ? "Chat" : "Responses";
                _draft.bearer = false;
                _draft.plainAnalysis = false;
                _protocolLabel.text = ProtocolText();
            });
            ((AgentLibraryArt)protocol.targetGraphic).Edge = Color.clear;
            protocol.targetGraphic.color = Color.clear;
            _protocolLabel = protocol.GetComponentInChildren<Text>();
            _protocolLabel.alignment = TextAnchor.MiddleLeft;
            Place(_protocolLabel.transform, 0, 0, 704, 58);
            protocol.interactable = !_url.readOnly && !AgentProfile.IsTCodex(_draft.url);
            Transform advancedAction;
            if (!_advanced)
            {
                advancedAction = Slice(_body, "Advanced", 440, -298.5f, "advanced", RedrawAdvanced).transform;
                Place(_state.transform, -190, -302, 620, 53);
                _state.alignment = TextAnchor.MiddleLeft;
            }
            else
            {
                advancedAction = ButtonAt("advanced", "收起设置", 390, 300, 229, RedrawAdvanced).transform;
                if (_existing)
                {
                    ButtonAt("remove", "删除服务商", 136, 300, 225, () => Commit(true).Forget());
                }
                ButtonAt("probe", "测试连接", -100, 300, 200, () =>
                {
                    if (CheckConnection())
                    {
                        TestSelected();
                    }
                });
            }
            if (!_changingPage)
            {
                // 旧子节点到帧末才销毁，直接使用本次装配的按钮，避免对已隐藏的旧节点起动画。
                FrontMotion.Enter(advancedAction, "tabs");
            }
            // 只重建本页已有字段，保留输入值和浏览器密钥处理。
            void RedrawAdvanced()
            {
                Snapshot();
                _advanced = !_advanced;
                Connection();
            }
            if (_advanced)
            {
                Place(_state.transform, -156, -438, 199, 72);
                ButtonAt("format", _draft.mode, -377, -296, 229, () =>
                {
                    _formatChanged = true;
                    _formats.Clear();
                    _draft.mode = _draft.mode == "Tool" ? "JSON" : _draft.mode == "JSON" ? "Text" : "Tool";
                    RedrawConnection();
                }).interactable = !_url.readOnly && !AgentProfile.IsTCodex(_draft.url);
                ButtonAt("timeout", _draft.timeout + " 秒", -124, -296, 229, () =>
                {
                    _timeoutChanged = true;
                    _draft.timeout = _draft.timeout == 15 ? 30 : _draft.timeout == 30 ? 60 : 15;
                    RedrawConnection();
                });
                ButtonAt("exact", _draft.exact ? "完整地址" : "基础地址", 127, -296, 228, () =>
                {
                    _draft.exact = !_draft.exact;
                    RedrawConnection();
                }).interactable = !_url.readOnly;
                ButtonAt("auth", _draft.Local ? "本机登录" : _draft.protocol == "Claude" && !_draft.bearer ? "x-api-key" : "Bearer", 378, -296, 228, () =>
                {
                    _draft.bearer = !_draft.bearer;
                    RedrawConnection();
                }).interactable = _draft.protocol == "Claude";
            }
            Slice(_body, "Verify", 363, -442.5f, "fetch", VerifyConnection);
            ButtonAt("manual", "手动配置", 56, -440, 200, () =>
            {
                if (CheckConnection())
                {
                    Models();
                }
            });
            _body.Find("manual").gameObject.SetActive(_advanced);
            Notice(_advanced ? "" : _draft.Local ? "本机网关使用本机登录，密钥留空" : "密钥仅在本机加密保存");
            RevealPage();
        }

        /// <summary>读取表单前保留网页密码框的真实值。</summary>
        private AgentProfile Snapshot()
        {
            if (_page == Page.Connection)
            {
                _draft.displayName = _name.text.Trim();
                _draft.url = _url.text.Trim();
#if UNITY_WEBGL && !UNITY_EDITOR
                _draft.key = ReadBrowserKey().Trim();
#else
                _draft.key = _key.text.Trim();
#endif
                if (AgentProfile.IsTCodex(_draft.url))
                {
                    _draft.key = "";
                _formats.Clear();
                    _draft.protocol = "Responses";
                    _draft.mode = "Text";
                }
            }
            return _draft.Copy();
        }

        /// <summary>保留已填写信息后刷新高级选项。</summary>
        private void RedrawConnection()
        {
            Snapshot();
            Connection();
        }

        /// <summary>手动和在线添加使用同一地址边界。</summary>
        private bool CheckConnection()
        {
            var item = Snapshot();
            if (!item.ValidAddress() || item.displayName.Length == 0 || !item.Local && item.key.Length == 0)
            {
                Notice("请填写显示名称、有效接口地址和对应密钥");
                return false;
            }
            return true;
        }

        /// <summary>读取当前地址提供的模型目录。</summary>
        private void VerifyConnection()
        {
            if (CheckConnection())
            {
                Fetch().Forget();
            }
        }

        /// <summary>显示同一服务商的模型，切换编辑页保留已选模型。</summary>
        private void Models()
        {
            BeginPage(Page.Models, "配置", "服务商");
            Emblem(_body, _draft.Kind, -470, 301, .72f);
            Label(_body, Face, _draft.Title, -83, 319, 622, 32);
            Label(_body, Face, new Uri(_draft.url).Authority + new Uri(_draft.url).AbsolutePath.TrimEnd('/'), -83, 277, 622, 24, false, Green);
            Slice(_body, "Edit", 383, 300, "edit", Connection);
            Slice(_body, "Tools", 1, 191);
            Slice(_body, "Manual", 70, 166.5f, "add", AddModel);
            Slice(_body, "Refresh", 369, 166.5f, "refresh", VerifyConnection);
            Slice(_body, "Search", -1.5f, 76);
            Field(_search, "", 27, 76, 945, 66);
            if (_search.placeholder == null)
            {
                var prompt = Label(_search.transform, Face, "搜索模型名称或 ID", 0, 3, 920, 25, false, Green);
                _search.placeholder = prompt;
                _search.ForceLabelUpdate();
            }
            Slice(_body, "Save", 363, -442.5f, "saveModels", () => Commit(false).Forget());
            _counter = Label(_body, Face, "", 64, -438, 165, 28, true, Green);
            Place(_state.transform, 0, -329, 922, 40);
            Notice("所有服务商共用一个默认模型，选中立即生效");
            DrawModels();
            RevealPage();
        }

        /// <summary>搜索框也接收手动输入，避免增加第二个输入步骤。</summary>
        private void AddModel()
        {
            string model = _search.text.Trim();
            if (model.Length == 0)
            {
                Notice("请先输入模型 ID");
                _search.ActivateInputField();
                return;
            }
            if (!_catalogNames.Contains(model))
            {
                _catalogNames.Insert(0, model);
            }
            StopProbe();
            _chosen.Add(model);
            _draft.model = model;
            _search.SetTextWithoutNotify("");
            DrawModels();
        }

        /// <summary>每次只测试一个明确勾选的模型。</summary>
        private void TestSelected()
        {
            if (_chosen.Count == 0)
            {
                Notice("请先勾选要测试的模型");
                return;
            }
            if (!_chosen.Contains(_draft.model))
            {
                _draft.model = _catalogNames.First(_chosen.Contains);
            }
            Probe().Forget();
        }

        /// <summary>搜索时只更新匹配索引、内容高度和可见行，保留同一个裁切框、滚动条和点击监听。</summary>
        private void DrawModels()
        {
            if (_page != Page.Models)
            {
                return;
            }
            string query = _search.text.Trim();
            _matches.Clear();
            foreach (string name in _catalogNames)
            {
                if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _matches.Add(name);
                }
            }

            float total = Mathf.Max(336f, _matches.Count * 85f);
            if (_modelScroll == null)
            {
                var content = ListArea(_body, -14, -137, 998, 336, total);
                _modelScroll = content.parent.GetComponent<ScrollRect>();
                var track = MenuNode(_body, "scrollTrack", 502, -137, 8, 320);
                Plate(track, new Color32(228,234,215,255), Color.clear, 4).raycastTarget = false;
                _modelThumb = MenuNode(track, "thumb", 0, 0, 8, 320);
                Plate(_modelThumb, new Color32(119,183,165,255), Color.clear, 4).raycastTarget = false;
                _modelScroll.onValueChanged.AddListener(ScrollModels);
            }
            _modelScroll.StopMovement();
            _modelScroll.content.sizeDelta = new Vector2(998f, total);
            _modelScroll.content.anchoredPosition = Vector2.zero;
            _modelThumb.sizeDelta = new Vector2(8f, Mathf.Clamp(320f * 336 / total, 42, 320));
            _counter.text = $"已选 {_chosen.Count} 个";
            _firstModel = -1;
            ScrollModels(Vector2.up);
        }

        /// <summary>只在可见窗口跨行时重新绑定，滚动过程中不反复构建或扫描所有模型。</summary>
        private void ScrollModels(Vector2 value)
        {
            if (_modelScroll == null || _page != Page.Models)
            {
                return;
            }
            _modelThumb.anchoredPosition = new Vector2(0, (Mathf.Clamp01(value.y) - .5f) * (320 - _modelThumb.sizeDelta.y));
            RectTransform rows = _modelScroll.content;
            int first = Mathf.Clamp(Mathf.FloorToInt(rows.anchoredPosition.y / 85f) - 1, 0, Mathf.Max(0, _matches.Count - ModelWindow));
            if (first == _firstModel)
            {
                return;
            }
            int previous = _firstModel;
            _firstModel = first;
            for (int i = first; i < first + ModelWindow; i++)
            {
                int slot = i % ModelWindow;
                if (previous >= 0 && i >= previous && i < previous + ModelWindow)
                {
                    continue;
                }
                if (i < _matches.Count && _bindRows[slot] == null)
                {
                    _bindRows[slot] = CreateModelRow(rows, slot);
                }
                _bindRows[slot]?.Invoke(i);
            }
        }

        /// <summary>每个池槽只建一次。回调读取当前绑定，换项前取消上一项的按压与焦点。</summary>
        private Action<int> CreateModelRow(RectTransform rows, int slot)
        {
            string model = null;
            var image = Slice(rows, "Off", 0, 0, "option" + slot);
            image.raycastTarget = true;
            var item = image.gameObject.AddComponent<Button>();
            item.targetGraphic = image;
            var label = Label(item.transform, Face, "", -128, 0, 560);
            var radio = MenuNode(item.transform, "default", 330, 0, 308, 68);
            var hit = radio.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            var select = radio.gameObject.AddComponent<Button>();
            select.targetGraphic = hit;
            var mark = Slice(radio, "DefaultOff", -119, 0);
            var caption = Label(radio, Face, "默认选用该模型", 20, 0, 220, 25);
            ButtonFeedback.AttachFront(item);
            ButtonFeedback.AttachFront(select);

            // 默认模型按当前服务商和模型名共同判断。
            bool Current()
            {
                var settings = Service.AgentSettings;
                return settings.Ready && settings.Active.GroupId == _draft.GroupId && settings.Active.model == model;
            }

            // 重绑和勾选只重画受影响的一行。
            void Paint()
            {
                bool selected = _chosen.Contains(model);
                bool current = Current();
                image.sprite = Art(selected ? "On" : "Off");
                radio.gameObject.SetActive(selected);
                mark.sprite = Art(current ? "DefaultOn" : "DefaultOff");
                caption.color = current ? Green : new Color32(77,114,105,255);
            }

            select.onClick.AddListener(() =>
            {
                if (model != null && !Current())
                {
                    Commit(false, model).Forget();
                }
            });
            item.onClick.AddListener(() =>
            {
                if (model == null || Service.AgentStorageBusy || Current())
                {
                    Notice("请先选择其他默认模型");
                    return;
                }
                StopProbe();
                _confirm = false;
                if (!_chosen.Remove(model))
                {
                    _chosen.Add(model);
                    _draft.model = model;
                    Notice("可测试 " + model);
                }
                Paint();
                _counter.text = $"已选 {_chosen.Count} 个";
            });

            // 隐藏旧行会让 ButtonFeedback 取消尚未结束的指针，不能把松手交给新模型。
            return index =>
            {
                string next = index < _matches.Count ? _matches[index] : null;
                if (model != next)
                {
                    if (model != null)
                    {
                        item.gameObject.SetActive(false);
                    }
                    model = next;
                }
                if (model == null)
                {
                    item.gameObject.SetActive(false);
                    return;
                }
                item.name = "option" + index;
                label.text = model;
                image.rectTransform.anchoredPosition = new Vector2(0, Row(rows, 41 + index * 85));
                Paint();
                item.gameObject.SetActive(true);
            };
        }

        /// <summary>同一连接的选项一次性提交，保留仍在使用的模型标识。</summary>
        private async RevTask Commit(bool remove, string makeDefault = null)
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            if (remove && !_confirm)
            {
                _confirm = true;
                Notice("再次点击将删除此连接及其全部模型");
                FrontMotion.Enter(_state.transform, "dialog");
                return;
            }
            if (!remove && _chosen.Count == 0)
            {
                Notice("请至少选择一个模型");
                return;
            }
            var settings = Service.AgentSettings;
            var old = settings.Profiles;
            var list = old.FindAll(p => p.GroupId != _draft.GroupId);
            int index = old.FindIndex(p => p.GroupId == _draft.GroupId);
            if (index < 0)
            {
                index = list.Count;
            }
            if (!remove)
            {
                // 右侧单选只新增被指定的模型，左侧其余勾选仍是草稿，等待显式保存。
                var names = makeDefault == null ? _catalogNames.Where(_chosen.Contains) :
                    old.Where(entry => entry.GroupId == _draft.GroupId).Select(entry => entry.model).Concat(new[] { makeDefault });
                foreach (var name in names.Distinct())
                {
                    var match = old.Find(p => p.GroupId == _draft.GroupId && p.model == name);
                    var item = _draft.Copy();
                    item.model = name;
                    item.id = match?.id ?? Guid.NewGuid().ToString("N");
                    if (match != null && !_timeoutChanged)
                    {
                        item.timeout = match.timeout;
                    }
                    if (_formats.TryGetValue(name, out var tested))
                    {
                        item.mode = tested.mode;
                        item.plainAnalysis = tested.plainAnalysis;
                    }
                    else if (match != null && !_formatChanged && match.protocol == item.protocol && match.url == item.url)
                    {
                        item.mode = match.mode;
                        item.plainAnalysis = match.plainAnalysis;
                    }
                    list.Insert(index++, item);
                }
            }
            var candidate = new PvpAgentSettings();
            string active = list.Exists(item => item.id == settings.Active.id) ? settings.Active.id : list.FirstOrDefault()?.id;
            if (makeDefault != null)
            {
                active = list.First(item => item.GroupId == _draft.GroupId && item.model == makeDefault).id;
            }
            if (list.Count > 0 && !candidate.Select(list, active, out string reason))
            {
                Notice(reason);
                return;
            }
            StopProbe();
            var lifetime = CaptureLifetime();
            float offset = _modelScroll != null ? _modelScroll.verticalNormalizedPosition : 1;
            bool saved = await Service.SaveProfiles(candidate);
            if (lifetime.IsCurrent)
            {
                if (saved && makeDefault != null)
                {
                    _draft.providerId = Service.AgentSettings.Active.GroupId;
                    _existing = true;
                    DrawModels();
                    _modelScroll.verticalNormalizedPosition = offset;
                    ScrollModels(Vector2.up * offset);
                    Notice("已保存默认模型 · " + makeDefault);
                    return;
                }
                if (saved)
                {
                    Library();
                }
                Notice(Service.AgentStatus);
            }
        }

        /// <summary>向页面状态区写入反馈。</summary>
        private void Notice(string message)
        {
            _notice = message;
            _state.text = message;
        }

        /// <summary>离开或切换配置后取消网络操作。</summary>
        private void StopProbe()
        {
            _generation++;
            _probe?.Dispose();
            _probe = null;
            _localCatalog?.Dispose();
            _localCatalog = null;
            _catalog?.Abort();
            _catalog = null;
        }

        /// <summary>只读取合法模型名，忽略网关目录中的其他元数据。</summary>
        private static string[] ModelNames(string json, string collection, string field)
        {
            return JObject.Parse(json)[collection].Select(row => (string)row[field])
                .Where(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 128).Distinct().ToArray();
        }

        /// <summary>目录失败不阻断手动配置。</summary>
        private async RevTask Fetch()
        {
            StopProbe();
            int generation = _generation;
            var profile = Snapshot();
            if (!profile.ValidAddress() || (profile.key.Length == 0 && !profile.Local))
            {
                Notice("请先填写地址和密钥，也可以手动输入模型名称");
                return;
            }
            string[] models;
            Notice("正在读取模型列表…");
            try
            {
                if (AgentProfile.IsTCodex(profile.url))
                {
                    var local = new TCodexRequest();
                    _localCatalog = local;
                    while (generation == _generation && !local.IsDone)
                    {
                        await RevTask.Yield();
                    }
                    if (generation != _generation)
                    {
                        return;
                    }
                    _localCatalog = null;
                    using (local)
                    {
                        models = ModelNames(local.ReadContent(), "models", "slug");
                    }
                }
                else
                {
                    using (var request = UnityWebRequest.Get(AgentWire.Endpoint(profile, true)))
                    {
                        _catalog = request;
                        AgentWire.Authorize(request, profile);
                        request.timeout = 12;
                        _ = request.SendWebRequest();
                        while (generation == _generation && !request.isDone)
                        {
                            await RevTask.Yield();
                        }
                        if (generation != _generation)
                        {
                            return;
                        }
                        _catalog = null;
                        if (request.result != UnityWebRequest.Result.Success)
                        {
                            Notice($"获取模型失败 HTTP {request.responseCode}，可手动输入");
                            return;
                        }
                        models = ModelNames(request.downloadHandler.text, "data", "id");
                    }
                }
                if (models.Length == 0)
                {
                    Notice("未发现模型，可手动添加");
                    return;
                }
                var selected = _catalogNames.Where(_chosen.Contains).ToArray();
                _catalogNames.Clear();
                _catalogNames.AddRange(selected.Concat(models).Distinct());
                Models();
                Notice($"连接成功，已读取 {models.Length} 个模型");
            }
            catch (Exception)
            {
                if (generation == _generation)
                {
                    _catalog = null;
                    Notice("无法读取目录，请手动配置模型");
                }
            }
        }

        /// <summary>仅在玩家主动测试时尝试降级，实战使用保存的格式。</summary>
        private async RevTask Probe()
        {
            StopProbe();
            int generation = _generation;
            var profile = Snapshot();
            var settings = new PvpAgentSettings();
            if (!settings.Select(new List<AgentProfile> { profile }, profile.id, out string reason))
            {
                Notice("连接测试失败 · " + reason);
                return;
            }
            // 大厅尚未加载对局表，测试棋盘可独立使用六目半贴目。
            var core = new GoCore(Service.Config?.komiHalfPoints ?? 13);
            core.TryPlay(GoSide.Black, 4, 4, out _);
            core.TryPlay(GoSide.White, 4, 2, out _);
            var position = GoAgentPosition.Create(core, GoSide.Black);
            var analysis = GoAgentPosition.Create(core, GoSide.Black, analysis: true);
            float start = Time.realtimeSinceStartup;
            // 先找到可用的落子协议，再单独检测分析。分析失败不重复付费请求落子。
            for (int step = 0; step < 2; step++)
            {
                bool checkingMove = step == 0;
                string stage = checkingMove ? "落子" : "局面分析";
                string[] formats = checkingMove ? new[] { profile.mode, "Tool", "JSON", "Text" } :
                    profile.protocol == "Claude" || profile.mode == "Text" ? new[] { "Text" } : new[] { "JSON", "Text" };
                bool passed = false;
                foreach (string mode in AgentProfile.IsTCodex(profile.url) ? new[] { "Text" } : formats.Distinct())
                {
                    if (mode == "JSON" && profile.protocol == "Claude")
                    {
                        continue;
                    }
                    if (checkingMove)
                    {
                        profile.mode = mode;
                    }
                    else
                    {
                        profile.plainAnalysis = mode == "Text";
                    }
                    Notice($"正在测试连接 · {stage} · {mode}");
                    long status = 0;
                    try
                    {
                        _probe = checkingMove ? DeepSeekGoRequest.Start(settings, position) : DeepSeekGoRequest.StartAnalysis(settings, analysis);
                        while (generation == _generation && !_probe.IsDone)
                        {
                            await RevTask.Yield();
                        }
                        if (generation != _generation)
                        {
                            return;
                        }
                        string reply = _probe.ReadContent();
                        if (checkingMove ? !position.TryReadAction(reply, out _) : !GoPositionAnalysis.TryRead(reply, analysis, out _))
                        {
                            throw new GoAgentRequestException("响应未通过棋局校验");
                        }
                        passed = true;
                        break;
                    }
                    catch (Exception error)
                    {
                        status = (_probe as IGoAgentMetrics)?.HttpStatus ?? 0;
                        string detail = error is GoAgentRequestException ? error.Message : "请检查地址和跨域权限";
                        string code = status > 0 && !detail.StartsWith("HTTP ", StringComparison.Ordinal) ? $"HTTP {status} · " : "";
                        reason = status == 200 ? $"连接成功，{stage}校验失败 · {detail}" :
                            $"连接测试失败 · {stage} · {code}{detail}";
                    }
                    finally
                    {
                        if (generation == _generation)
                        {
                            _probe?.Dispose();
                            _probe = null;
                        }
                    }
                    if (status != 400 && status != 422 && status != 200)
                    {
                        break;
                    }
                }
                if (!passed)
                {
                    Notice(checkingMove ? reason : "落子通过 · " + reason);
                    return;
                }
            }
            _formats[profile.model] = (profile.mode, profile.plainAnalysis);
            Notice($"连接成功 · 落子和分析通过 · {profile.mode} · {Time.realtimeSinceStartup - start:F1} 秒 · 保存后生效");
        }
    }
}
