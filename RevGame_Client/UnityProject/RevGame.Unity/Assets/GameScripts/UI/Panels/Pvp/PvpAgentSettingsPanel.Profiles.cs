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
        // 协议、格式和请求上限。
        private Text _protocol, _format, _timeout;
        // 地址、鉴权与模型操作。
        private Text _address, _auth, _fetch;
        // 当前站点模型目录。
        private string[] _models;
        // 主动检测请求。
        private IGoAgentRequest _probe;
        // 目录请求。
        private UnityWebRequest _catalog;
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

        /// <summary>只在首次绑定时创建。</summary>
        private void BuildProfiles()
        {
            Control("customModels", "自定义模型配置", 365, 266, 310, () => Cycle(true));
            _entry = _extras[0];
            _savedModel = Control("savedModel", "", -273, 266, 494, BrowseSaved);
            _useModel = Control("useModel", "", 91, 266, 210, () => UseSaved().Forget());
            _extras.Clear();
            _profiles = Control("profiles", "", -211, 310, 590, () => Cycle(false));
            Control("newProfile", "＋ 新配置", 310, 310, 390, NewProfile);
            _protocol = Control("protocol", "", -333, 228, 346, ChangeProtocol);
            _format = Control("format", "", 21, 228, 342, () =>
            {
                _draft.mode = _draft.mode == "Tool" && _draft.protocol != "Claude" ? "JSON" :
                    _draft.mode == "Text" ? "Tool" : "Text";
                Edited();
            });
            _timeout = Control("timeout", "", 355, 228, 300, () =>
            {
                _draft.timeout = _draft.timeout == 15 ? 30 : _draft.timeout == 30 ? 60 : 15;
                Edited();
            });
            _address = Control("address", "", -360, 135, 292, () =>
            {
                _draft.exact = !_draft.exact;
                ResetDestination();
            });
            _auth = Control("auth", "", -360, 40, 292, () =>
            {
                _draft.bearer = !_draft.bearer;
                Edited();
            });
            _fetch = Control("fetch", "模型名称 · 获取", -360, -55, 292, FetchOrNext);
            Control("probe", "测试连接 · 会消耗额度", 0, -162, 548, () => Probe().Forget());
            _url = Instantiate(_model, transform);
            _url.name = "baseUrl";
            _url.characterLimit = 512;
            _extras.Add(_url.gameObject);
            _url.onValueChanged.AddListener(value => ResetDestination());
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

        /// <summary>浏览全部已存模型，独立于下方 DeepSeek 表单。</summary>
        private void BrowseSaved()
        {
            var list = Service.AgentSettings.Profiles;
            if (Service.AgentStorageBusy || list.Count == 0)
            {
                return;
            }
            int index = (list.FindIndex(item => item.id == _selectedId) + 1) % list.Count;
            _selectedId = list[index].id;
            _confirm = false;
            RefreshSelection();
            Notice("当前使用 " + Service.AgentSettings.Active.protocol + " · " + Service.AgentSettings.Model +
                "    已选站点 " + new Uri(list[index].url).Host);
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
            browse.interactable = list.Count > 1 && !Service.AgentStorageBusy;
            apply.interactable = index >= 0 && _selectedId != settings.Active.id && !Service.AgentStorageBusy;
            _savedModel.text = index < 0 ? "尚无已保存模型" :
                $"{index + 1}/{list.Count}  {list[index].protocol} · {list[index].model}" + (list.Count > 1 ? "  ›" : "");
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

        /// <summary>默认使用通用 Chat 协议。</summary>
        private void NewProfile()
        {
            ShowProfile(new AgentProfile { id = Guid.NewGuid().ToString("N"), protocol = "Chat",
                url = "https://api.openai.com/v1", model = "", timeout = 30 });
        }

        /// <summary>浏览保存的模型，保存后生效。</summary>
        private void Cycle(bool open)
        {
            var settings = Service.AgentSettings;
            var list = settings.Profiles.FindAll(item => item.id != "deepseek");
            if (list.Count == 0)
            {
                NewProfile();
                return;
            }
            int index = open ? Math.Max(0, list.IndexOf(settings.Active)) :
                (list.FindIndex(item => item.id == _draft.id) + 1) % list.Count;
            ShowProfile(list[index]);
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
            _draft = profile.Copy();
            _custom = profile.id != "deepseek";
            // 原页面的装饰由独立层输出，避免自定义标题与鲸鱼标题重叠。
            transform.Find("agentTrim/westHeading")?.gameObject.SetActive(!_custom);
            _models = null;
            _fetch.text = "模型名称 · 获取";
            foreach (var item in _extras)
            {
                item.SetActive(_custom);
            }
            _entry.SetActive(!_custom);
            _selectedId = Service.AgentSettings.Active.id;
            RefreshSelection();
            foreach (string name in new[] { "westRule", "modelLabel", "keyLabel", "agentTrim" })
            {
                transform.Find(name)?.gameObject.SetActive(!_custom);
            }
            transform.Find("heading")?.gameObject.SetActive(false);
            _disclosure.text = _custom ? "自定义模型配置" : "点击模型名浏览已存配置。云端调用消耗 API 额度，密钥在本机加密保存。";
            Place(_disclosure.transform, 0, _custom ? 458 : 335, 1050, _custom ? 100 : 50);
            _disclosure.resizeTextMaxSize = _custom ? 54 : 24;
            _disclosure.fontSize = _custom ? 54 : 24;
            transform.Find("enable").GetComponentInChildren<Text>().text = _custom ? "保存并授权云端调用" : "保存并使用 DeepSeek";
            Field(_key, _custom ? 40 : 57);
            Field(_model, _custom ? -55 : -130);
            Field(_url, 135);
            _url.SetTextWithoutNotify(profile.url);
            _model.SetTextWithoutNotify(profile.model);
            PutKey(profile.key);
            transform.Find("disable").GetComponentInChildren<Text>().text = _custom ? "删除当前配置" : "关闭并清除全部";
            int number = Service.AgentSettings.Profiles.FindAll(item => item.id != "deepseek").FindIndex(item => item.id == profile.id) + 1;
            _profiles.text = number > 0 ? $"切换配置 {number}  ·  {profile.model}  ›" : "选择已存配置  ›";
            Edited();
            var active = Service.AgentSettings;
            Notice((active.Ready ? "使用中  " + active.Model : "尚未启用") +
                "    Token  输入 " + active.InputTokens + "  输出 " + active.OutputTokens);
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
            _notice = null;
            _protocol.text = (_draft.protocol == "Chat" ? "OpenAI Chat" : _draft.protocol == "Responses" ? "OpenAI Responses" : "Claude Messages") + "  ›";
            _format.text = "输出  " + (_draft.mode == "Tool" ? "工具调用" : _draft.mode == "Text" ? "提示词" : "JSON") + "  ›";
            _address.text = _draft.exact ? "完整地址  ›" : "Base URL  ›";
            _auth.GetComponentInParent<Button>().interactable = _draft.protocol == "Claude";
            _auth.text = _draft.protocol == "Claude" && !_draft.bearer ? "API Key  ·  x-api-key" : "API Key  ·  Bearer";
            _timeout.text = "超时  " + _draft.timeout + " 秒  ›";
        }

        /// <summary>新端点必须重新输入密钥。</summary>
        private void ResetDestination()
        {
            Edited();
            PutKey("");
            _draft.key = "";
            _models = null;
            _fetch.text = "模型名称 · 获取";
            Notice("地址已变更，请重新填写 API Key 和模型名称");
        }

        /// <summary>切换官方默认地址，保留玩家填写的中转地址。</summary>
        private void ChangeProtocol()
        {
            _draft.protocol = _draft.protocol == "Chat" ? "Responses" : _draft.protocol == "Responses" ? "Claude" : "Chat";
            if (_url.text == "https://api.openai.com/v1" || _url.text == "https://api.anthropic.com/v1")
            {
                _url.SetTextWithoutNotify(_draft.protocol == "Claude" ? "https://api.anthropic.com/v1" : "https://api.openai.com/v1");
            }
            _draft.mode = "Tool";
            _draft.bearer = false;
            ResetDestination();
        }

        /// <summary>显示脱敏操作结果。</summary>
        private void Notice(string message)
        {
            _notice = message;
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
            _catalog?.Abort();
            _catalog = null;
        }

        /// <summary>首次获取目录，后续按顺序浏览，也可直接输入。</summary>
        private void FetchOrNext()
        {
            if (_models == null)
            {
                Fetch().Forget();
                return;
            }
            int index = (Array.IndexOf(_models, _model.text) + 1) % _models.Length;
            _model.text = _models[index];
            _fetch.text = $"下一款 {index + 1}/{_models.Length}";
        }

        /// <summary>目录失败不阻断手动配置。</summary>
        private async RevTask Fetch()
        {
            StopProbe();
            int generation = _generation;
            var profile = Snapshot();
            if (!profile.ValidAddress() || (profile.key.Length == 0 && !profile.Local))
            {
                Notice("请填写有效地址与 API Key");
                return;
            }
            Notice("正在读取模型列表…");
            try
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
                        Notice("无法获取模型，请检查授权或手动填写模型名称");
                        return;
                    }
                    _models = JObject.Parse(request.downloadHandler.text)["data"].Select(row => (string)row["id"])
                        .Where(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 128).Distinct().ToArray();
                    if (_models.Length > 0)
                    {
                        FetchOrNext();
                        Notice("已读取模型，可点击切换或直接编辑");
                        return;
                    }
                    _models = null;
                    Notice("未发现模型，请手动填写");
                }
            }
            catch (Exception)
            {
                if (generation == _generation)
                {
                    _catalog = null;
                    Notice("无法读取目录，请手动填写模型名称");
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
                Notice(reason);
                return;
            }
            var core = new GoCore(Service.Config.komiHalfPoints);
            var position = GoAgentPosition.Create(core, GoSide.Black);
            var analysis = GoAgentPosition.Create(core, GoSide.Black, analysis: true);
            float start = Time.realtimeSinceStartup;
            foreach (string mode in new[] { profile.mode, "Tool", "JSON", "Text" }.Distinct())
            {
                if (mode == "JSON" && profile.protocol == "Claude")
                {
                    continue;
                }
                profile.mode = mode;
                Notice("检测落子与分析 · " + mode);
                try
                {
                    for (int step = 0; step < 2; step++)
                    {
                        _probe = step == 0 ? DeepSeekGoRequest.Start(settings, position) : DeepSeekGoRequest.StartAnalysis(settings, analysis);
                        while (generation == _generation && !_probe.IsDone)
                        {
                            await RevTask.Yield();
                        }
                        if (generation != _generation)
                        {
                            return;
                        }
                        string reply = _probe.ReadContent();
                        if (step == 0 ? !position.TryReadAction(reply, out _) : !GoPositionAnalysis.TryRead(reply, analysis, out _))
                        {
                            throw new GoAgentRequestException("响应未通过棋局校验");
                        }
                        _probe.Dispose();
                        _probe = null;
                    }
                    _draft.mode = mode;
                    Edited();
                    Notice($"落子与分析通过 · {mode} · {Time.realtimeSinceStartup - start:F1} 秒 · 保存后生效");
                    return;
                }
                catch (Exception error)
                {
                    long status = (_probe as IGoAgentMetrics)?.HttpStatus ?? 0;
                    _probe?.Dispose();
                    _probe = null;
                    reason = error is GoAgentRequestException ? error.Message : "连接失败，请检查地址和跨域权限";
                    if (status != 400 && status != 422 && status != 200)
                    {
                        break;
                    }
                }
            }
            Notice(reason);
        }
    }
}
