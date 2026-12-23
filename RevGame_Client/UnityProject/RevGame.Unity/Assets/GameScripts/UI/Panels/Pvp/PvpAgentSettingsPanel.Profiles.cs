using System;
using System.Collections.Generic;
using System.Linq;
using RevGame.Pvp.Agent;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;
using Newtonsoft.Json.Linq;

namespace RevGame.Pvp
{
    /// <summary>复用已有底板和输入框，编辑副本直到玩家授权。</summary>
    public sealed partial class PvpAgentSettingsPanel
    {
        // 自定义页附加控件。
        private readonly List<GameObject> _extras = new List<GameObject>();
        // 待保存的配置。
        private AgentProfile _draft;
        // 自定义页面状态。
        private bool _custom;
        // 二次确认删除。
        private bool _confirm;
        // 操作反馈。
        private string _notice;
        // 地址输入。
        private InputField _url;
        // 主页入口。
        private GameObject _entry;
        // 首页浏览的配置只记录标识，点击使用时才切换。
        private string _selectedId;
        // 当前候选模型与应用按钮。
        private Text _savedModel;
        // 显示选中模型是否已经生效。
        private Text _useModel;
        // 配置切换。
        private Text _profiles;
        // 选择预设时隐藏表单，防止误提交原来的密钥。
        private bool _picking;
        // 已存配置和预设共用选择页。
        private readonly List<GameObject> _choices = new List<GameObject>();
        // 高级参数按需展开。
        private readonly List<GameObject> _advanced = new List<GameObject>();
        // 返回基础配置的按钮。
        private Text _toggle;
        // 表单顶部的供应商名称。
        private Text _provider;
        // 地址标签根据完整地址模式更新。
        private Text _urlLabel;
        // 协议、格式和请求上限。
        private Text _protocol, _format, _timeout;
        // 地址、鉴权与模型操作。
        private Text _address, _auth;
        // 自定义模型输入框的目录入口，手动输入时暂时隐藏。
        private GameObject _modelMenu;
        // 当前站点模型目录。
        private string[] _models;
        // 主动检测请求。
        private IGoAgentRequest _probe;
        // 目录请求。
        private UnityWebRequest _catalog;
        // TCodex 从本机独立目录获取可选模型。
        private TCodexRequest _localCatalog;
        // 本地免密提示。
        private Text _credentialLabel;
        // 编辑后废弃旧回执。
        private int _generation;
        // 已提交配置的所有者。
        private PvpService Service => RevServices.GetRequired<PvpService>();

        /// <summary>沿用原面板设计像素。</summary>
        private static void Place(Transform node, float x, float y, float width, float height)
        {
            var rect = (RectTransform)node;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        /// <summary>复用奶油白按钮，按实际宽度延展中段，保留两端圆角。</summary>
        private Text Control(string name, string title, float x, float y, float width, UnityEngine.Events.UnityAction click)
        {
            var button = Instantiate(transform.Find("back").GetComponent<Button>(), transform);
            button.name = name;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(click);
            button.transform.Find("westIcon")?.gameObject.SetActive(false);
            Place(button.transform, x, y, width, 76);
            button.gameObject.AddComponent<RevGame.UI.AgentButtonCaps>();
            var label = button.GetComponentInChildren<Text>();
            Place(label.transform, 0, 3, width - 26, 58);
            label.alignment = TextAnchor.MiddleCenter;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 16;
            label.resizeTextMaxSize = 28;
            label.supportRichText = false;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.text = title;
            _extras.Add(button.gameObject);
            return label;
        }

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

        /// <summary>主页使用完整原图，两个子页面按设计稿划分奶白主词与金黄尾词。</summary>
        private void ShowHeading(string prefix, string accent)
        {
            _homeTitle.SetActive(!_custom);
            _titleDecor.SetActive(_custom);
            _disclosure.gameObject.SetActive(!_custom);
            _pageTitle.gameObject.SetActive(_custom);
            if (_custom)
            {
                _pageTitle.text = $"<color=#FFF9DF>{prefix}</color><color=#FFD061>{accent}</color>";
            }
        }

        /// <summary>只在首次绑定时创建。</summary>
        private void BuildProfiles()
        {
            BuildHeading();
            Control("customModels", "自定义模型配置", 365, 266, 310, OpenPicker);
            _entry = _extras[0];
            _savedModel = Control("savedModel", "", -273, 266, 494, OpenModelList);
            _useModel = Control("useModel", "", 91, 266, 210, () => UseSaved().Forget());
            _extras.Clear();
            BuildSeatControls();
            Control("tcodex", "TCodex 本机网关 · 6202", 0, 280, 970,
                () => NewProfile("Responses", AgentProfile.LocalGateway));
            Control("relay", "中转站 / 自定义", -250, 165, 470, () => NewProfile("Chat", ""));
            Control("openAI", "OpenAI", 250, 165, 470, () => NewProfile("Responses", "https://api.openai.com/v1"));
            Control("anthropic", "Claude", -250, 52, 470, () => NewProfile("Claude", "https://api.anthropic.com/v1"));
            Control("local", "本地模型", 250, 52, 470, () => NewProfile("Chat", "http://127.0.0.1:11434/v1"));
            _profiles = Control("profiles", "", 0, -112, 970, EditSelected);
            _choices.AddRange(_extras);
            _extras.Clear();
            _protocol = Control("protocol", "", -333, 310, 346, ChangeProtocol);
            _format = Control("format", "", 21, 310, 342, () =>
            {
                _draft.mode = _draft.mode == "Tool" && _draft.protocol != "Claude" ? "JSON" :
                    _draft.mode == "Text" ? "Tool" : "Text";
                Edited();
            });
            _timeout = Control("timeout", "", 355, 310, 300, () =>
            {
                _draft.timeout = _draft.timeout == 15 ? 30 : _draft.timeout == 30 ? 60 : 15;
                Edited();
            });
            _address = Control("address", "", -275, 224, 460, () =>
            {
                _draft.exact = !_draft.exact;
                ResetDestination();
            });
            _auth = Control("auth", "", 220, 224, 480, () =>
            {
                _draft.bearer = !_draft.bearer;
                Edited();
            });
            _advanced.AddRange(_extras);
            _extras.Clear();
            _provider = Control("provider", "", 0, 288, 988, OpenPicker);
            _urlLabel = Caption("地址", 122);
            _credentialLabel = Caption("API Key", 22);
            Caption("模型名称", -78);
            Control("fetch", "获取模型", 358, -181, 296, () => Fetch().Forget());
            _modelMenu = Control("modelMenu", "▼", 151, -78, 710, OpenCatalog).transform.parent.gameObject;
            _modelMenu.GetComponent<Image>().color = Color.clear;
            var arrow = _modelMenu.GetComponentInChildren<Text>();
            arrow.alignment = TextAnchor.MiddleRight;
            Place(arrow.transform, 0, 3, 654, 58);
            _model.onEndEdit.AddListener(value => _modelMenu.SetActive(_custom && !_picking));
            _toggle = Control("advanced", "高级设置", -358, -181, 296, () => SetAdvanced(!_advanced[0].activeSelf));
            Control("probe", "测试连接", 0, -181, 360, () => Probe().Forget());
            _url = Instantiate(_model, transform);
            _url.name = "baseUrl";
            _url.characterLimit = 512;
            _extras.Add(_url.gameObject);
            _url.onValueChanged.AddListener(value =>
            {
                // 粘贴常见的完整中转接口时自动识别协议，基础地址则保留手动选择。
                string path = value.Trim().TrimEnd('/');
                if (path.EndsWith("/messages", StringComparison.Ordinal))
                {
                    _draft.protocol = "Claude";
                }
                else if (path.EndsWith("/responses", StringComparison.Ordinal))
                {
                    _draft.protocol = "Responses";
                }
                else if (path.EndsWith("/chat/completions", StringComparison.Ordinal))
                {
                    _draft.protocol = "Chat";
                }
                ResetDestination();
            });
            _model.onValueChanged.AddListener(value => Edited());
            _key.onValueChanged.AddListener(value => Edited());
            _disclosure.resizeTextForBestFit = true;
            _disclosure.resizeTextMinSize = 18;
            _state.resizeTextForBestFit = true;
            _state.resizeTextMinSize = 16;
            _state.resizeTextMaxSize = 28;
            _state.supportRichText = false;
            _state.horizontalOverflow = HorizontalWrapMode.Wrap;
            _state.verticalOverflow = VerticalWrapMode.Truncate;
            _disclosure.alignment = TextAnchor.MiddleCenter;
        }

        /// <summary>序号区分同名配置，当前授权不重复写入。</summary>
        private void RefreshSelection()
        {
            var settings = Service.AgentSettings;
            var list = settings.Profiles;
            int index = list.FindIndex(item => item.id == _selectedId);
            var browse = _savedModel.GetComponentInParent<Button>(true);
            var apply = _useModel.GetComponentInParent<Button>(true);
            browse.gameObject.SetActive(!_custom);
            apply.gameObject.SetActive(!_custom);
            browse.interactable = list.Count > 0 && !Service.AgentStorageBusy;
            apply.interactable = index >= 0 && _selectedId != settings.Active.id && !Service.AgentStorageBusy;
            _savedModel.text = index < 0 ? "尚无已保存模型" :
                $"{index + 1}/{list.Count}  {list[index].protocol} · {list[index].model}" + (_listOpen ? "  ▲" : "  ▼");
            _useModel.text = index < 0 ? "待配置" : _selectedId == settings.Active.id ? "使用中" : "使用此模型";
        }

        /// <summary>等待平台密文提交，失败时保留当前模型和编辑草稿。</summary>
        private async RevTask UseSaved()
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            _confirm = false;
            var lifetime = CaptureLifetime();
            var pending = Service.SelectSavedAgent(_selectedId);
            RefreshSelection();
            bool saved = await pending;
            if (lifetime.IsCurrent)
            {
                RefreshSelection();
                Notice(saved ? "当前使用 " + Service.AgentSettings.Active.protocol + " · " + Service.AgentSettings.Model : Service.AgentStatus);
            }
        }

        /// <summary>普通字段使用静态标题，避免与操作按钮混淆。</summary>
        private Text Caption(string title, float y)
        {
            var label = Instantiate(_keyLabel, transform);
            label.text = title;
            label.alignment = TextAnchor.MiddleLeft;
            Place(label.transform, -355, y, 284, 68);
            _extras.Add(label.gameObject);
            return label;
        }

        /// <summary>高级参数替换顶部预设条，字段和浏览器密码框保持原位。</summary>
        private void SetAdvanced(bool expanded)
        {
            foreach (var item in _advanced)
            {
                item.SetActive(expanded);
            }
            _toggle.text = expanded ? "收起设置" : "高级设置";
            _provider.transform.parent.gameObject.SetActive(_custom && !expanded && !_picking);
        }

        /// <summary>先选择预设，可直接编辑首页选中的已存模型。</summary>
        private void OpenPicker()
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            StopProbe();
            _picking = true;
            _custom = true;
            _confirm = false;
            SetAdvanced(false);
            foreach (var item in _extras)
            {
                item.SetActive(false);
            }
            foreach (var item in _choices)
            {
                item.SetActive(true);
            }
            _entry.SetActive(false);
            _seatEntry.SetActive(false);
            RefreshSelection();
            foreach (string name in new[] { "westRule", "modelLabel", "keyLabel", "enable", "disable", "model", "key" })
            {
                transform.Find(name).gameObject.SetActive(false);
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            RevGame_CloseAgentKey();
            _browserKeyOpen = false;
            WebGLInput.captureAllKeyboardInput = _previousKeyboardCapture;
#endif
            ShowHeading("选择", "服务商");
            var selected = SelectedCustom();
            _profiles.transform.parent.gameObject.SetActive(selected != null);
            _profiles.text = selected == null ? "" : "编辑已存配置  ·  " + selected.model + "  ·  " + new Uri(selected.url).Host + "  ›";
            Notice("使用第三方 API 请选择中转站，支持 OpenAI 和 Claude 接口");
        }

        /// <summary>按首页选择定位，当前为 DeepSeek 时取首个自定义配置。</summary>
        private AgentProfile SelectedCustom()
        {
            var list = Service.AgentSettings.Profiles;
            return list.Find(item => item.id == _selectedId && item.id != "deepseek") ??
                list.Find(item => item.id != "deepseek");
        }

        /// <summary>编辑已存模型时沿用原标识。</summary>
        private void EditSelected()
        {
            var profile = SelectedCustom();
            if (profile != null)
            {
                ShowProfile(profile);
            }
        }

        /// <summary>预设只提供协议和地址，绝不沿用其他服务商的密钥。</summary>
        private void NewProfile(string protocol, string url)
        {
            ShowProfile(new AgentProfile { id = Guid.NewGuid().ToString("N"), protocol = protocol,
                url = url, model = "", mode = AgentProfile.IsTCodex(url) ? "Text" : "Tool", timeout = 30 });
        }

        /// <summary>同步调整输入裁剪区。</summary>
        private void Field(InputField field, float y)
        {
            Place(field.transform, _custom ? 151 : 0, y, _custom ? 710 : 972, _custom ? 84 : 98);
            Place(field.textComponent.transform, _custom ? 0 : 50, 4, _custom ? 640 : 826, 70);
            field.transform.Find("westIcon")?.gameObject.SetActive(!_custom);
            field.textComponent.supportRichText = false;
            field.textComponent.fontSize = _custom ? 27 : 32;
        }

        /// <summary>切换页面时密钥与站点一起替换。</summary>
        private void ShowProfile(AgentProfile profile)
        {
            _picking = false;
            foreach (var item in _choices)
            {
                item.SetActive(false);
            }
            foreach (string name in new[] { "enable", "disable", "model", "key" })
            {
                transform.Find(name).gameObject.SetActive(true);
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!_browserKeyOpen)
            {
                OpenBrowserKey("");
            }
#endif
            _draft = profile.Copy();
            _custom = profile.id != "deepseek";
            _models = null;
            foreach (var item in _extras)
            {
                item.SetActive(_custom);
            }
            SetAdvanced(false);
            _seatMenu = false;
            foreach (var option in _seatControls)
            {
                option.SetActive(false);
            }
            _seatEntry.SetActive(!_custom);
            _entry.SetActive(!_custom);
            _selectedId = _custom ? profile.id : Service.AgentSettings.Active.id;
            RefreshSelection();
            foreach (string name in new[] { "westRule", "modelLabel", "keyLabel" })
            {
                transform.Find(name)?.gameObject.SetActive(!_custom);
            }
            ShowHeading("自定义模型", "配置");
            _disclosure.text = "云端调用消耗 API 额度，密钥在本机加密保存。";
            Place(_disclosure.transform, -151, 338, 738, 50);
            _disclosure.resizeTextMaxSize = 24;
            _disclosure.fontSize = 24;
            transform.Find("enable").GetComponentInChildren<Text>().text = _custom ? "保存并授权云端调用" : "保存并使用 DeepSeek";
            Field(_key, _custom ? 22 : 57);
            Field(_model, _custom ? -78 : -130);
            if (_custom)
            {
                Place(_model.textComponent.transform, -20, 4, 596, 70);
            }
            Field(_url, 122);
            _url.SetTextWithoutNotify(profile.url);
            _model.SetTextWithoutNotify(profile.model);
            PutKey(profile.key);
            transform.Find("disable").GetComponentInChildren<Text>().text = _custom ? "删除当前配置" : "关闭并清除全部";
            bool existing = Service.AgentSettings.Profiles.Exists(item => item.id == profile.id);
            transform.Find("disable").gameObject.SetActive(!_custom || existing);
            Place(transform.Find("enable"), _custom && !existing ? 0 : -134, -440, 456, 96);
            Edited();
            if (_custom)
            {
                Notice(AgentProfile.IsTCodex(profile.url) ? "使用本机 TCodex 登录，点击获取模型。测试会消耗额度。" : "测试连接会消耗 API 额度。保存后在本机加密存储。");
                return;
            }
            var active = Service.AgentSettings;
            Notice((active.Ready ? "使用中  " + active.Model : "尚未启用") +
                "    Token  输入 " + active.InputTokens + "（缓存 " + active.CachedTokens + "）输出 " + active.OutputTokens);
        }

        /// <summary>适配浏览器原生密码框。</summary>
        private void PutKey(string value)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            RevGame_SetAgentKey(value);
            _keyLayoutDirty = true;
#else
            _key.SetTextWithoutNotify(value);
#endif
        }

        /// <summary>编辑使未完成的检测失效。</summary>
        private void Edited()
        {
            StopProbe();
            _confirm = false;
            _notice = _custom ? "配置已修改，请重新测试连接" : null;
            _urlLabel.text = _draft.exact ? "完整地址" : "Base URL";
            string provider = _url.text == "https://api.openai.com/v1" ? "OpenAI" :
                _url.text == "https://api.anthropic.com/v1" ? "Claude" :
                Uri.TryCreate(_url.text, UriKind.Absolute, out var address) && address.IsLoopback ? "本地模型" : "中转站 / 自定义";
            bool localGateway = _custom && AgentProfile.IsTCodex(_url.text);
            _credentialLabel.text = localGateway ? "免密 · 本机登录" : "API Key";
            _key.interactable = !localGateway;
            if (localGateway)
            {
                provider = "TCodex · 6202";
                _draft.protocol = "Responses";
                _draft.mode = "Text";
            }
            _protocol.GetComponentInParent<Button>(true).interactable = !localGateway;
            _format.GetComponentInParent<Button>(true).interactable = !localGateway;
            _provider.text = provider + "    ·    更换预设  ›";
            _protocol.text = (_draft.protocol == "Chat" ? "OpenAI Chat" : _draft.protocol == "Responses" ? "OpenAI Responses" : "Claude Messages") + "  ›";
            _format.text = "输出  " + (_draft.mode == "Tool" ? "工具调用" : _draft.mode == "Text" ? "提示词" : "JSON") + "  ›";
            _address.text = _draft.exact ? "完整地址  ›" : "Base URL  ›";
            _auth.GetComponentInParent<Button>(true).interactable = _draft.protocol == "Claude";
            _auth.text = _draft.protocol == "Claude" && !_draft.bearer ? "API Key  ·  x-api-key" : "API Key  ·  Bearer";
            _timeout.text = "超时  " + _draft.timeout + " 秒  ›";
        }

        /// <summary>新端点必须重新输入密钥。</summary>
        private void ResetDestination()
        {
            Edited();
            PutKey("");
            _draft.key = "";
            _draft.plainAnalysis = false;
            _models = null;
            Notice(AgentProfile.IsTCodex(_url.text) ? "本机登录免密，点击获取模型" : "当前接口 " + _draft.protocol + " · 请填写密钥和模型名称，可在高级设置中更改接口");
        }

        /// <summary>切换官方默认地址，保留玩家填写的中转地址。</summary>
        private void ChangeProtocol()
        {
            _draft.protocol = _draft.protocol == "Chat" ? "Responses" : _draft.protocol == "Responses" ? "Claude" : "Chat";
            if ((_url.text == "https://api.openai.com/v1" && _draft.protocol == "Claude") || _url.text == "https://api.anthropic.com/v1")
            {
                _url.SetTextWithoutNotify(_draft.protocol == "Claude" ? "https://api.anthropic.com/v1" : "https://api.openai.com/v1");
            }
            _draft.mode = "Tool";
            _draft.plainAnalysis = false;
            _draft.bearer = false;
            ResetDestination();
        }

        /// <summary>显示脱敏操作结果。</summary>
        private void Notice(string message)
        {
            _notice = message;
            _state.text = message;
            RefreshView();
        }

        /// <summary>读取未提交的表单。</summary>
        private AgentProfile Snapshot()
        {
            var item = _draft.Copy();
            item.url = _url.text.Trim();
            item.model = _model.text.Trim();
#if UNITY_WEBGL && !UNITY_EDITOR
            item.key = ReadBrowserKey().Trim();
#else
            item.key = _key.text.Trim();
#endif
            if (AgentProfile.IsTCodex(item.url))
            {
                item.key = "";
            }
            return item;
        }

        /// <summary>使用独立候选列表，写入成功后才替换当前授权。</summary>
        private async RevTask Commit(bool remove)
        {
            if (Service.AgentStorageBusy)
            {
                return;
            }
            var item = Snapshot();
            var settings = Service.AgentSettings;
            var list = new List<AgentProfile>(settings.Profiles);
            int index = list.FindIndex(value => value.id == item.id);
            if (remove && _custom && index < 0)
            {
                Notice("当前配置尚未保存");
                return;
            }
            if (remove && !_confirm)
            {
                _confirm = true;
                Notice(_custom ? "再次点击删除，若正在使用将切换到首个剩余模型" : "再次点击将删除全部配置和密钥");
                return;
            }
            if (remove && !_custom)
            {
                list.Clear();
            }
            else if (remove)
            {
                list.RemoveAt(index);
            }
            else if (index < 0)
            {
                list.Add(item);
            }
            else
            {
                list[index] = item;
            }
            string id = remove ? (settings.Active.id == item.id ? list.FirstOrDefault()?.id : settings.Active.id) : item.id;
            var candidate = new PvpAgentSettings();
            if (list.Count > 0 && !candidate.Select(list, id, out string reason))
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
                    ShowProfile(candidate.Active);
                }
                Notice(Service.AgentStatus);
            }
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

        /// <summary>点击输入框读取当前端点，列表首项始终允许手动填写。</summary>
        private void OpenCatalog()
        {
            if (_catalog == null && _localCatalog == null && !Service.AgentStorageBusy)
            {
                Fetch().Forget();
            }
        }

        /// <summary>目录不可用时直接退回原生编辑，键盘收起后恢复下拉入口。</summary>
        private void EditModel(string message)
        {
            Notice(message);
            _modelMenu.SetActive(false);
            _model.Select();
            _model.ActivateInputField();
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
                EditModel("请先填写地址和密钥，也可以手动输入模型名称");
                return;
            }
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
                        _models = ModelNames(local.ReadContent(), "models", "slug");
                    }
                }
                else
                {
                    using (var request = UnityWebRequest.Get(AgentWire.Endpoint(profile, true)))
                    {
                        _catalog = request;
                        AgentWire.Authorize(request, profile);
                        request.timeout = 12;
                        request.SendWebRequest();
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
                            EditModel($"获取模型失败 HTTP {request.responseCode}，可手动输入");
                            return;
                        }
                        _models = ModelNames(request.downloadHandler.text, "data", "id");
                    }
                }
                if (_models.Length > 0)
                {
                    _models = new[] { "手动输入模型名称" }.Concat(_models).ToArray();
                    Notice($"获取成功，共 {_models.Length - 1} 个模型");
                    ShowList(true, _models.Length, 0);
                    return;
                }
                _models = null;
                EditModel("未发现模型，请手动填写");
            }
            catch (Exception)
            {
                if (generation == _generation)
                {
                    _catalog = null;
                    EditModel("无法读取目录，请手动填写模型名称");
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
                _draft.mode = profile.mode;
            }
            _draft.plainAnalysis = profile.plainAnalysis;
            Edited();
            Notice($"连接成功 · 落子和分析通过 · {profile.mode} · {Time.realtimeSinceStartup - start:F1} 秒 · 保存后生效");
        }
    }
}
