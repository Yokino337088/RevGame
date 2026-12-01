// ============================================================
// RevTaWindow.cs —— 编辑器里的 Shader 烘焙工具
//
// 【为什么】常用设置一屏可见。先确认 Pass 和预览，再选择文件落盘。
// 【共用】所有 GPU 绘制和导入规则来自 RevTaRender，RevCLI 与 MCP 同样适用。
// ============================================================
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Revolution.Editor
{
    /// <summary>为 Shader 或材质提供单帧预览、循环图集烘焙和同 Pass GPU 计时。</summary>
    public sealed class RevTaWindow : EditorWindow
    {
        /// <summary>Unity 菜单和自动化打开窗口使用同一路径。</summary>
        internal const string MenuPath = "Revolution.Tools/技术美术/Shader 烘焙";

        /// <summary>选中类型在域重载和窗口重新布局之间保留。</summary>
        [SerializeField] private bool _useShader;

        /// <summary>用户选择的工程材质或 Shader 资产。</summary>
        [SerializeField] private Object _selected;

        /// <summary>上次指定的工程内输出路径，域重载后仍可继续。</summary>
        [SerializeField] private RevTaBakeInput _settings = new RevTaBakeInput();

        /// <summary>当前输入类型的 Unity 对象选择器。</summary>
        private ObjectField _source;

        /// <summary>根据材质实际 Pass 重新生成的下拉框。</summary>
        private DropdownField _pass;

        /// <summary>预览帮助、结果文本和错误提示的同一块区域。</summary>
        private HelpBox _status;

        /// <summary>预览图框上当前画面的尺寸和内容信息。</summary>
        private Label _caption;

        /// <summary>承载预览图和透明棋盘格的绘制区域。</summary>
        private IMGUIContainer _image;

        /// <summary>由工具创建的预览纹理，刷新、关闭或重载时销毁。</summary>
        private Texture2D _preview;

        /// <summary>仅有四像素的纹理，会重复绘制为透明底的棋盘格。</summary>
        private Texture2D _checker;

        /// <summary>仅在本窗口提交 GPU 计时时持有，结束即解除 Editor update。</summary>
        private RevTaProfile _profile;

        /// <summary>当前图集设置适合导出时才能使用的按钮。</summary>
        private Button _bakeButton;

        /// <summary>避免本窗口计时中重复点击、刷新或开始烘焙的按钮区。</summary>
        private VisualElement _actions;

        /// <summary>最近的导出纹理。保留地址供定位按钮使用，不持有正式纹理的副本。</summary>
        private string _lastOutput;

        /// <summary>输出文本框和文件选择对话框双向联动。</summary>
        private TextField _output;

        /// <summary>打开工作台，并在从 Project 选中材质或 Shader 时带入该资源。</summary>
        [MenuItem(MenuPath)]
        public static void Open()
        {
            var window = GetWindow<RevTaWindow>();
            window.titleContent = new GUIContent("Shader 烘焙");
            window.minSize = new Vector2(710, 470);
            if (Selection.activeObject is Material || Selection.activeObject is Shader)
            {
                if (window._selected != Selection.activeObject)
                {
                    window._settings.pass = 0;
                    window.ClearPreview();
                }
                window._selected = Selection.activeObject;
                window._useShader = Selection.activeObject is Shader;
                if (window._source != null)
                {
                    window.CreateGUI();
                }
            }
            window.Show();
        }

        /// <summary>创建工作台。左边集中设置，右边保持连贯的画面、结果和主要操作。</summary>
        public void CreateGUI()
        {
            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.flexGrow = 1;
            root.style.backgroundColor = EditorGUIUtility.isProSkin ? (Color)new Color32(37, 39, 43, 255) : (Color)new Color32(224, 226, 228, 255);
            var header = Row();
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.paddingLeft = 18;
            header.style.paddingRight = 16;
            header.style.paddingTop = 14;
            header.style.paddingBottom = 12;
            var heading = new VisualElement();
            heading.Add(Title("Shader 烘焙", 21));
            heading.Add(new Label("把一个 Pass 存成单张纹理，或采样一段循环动效。"));
            header.Add(heading);
            var debugger = new Button(() => EditorApplication.ExecuteMenuItem("Window/Analysis/Frame Debugger")) { text = "帧调试器" };
            debugger.tooltip = "打开 Unity 的 Frame Debugger，逐条查看一帧如何画出来";
            header.Add(debugger);
            root.Add(header);

            var split = Row();
            split.style.flexGrow = 1;
            split.style.minHeight = 0;
            root.Add(split);
            var options = new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            options.style.width = 335;
            options.style.flexShrink = 0;
            options.style.paddingLeft = 18;
            options.style.paddingRight = 12;
            split.Add(options);
            AddOptions(options);

            var preview = new VisualElement();
            preview.style.flexGrow = 1;
            preview.style.minWidth = 0;
            preview.style.paddingLeft = 8;
            preview.style.paddingRight = 16;
            preview.style.paddingBottom = 12;
            split.Add(preview);
            AddPreview(preview);
            SetSourcePicker();
            SetActions();
        }

        /// <summary>创建文件选择、采样尺寸和按需展开的图集参数。</summary>
        private void AddOptions(VisualElement options)
        {
            options.Add(Title("素材与采样", 14));
            var kinds = new DropdownField("输入类型", new[] { "材质", "Shader" }.ToList(), _useShader ? 1 : 0);
            kinds.RegisterValueChangedCallback(change =>
            {
                _useShader = change.newValue == "Shader";
                _selected = null;
                _settings.pass = 0;
                SetSourcePicker();
                ClearPreview();
            });
            options.Add(kinds);
            _source = new ObjectField("素材") { allowSceneObjects = false };
            _source.RegisterValueChangedCallback(change =>
            {
                _selected = change.newValue;
                _settings.pass = 0;
                RefreshPasses();
                ClearPreview();
                SetActions();
            });
            options.Add(_source);
            _pass = new DropdownField("Pass");
            _pass.RegisterValueChangedCallback(_ => _settings.pass = Math.Max(0, _pass.index));
            options.Add(_pass);
            var size = new Vector2IntField("单帧尺寸") { value = new Vector2Int(_settings.width, _settings.height) };
            size.RegisterValueChangedCallback(change =>
            {
                _settings.width = change.newValue.x;
                _settings.height = change.newValue.y;
            });
            options.Add(size);

            var channels = new DropdownField("贴图用途", new[] { "显示颜色 · sRGB", "线性数据 · Linear" }.ToList(), _settings.linear ? 1 : 0);
            channels.RegisterValueChangedCallback(_ => _settings.linear = channels.index == 1);
            options.Add(channels);
            var input = new Foldout { text = "贴图与时间参数", value = !string.IsNullOrWhiteSpace(_settings.timeProperty) };
            var texture = new ObjectField("输入贴图")
            {
                objectType = typeof(Texture2D), allowSceneObjects = false,
                value = AssetDatabase.LoadAssetAtPath<Texture2D>(_settings.inputTexture ?? "")
            };
            texture.RegisterValueChangedCallback(change => _settings.inputTexture = AssetDatabase.GetAssetPath(change.newValue));
            input.Add(texture);
            AddText(input, "贴图属性", _settings.textureProperty, value => _settings.textureProperty = value);
            AddText(input, "时间属性", _settings.timeProperty, value => _settings.timeProperty = value);
            AddFloat(input, "起始秒数", _settings.time, value => _settings.time = value);
            options.Add(input);

            var motion = new Foldout { text = "动画图集", value = _settings.frames > 1 };
            AddInteger(motion, "帧数（1 为静态）", _settings.frames, value => _settings.frames = value);
            AddFloat(motion, "循环秒数", _settings.duration, value => _settings.duration = value);
            AddInteger(motion, "每行列数", _settings.columns, value => _settings.columns = value);
            AddInteger(motion, "格边像素", _settings.padding, value => _settings.padding = value);
            options.Add(motion);

            var output = Title("输出纹理", 14);
            output.style.marginTop = 12;
            options.Add(output);
            var destination = Row();
            _output = new TextField { value = _settings.output ?? "", tooltip = "例如 Assets/Bakes/Effect.png" };
            _output.style.flexGrow = 1;
            _output.style.minWidth = 0;
            _output.RegisterValueChangedCallback(change => _settings.output = change.newValue);
            destination.Add(_output);
            destination.Add(new Button(Browse) { text = "选择…" });
            options.Add(destination);
        }

        /// <summary>预览与导出保持在同一侧，让用户核对素材后再提交文件。</summary>
        private void AddPreview(VisualElement panel)
        {
            var bar = Row();
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.SpaceBetween;
            bar.Add(Title("离屏预览", 14));
            _caption = new Label(_preview == null ? "" : $"{_preview.width} × {_preview.height}");
            bar.Add(_caption);
            panel.Add(bar);

            _image = new IMGUIContainer(DrawPreview);
            _image.style.flexGrow = 1;
            _image.style.minHeight = 170;
            _image.style.marginTop = 7;
            _image.style.marginBottom = 8;
            panel.Add(_image);

            _status = new HelpBox("选一个素材，预览确认后即可导出 PNG。", HelpBoxMessageType.Info);
            _status.style.marginLeft = 0;
            _status.style.marginRight = 0;
            panel.Add(_status);

            _actions = Row();
            _actions.style.marginTop = 7;
            _actions.style.justifyContent = Justify.FlexEnd;
            var ping = new Button(PingOutput) { text = "定位输出" };
            ping.SetEnabled(!string.IsNullOrEmpty(_lastOutput));
            ping.name = "locate-output";
            _actions.Add(ping);
            _actions.Add(new Button(Measure) { text = "测 GPU" });
            _actions.Add(new Button(Preview) { text = "预览" });
            _bakeButton = new Button(Bake) { text = "烘焙 PNG" };
            _bakeButton.style.height = 26;
            _bakeButton.style.minWidth = 103;
            _bakeButton.style.unityFontStyleAndWeight = FontStyle.Bold;
            _bakeButton.style.backgroundColor = (Color)new Color32(53, 115, 101, 255);
            _bakeButton.style.color = Color.white;
            _actions.Add(_bakeButton);
            panel.Add(_actions);
        }

        /// <summary>切换类型时刷新 Unity 选取对话框的筛选条件。</summary>
        private void SetSourcePicker()
        {
            _source.objectType = _useShader ? typeof(Shader) : typeof(Material);
            _source.SetValueWithoutNotify(_selected);
            RefreshPasses();
            SetActions();
        }

        /// <summary>按同一个材质实例可用的 Pass 重建列表，窗口可以直接显示编号和名字。</summary>
        private void RefreshPasses()
        {
            if (_selected == null)
            {
                _pass.choices = new[] { "选素材后显示" }.ToList();
                _pass.index = 0;
                _pass.SetEnabled(false);
                return;
            }
            Material material = RevTaRender.OpenMaterial(_selected);
            try
            {
                _pass.choices = Enumerable.Range(0, material.passCount).Select(index => $"{index} · {material.GetPassName(index)}").ToList();
                if (_pass.choices.Count > 0)
                {
                    _pass.index = Mathf.Clamp(_settings.pass, 0, _pass.choices.Count - 1);
                }
                _pass.SetEnabled(_pass.choices.Count > 0);
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        /// <summary>展示普通编辑器适配的短标题。</summary>
        private static Label Title(string text, int size)
        {
            var label = new Label(text);
            label.style.fontSize = size;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            return label;
        }

        /// <summary>创建一行布局，交给调用处确定左右分布。</summary>
        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            return row;
        }

        /// <summary>给可选组添加一个文本设置和明确的值提交回调。</summary>
        private static void AddText(VisualElement form, string label, string value, Action<string> onChange)
        {
            var field = new TextField(label) { value = value ?? "" };
            field.RegisterValueChangedCallback(change => onChange(change.newValue));
            form.Add(field);
        }

        /// <summary>给可选组添加一项整数设置。</summary>
        private static void AddInteger(VisualElement form, string label, int value, Action<int> onChange)
        {
            var field = new IntegerField(label) { value = value };
            field.RegisterValueChangedCallback(change => onChange(change.newValue));
            form.Add(field);
        }

        /// <summary>给可选组添加用秒表示的浮点设置。</summary>
        private static void AddFloat(VisualElement form, string label, float value, Action<float> onChange)
        {
            var field = new FloatField(label) { value = value };
            field.RegisterValueChangedCallback(change => onChange(change.newValue));
            form.Add(field);
        }

        /// <summary>只在重画事件上画背景网格和实际像素，按宽高比居中显示。</summary>
        private void DrawPreview()
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }
            Rect bounds = new Rect(0, 0, _image.contentRect.width, _image.contentRect.height);
            EditorGUI.DrawRect(bounds, new Color32(28, 30, 34, 255));
            if (_preview == null)
            {
                var style = new GUIStyle(EditorStyles.centeredGreyMiniLabel);
                style.normal.textColor = new Color32(183, 192, 203, 255);
                GUI.Label(bounds, "还没有预览画面", style);
                return;
            }
            if (_checker == null)
            {
                var dark = new Color32(69, 74, 78, 255);
                var light = new Color32(87, 92, 97, 255);
                _checker = new Texture2D(2, 2, TextureFormat.RGB24, false)
                {
                    filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.HideAndDontSave
                };
                _checker.SetPixels32(new[] { dark, light, light, dark });
                _checker.Apply();
            }

            float scale = Mathf.Min(bounds.width / _preview.width, bounds.height / _preview.height);
            var size = new Vector2(_preview.width * scale, _preview.height * scale);
            var image = new Rect(bounds.center - size / 2, size);
            GUI.DrawTextureWithTexCoords(image, _checker, new Rect(0, 0, image.width / 24f, image.height / 24f));
            GUI.DrawTexture(image, _preview, ScaleMode.StretchToFill, true);
        }

        /// <summary>选择一个会被 Unity 自动导入的工程路径。关闭对话框时保持当前值。</summary>
        private void Browse()
        {
            string name = _selected == null ? "ShaderBake" : _selected.name.Split('/').Last();
            string path = EditorUtility.SaveFilePanelInProject("保存烘焙纹理", name, "png", "选择 Assets 下的输出位置");
            if (!string.IsNullOrEmpty(path))
            {
                _output.value = path;
            }
        }

        /// <summary>绑定一次真实绘制。窗口只保留一张预览纹理，不修改源资产。</summary>
        private void Preview()
        {
            try
            {
                RevAutomationActions.RequireEditMode();
                using var renderer = new RevTaRender(_settings, _selected);
                renderer.Draw(_settings.time);
                Texture2D image = renderer.Read(true);
                ClearPreview();
                _preview = image;
                _caption.text = $"{image.width} × {image.height}  ·  Pass {_settings.pass}  ·  {_settings.time:g} s";
                _image.MarkDirtyRepaint();
                SetStatus("预览已更新。透明区域会显示底下的棋盘格。", HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                SetStatus(error.Message, HelpBoxMessageType.Error);
            }
        }

        /// <summary>确认已经存在的目标才覆盖。取消或校验失败由同一烘焙流程结束进度条。</summary>
        private void Bake()
        {
            try
            {
                RevAutomationActions.RequireEditMode();
                if (string.IsNullOrWhiteSpace(_settings.output))
                {
                    Browse();
                }
                if (string.IsNullOrWhiteSpace(_settings.output))
                {
                    return;
                }
                _settings.overwrite = File.Exists(_settings.output);
                if (_settings.overwrite && !EditorUtility.DisplayDialog("覆盖 PNG", "更新已有的烘焙纹理，保留资产引用？", "覆盖", "取消"))
                {
                    return;
                }
                RevTaBakeResult result = RevTaRender.Bake(_settings, _selected, (index, total) => total > 1 &&
                    EditorUtility.DisplayCancelableProgressBar("烘焙 Shader", $"采样第 {index + 1} / {total} 帧", (float)index / total));
                _lastOutput = result.output;
                _actions.Q<Button>("locate-output").SetEnabled(true);
                SetStatus($"已保存 {result.width} × {result.height} · {result.frames} 帧 · {result.fileBytes / 1024.0:N1} KiB\n{result.output}", HelpBoxMessageType.Info);
            }
            catch (OperationCanceledException error)
            {
                SetStatus(error.Message, HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                SetStatus(error.Message, HelpBoxMessageType.Error);
            }
            finally
            {
                _settings.overwrite = false;
                EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>将最近导出的纹理高亮到 Project 视图。</summary>
        private void PingOutput()
        {
            var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(_lastOutput);
            if (asset != null)
            {
                EditorGUIUtility.PingObject(asset);
            }
        }

        /// <summary>为当前 Pass 开启和 CLI 同源的跨帧 GPU 计时。</summary>
        private void Measure()
        {
            try
            {
                RevAutomationActions.RequireEditMode();
                var options = new RevTaProfileInput
                {
                    source = AssetDatabase.GetAssetPath(_selected), pass = _settings.pass, width = _settings.width, height = _settings.height,
                    inputTexture = _settings.inputTexture, textureProperty = _settings.textureProperty, linear = _settings.linear,
                    timeProperty = _settings.timeProperty, time = _settings.time
                };
                _profile = new RevTaProfile(options);
                SetStatus("正在预热并等待 GPU 样本…", HelpBoxMessageType.Info);
                SetActions();
                EditorApplication.update += UpdateProfile;
            }
            catch (Exception error)
            {
                SetStatus(error.Message, HelpBoxMessageType.Error);
            }
        }

        /// <summary>收齐 GPU 样本才显示毫秒数。失败也解除编辑器回调。</summary>
        private void UpdateProfile()
        {
            try
            {
                if (!_profile.Tick())
                {
                    return;
                }
                var result = (RevTaProfileResult)_profile.Result;
                if (result.available)
                {
                    SetStatus($"GPU P50 {result.a.medianMs:F3} ms · P95 {result.a.p95Ms:F3} ms · {result.a.samples} 个样本", HelpBoxMessageType.Info);
                }
                else
                {
                    SetStatus(result.message, HelpBoxMessageType.Warning);
                }
            }
            catch (Exception error)
            {
                SetStatus(error.Message, HelpBoxMessageType.Error);
            }
            EndProfile();
            SetActions();
        }

        /// <summary>关闭计时操作和自己的编辑器回调。</summary>
        private void EndProfile()
        {
            EditorApplication.update -= UpdateProfile;
            _profile?.Dispose();
            _profile = null;
        }

        /// <summary>素材已选、实际存在 Pass 且没有本窗口计时工单时才开放绘制按钮。</summary>
        private void SetActions()
        {
            _actions.SetEnabled(_selected != null && _pass.choices.Count > 0 && _profile == null);
        }

        /// <summary>在相同区域显示本次操作和文件结果，避免用户到 Console 猜出了什么事。</summary>
        private void SetStatus(string message, HelpBoxMessageType type)
        {
            _status.text = message;
            _status.messageType = type;
        }

        /// <summary>源素材变化或窗口关闭时，释放预览像素。</summary>
        private void ClearPreview()
        {
            Object.DestroyImmediate(_preview);
            _preview = null;
            if (_caption != null)
            {
                _caption.text = "";
                _image.MarkDirtyRepaint();
            }
        }

        /// <summary>重载窗口或关闭编辑器时清理窗口专用纹理和跨帧计时。</summary>
        private void OnDisable()
        {
            EndProfile();
            ClearPreview();
            Object.DestroyImmediate(_checker);
            _checker = null;
        }
    }
}
