using System;
using System.Collections.Generic;
using System.Linq;
using RevGame.Pvp.Agent;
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
        // 当前列表滚动区域。
        private RectTransform _rows;
        // 搜索和刷新不改变勾选集合。
        private readonly List<string> _catalogNames = new List<string>();
        // 用户希望保存的模型。
        private readonly HashSet<string> _chosen = new HashSet<string>();
        // 格式探测只用于被测试的模型，避免覆盖同服务商其他模型。
        private readonly Dictionary<string, (string mode, bool plainAnalysis)> _formats = new Dictionary<string, (string, bool)>();
        // 明确编辑高级选项时，将连接默认格式应用于当前组。
        private bool _formatChanged;
        // 高级设置区域。
        private bool _advanced;
        // 防止一次误触删除密钥。
        private bool _confirm;
        // 当前布局页。
        private enum Page { Library, Providers, Connection, Models, Seats, SeatOptions }
        // 返回操作按当前页决定。
        private Page _page;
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

        /// <summary>对齐字段正文，关闭无关图标。</summary>
        private void Field(InputField field, string value, float x, float y, float w, float height = 84)
        {
            field.gameObject.SetActive(true);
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
            _page = page;
            _confirm = false;
            _pageTitle.text = $"<color=#FFF9DF>{first}</color><color=#FFD061>{last}</color>";
            Clear(_body);
            foreach (var field in new[] { _key, _model, _name, _url, _search })
            {
                field.gameObject.SetActive(false);
            }
            Place(_state.transform, 0, -319, 1000, 48);
            Notice("");
        }

        /// <summary>页面按钮按设计坐标放置。</summary>
        private Button ButtonAt(string name, string title, float x, float y, float w, UnityEngine.Events.UnityAction click, bool primary = false)
        {
            return ActionButton(_body, Face, name, title, x, y, w, 71, click, primary);
        }

        /// <summary>按稳定连接标识分组，保留现有授权的模型选择。</summary>
        private void Library()
        {
            BeginPage(Page.Library, "我的", "模型库");
            _draft = null;
            _formats.Clear();
            _formatChanged = false;
            Label(_body, Face, "已保存的服务商", -268, 310, 490, 35);
            ButtonAt("addProvider", "＋ 添加服务商", 381, 310, 280, Providers, true);
            ButtonAt("modelSeats", "黑白模型对战", 360, -440, 385, OpenSeats, true);
            var settings = Service.AgentSettings;
            Place(_state.transform, 0, -341, 950, 42);
            var groups = settings.Profiles.GroupBy(item => item.GroupId).ToList();
            if (groups.Count == 0)
            {
                Badge(_body, "DeepSeek", 0, 66, 180);
                ButtonAt("firstProvider", "添加第一个服务商", 0, -100, 400, Providers);
                return;
            }
            var rows = ListArea(_body, 0, -19, 1056, 540, groups.Count * 180);
            for (int i = 0; i < groups.Count; i++)
            {
                var entries = groups[i].ToList();
                var item = entries[0];
                var card = ActionButton(rows, Face, "provider" + i, "", 0, Row(rows, 86 + 180 * i), 1040, 154,
                    () => Manage(item)).transform;
                Badge(card, item.Kind, -438, 0, 122);
                Label(card, Face, item.Title, -231, 35, 250, 32);
                Label(card, Face, new Uri(item.url).Authority, 118, 35, 415, 23, false, Green);
                Label(card, Face, "管理  ›", 452, 0, 123, 26, true, Green);
                float left = -354;
                for (int j = 0; j < Mathf.Min(3, entries.Count); j++)
                {
                    var model = entries[j];
                    string caption = j == 2 && entries.Count > 3 ? "+" + (entries.Count - 2) : model.model;
                    float width = Mathf.Clamp(caption.Length * 13 + 38, 95, 228);
                    var tag = MenuNode(card, "tag", left + width / 2, -29, width, 49);
                    Plate(tag, model == settings.Active ? Green : Mint, Color.clear, 14).raycastTarget = false;
                    Label(tag, Face, caption, 0, 0, width - 14, 22, true, model == settings.Active ? Paper : Green);
                    left += width + 11;
                }
            }
            ButtonAt("defaultModel", "默认 · " + settings.Model, -40, -440, 350, DefaultModels);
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
            }
        }

        /// <summary>主推服务商单独占一行，其他入口两列排列。</summary>
        private void Providers()
        {
            BeginPage(Page.Providers, "添加", "服务商");
            Label(_body, Face, "选择连接方式", -260, 315, 500, 34);
            Label(_body, Face, "同一个连接可添加多个模型", 330, 315, 390, 24, true, Green);
            Provider("DeepSeek", "官方接口 · 填写密钥即可获取模型", "DeepSeek", "https://api.deepseek.com", 0, 178);
            Provider("本机网关", "使用本机登录", "Responses", AgentProfile.LocalGateway, -266, -15);
            Provider("中转站", "填写自定义 API 地址", "Chat", "", 266, -15);
            Provider("OpenAI", "官方接口", "Responses", "https://api.openai.com/v1", -266, -204);
            Provider("Claude", "官方接口", "Claude", "https://api.anthropic.com/v1", 266, -204);
        }

        /// <summary>新建的模型引用与供应商引用分离。</summary>
        private void Provider(string title, string detail, string protocol, string url, float x, float y)
        {
            float w = x == 0 ? 1042 : 510;
            var button = ActionButton(_body, Face, title, "", x, y, w, 160, () =>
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
            if (x == 0)
            {
                button.targetGraphic.color = Mint;
                ((AgentLibraryArt)button.targetGraphic).Edge = Green;
            }
            var node = button.transform;
            Badge(node, title, -w / 2 + 88, 0, 132);
            Label(node, Face, title, -w / 2 + 302, 24, 264, 34);
            Label(node, Face, detail, 61, -29, w - 218, 23, false, Green);
            Label(node, Face, "›", w / 2 - 34, 0, 38, 42, true, Green);
        }
        // 协议提示在识别到完整地址时同步更新。
        private Text _protocolLabel;
        // 选中数量独立于可见筛选结果。
        private Text _counter;

        /// <summary>从已有连接恢复多选状态，编辑副本不覆盖正式授权。</summary>
        private void Manage(AgentProfile item)
        {
            _draft = item.Copy();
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
            return (_draft.protocol == "Chat" ? "OpenAI 兼容" : _draft.protocol) + "    ›";
        }

        /// <summary>地址和密钥只在连接页填写一次。</summary>
        private void Connection()
        {
            BeginPage(Page.Connection, "编辑", "连接");
            Badge(_body, _draft.protocol == "DeepSeek" ? "DeepSeek" :
                _draft.Local ? "本机网关" : _draft.ValidAddress() ? _draft.Kind : "中转站", -466, 300, 112);
            Label(_body, Face, _draft.displayName, -102, 313, 590, 34);
            Label(_body, Face, "同一密钥可供多个模型使用", -102, 268, 590, 24, false, Green);
            Label(_body, Face, "显示名称", -390, 139, 224);
            Label(_body, Face, "接口地址", -390, 26, 224);
            Label(_body, Face, "API Key", -390, -87, 224);
            Label(_body, Face, "接口协议", -390, -200, 224);
            Field(_name, _draft.displayName, 116, 139, 780);
            Field(_url, _draft.url, 116, 26, 780);
            _url.readOnly = _draft.protocol == "DeepSeek";
            Field(_key, _draft.key, 116, -87, 780);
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
            _protocolLabel = protocol.GetComponentInChildren<Text>();
            protocol.interactable = !_url.readOnly && !AgentProfile.IsTCodex(_draft.url);
            ButtonAt("advanced", _advanced ? "收起设置" : "高级设置", 390, 300, 229, () =>
            {
                Snapshot();
                _advanced = !_advanced;
                Connection();
            });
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
            ButtonAt("fetch", "验证并获取模型", 365, -440, 388, VerifyConnection, true);
            ButtonAt("manual", "手动配置", _advanced ? 56 : -30, -440, _advanced ? 200 : 240, () =>
            {
                if (CheckConnection())
                {
                    Models();
                }
            });
            Notice(_advanced ? "" : _draft.Local ? "本机网关使用本机登录，密钥留空" : "密钥仅在本机加密保存");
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
            Badge(_body, _draft.Kind, -467, 298, 110);
            Label(_body, Face, _draft.Title, -83, 319, 622, 32);
            Label(_body, Face, new Uri(_draft.url).Authority, -83, 277, 622, 24, false, Green);
            ButtonAt("edit", "编辑连接", 380, 297, 250, Connection);
            Label(_body, Face, "可用模型", -365, 167, 294, 32);
            ButtonAt("add", "＋ 手动添加", 65, 167, 269, AddModel);
            ButtonAt("refresh", "刷新模型列表", 370, 167, 280, VerifyConnection);
            Field(_search, "", 0, 76, 1015, 66);
            if (_search.placeholder == null)
            {
                var prompt = Label(_search.transform, Face, "搜索模型名称或输入完整 ID", 0, 3, 920, 25, false, Green);
                _search.placeholder = prompt;
                _search.ForceLabelUpdate();
            }
            ButtonAt("saveModels", "保存所选模型", 369, -440, 385, () => Commit(false).Forget(), true);
            if (_existing)
            {
                ButtonAt("remove", "删除服务商", -210, -440, 218, () => Commit(true).Forget());
            }
            ButtonAt("probe", "测试连接", 25, -440, 218, TestSelected);
            _counter = Label(_body, Face, "", -407, -301, 218, 24, false, Green);
            Place(_state.transform, 106, -301, 777, 48);
            Notice("输入名称搜索，或输入完整模型 ID 后点手动添加");
            DrawModels();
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

        /// <summary>筛选只影响显示，已勾选但不在目录中的手填模型仍可保存。</summary>
        private void DrawModels()
        {
            if (_page != Page.Models)
            {
                return;
            }
            if (_rows != null)
            {
                _rows.gameObject.SetActive(false);
                Destroy(_rows.gameObject);
            }
            string query = _search.text.Trim();
            var names = _catalogNames.Where(name => name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var rows = ListArea(_body, 0, -118, 1020, 307, names.Count * 78);
            _rows = (RectTransform)rows.parent;
            _counter.text = $"已选 {_chosen.Count} 个";
            for (int i = 0; i < names.Count; i++)
            {
                string model = names[i];
                var item = ActionButton(rows, Face, "option" + i, "", 0, Row(rows, 37 + i * 78), 1000, 69, null);
                var label = Label(item.transform, Face, model, 38, 0, 898);
                var mark = Label(item.transform, Face, "", -456, 0, 52, 31, true, Green);
                var plate = (AgentLibraryArt)item.targetGraphic;
                void Paint()
                {
                    bool on = _chosen.Contains(model);
                    plate.Edge = Color.clear;
                    plate.color = on ? Mint : Paper;
                    plate.SetVerticesDirty();
                    mark.text = on ? "✓" : "□";
                    label.color = on ? Green : Ink;
                    _counter.text = $"已选 {_chosen.Count} 个";
                }
                Paint();
                item.onClick.AddListener(() =>
                {
                    StopProbe();
                    _confirm = false;
                    if (!_chosen.Remove(model))
                    {
                        _chosen.Add(model);
                        _draft.model = model;
                        Notice("可测试 " + model);
                    }
                    Paint();
                });
            }
        }

        /// <summary>同一连接的选项一次性提交，保留仍在使用的模型标识。</summary>
        private async RevTask Commit(bool remove)
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            if (remove && !_confirm)
            {
                _confirm = true;
                Notice("再次点击将删除此连接及其全部模型");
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
                foreach (var name in _catalogNames.Where(_chosen.Contains))
                {
                    var match = old.Find(p => p.GroupId == _draft.GroupId && p.model == name);
                    var item = _draft.Copy();
                    item.model = name;
                    item.id = match?.id ?? Guid.NewGuid().ToString("N");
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
            if (list.Count > 0 && !candidate.Select(list, active, out string reason))
            {
                Notice(reason);
                return;
            }
            StopProbe();
            var lifetime = CaptureLifetime();
            bool saved = await Service.SaveProfiles(candidate);
            if (lifetime.IsCurrent)
            {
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
