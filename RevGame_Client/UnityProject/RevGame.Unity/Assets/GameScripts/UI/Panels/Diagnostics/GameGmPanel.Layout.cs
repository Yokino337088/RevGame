#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>GM 面板沿用游戏安全画幅。布局采用固定设计坐标，手机与桌面由框架统一等比适配。</summary>
    public sealed partial class GameGmPanel
    {
        /// <summary>列表行距包含行之间的留白。</summary>
        private const float RowHeight = 79f;
        /// <summary>深绿主卡底色。</summary>
        private static readonly Color Ink = new Color32(16, 32, 27, 255);
        /// <summary>明绿控件底色，和主卡分出层次。</summary>
        private static readonly Color Field = new Color32(32, 53, 44, 255);
        /// <summary>大块列表和回执的背景。</summary>
        private static readonly Color Well = new Color32(12, 25, 21, 255);
        /// <summary>正文使用偏暖的浅色。</summary>
        private static readonly Color Paper = new Color32(245, 243, 223, 255);
        /// <summary>说明、数量和占位符的次要文字。</summary>
        private static readonly Color Muted = new Color32(180, 204, 185, 255);
        /// <summary>金色强调主操作和需要确认的文字。</summary>
        private static readonly Color Gold = new Color32(234, 194, 119, 255);
        /// <summary>绿色回执提示执行成功。</summary>
        private static readonly Color Mint = new Color32(173, 225, 175, 255);
        /// <summary>温暖的红色用于失败回执。</summary>
        private static readonly Color Error = new Color32(255, 170, 155, 255);
        /// <summary>由框架限定在窗口和手机安全区内的设计坐标根。</summary>
        private RectTransform _frame;
        /// <summary>当前窗口的搜索输入。</summary>
        private InputField _search;
        /// <summary>当前匹配总数。</summary>
        private Text _count;
        /// <summary>右侧指令名。</summary>
        private Text _selectedName;
        /// <summary>右侧业务说明。</summary>
        private Text _description;
        /// <summary>右侧形参和默认值。</summary>
        private Text _signature;
        /// <summary>只输入位置参数的文本框。</summary>
        private InputField _arguments;
        /// <summary>选中命令后才可使用的主按钮。</summary>
        private Button _execute;
        /// <summary>普通执行与二次确认共用的按钮说明。</summary>
        private Text _executeLabel;
        /// <summary>可向下滚动的回执窗口。</summary>
        private ScrollRect _output;
        /// <summary>回执标题和状态。</summary>
        private Text _resultTitle;
        /// <summary>当前回执详情，禁用富文本解析。</summary>
        private Text _result;

        /// <summary>面板左侧浏览，右侧先读再执行。以安全区为内容限位，点击遮罩交给 Revolution。</summary>
        private void BuildLayout(Font font)
        {
            var card = Surface(Node(_frame, "Card", 146, 96, 1628, 888), Ink);
            Surface(Node(card, "Accent", 0, 0, 1628, 4), Gold, false);
            Label(Node(card, "Title", 44, 10, 1200, 86), font, "测试指令", 52, Paper);
            var close = ActionButton(Node(card, "Close", 1426, 30, 156, 55), font, "关闭", Field, Paper, out _);
            close.onClick.AddListener(CloseSelf);
            Surface(Node(card, "Rule", 44, 104, 1540, 2), Field, false);

            _search = Entry(Node(card, "Search", 44, 128, 722, 62), font, "搜索功能、指令名或用途");
            _search.onValueChanged.AddListener(_ => Filter());
            _count = Label(Node(card, "Count", 47, 201, 716, 42), font, "", 23, Muted);
            ScrollRect catalog = Scroller(Node(card, "Catalog", 44, 247, 722, 595));
            RectTransform row = Node(catalog.content, "Template", 0, 0, 0, RowHeight);
            var rowFace = Surface(Node(row, "Face", 0, 0, 722, RowHeight - 5f), Field);
            var rowButton = row.gameObject.AddComponent<Button>();
            SetButtonColors(rowButton, rowFace.GetComponent<Image>());
            Label(Node(row, "Name", 16, 1, 688, 42), font, "", 25, Paper);
            Label(Node(row, "Description", 16, 39, 688, 35), font, "", 20, Muted);
            _rows = new RevUIVirtualList<RevGMCommand>(catalog, row, RowHeight, command => command.Name, BindCommand);

            _selectedName = Label(Node(card, "Selected", 805, 125, 775, 58), font, "", 34, Gold);
            _description = Label(Node(card, "Purpose", 807, 190, 772, 83), font, "", 26, Paper, TextAnchor.UpperLeft);
            _signature = Label(Node(card, "Signature", 807, 277, 772, 88), font, "", 23, Muted, TextAnchor.UpperLeft);
            _arguments = Entry(Node(card, "Arguments", 804, 376, 779, 63), font, "参数用空格隔开，含空格的文本加双引号");
            _arguments.onValueChanged.AddListener(_ => ClearConfirmation());
            _execute = ActionButton(Node(card, "Execute", 804, 454, 779, 65), font, "执行", Gold, Ink, out _executeLabel);
            _execute.onClick.AddListener(Execute);
            _resultTitle = Label(Node(card, "ResultTitle", 807, 533, 772, 48), font, "", 25, Muted);
            _output = Scroller(Node(card, "Output", 804, 589, 779, 253));
            _result = Label(Node(_output.content, "Result", 14, 9, 726, 0), font, "", 23, Paper, TextAnchor.UpperLeft);
            Stretch((RectTransform)_result.transform, 14f, 9f);
        }

        /// <summary>以父节点左上角为原点，按设计稿像素放置一个控件。</summary>
        private static RectTransform Node(Transform parent, string name, float x, float y, float width, float height)
        {
            var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)node.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>让子控件铺满父节点并保留水平、垂直内边距。</summary>
        private static void Stretch(RectTransform rect, float x = 0f, float y = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(x, y);
            rect.offsetMax = new Vector2(-x, -y);
        }

        /// <summary>添加实色底。带输入的区域保留命中，纯装饰线不截获指针。</summary>
        private static RectTransform Surface(RectTransform rect, Color color, bool hit = true)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = hit;
            return rect;
        }

        /// <summary>统一字形和换行。命令结果和设备名称都按纯文本显示。</summary>
        private static Text Label(RectTransform rect, Font font, string value, int size, Color color,
            TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var text = rect.gameObject.AddComponent<Text>();
            text.font = font;
            text.text = value;
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.supportRichText = false;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>单行输入共用游戏字形、可见占位文字和默认移动键盘。</summary>
        private static InputField Entry(RectTransform rect, Font font, string hint)
        {
            Surface(rect, Field);
            var input = rect.gameObject.AddComponent<InputField>();
            input.targetGraphic = rect.GetComponent<Image>();
            var clip = Node(rect, "Clip", 0, 0, 0, 0);
            Stretch(clip, 16f);
            clip.gameObject.AddComponent<RectMask2D>();
            var live = Node(clip, "Text", 0, 0, 0, 0);
            var placeholder = Node(clip, "Hint", 0, 0, 0, 0);
            Stretch(live);
            Stretch(placeholder);
            input.textComponent = Label(live, font, "", 25, Paper);
            input.placeholder = Label(placeholder, font, hint, 23, Muted);
            input.caretColor = Paper;
            input.customCaretColor = true;
            return input;
        }

        /// <summary>创建可点击操作和独立标签，供执行阶段切换显示。</summary>
        private static Button ActionButton(RectTransform rect, Font font, string title, Color fill, Color color, out Text label)
        {
            Surface(rect, fill);
            var button = rect.gameObject.AddComponent<Button>();
            SetButtonColors(button, rect.GetComponent<Image>());
            var titleRect = Node(rect, "Label", 0, 0, 0, 0);
            Stretch(titleRect);
            label = Label(titleRect, font, title, 26, color, TextAnchor.MiddleCenter);
            return button;
        }

        /// <summary>为鼠标、手指和键盘焦点提供同一组可见反馈。</summary>
        private static void SetButtonColors(Button button, Image target)
        {
            button.targetGraphic = target;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.21f, 1.21f, 1.21f);
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = new Color(.84f, .84f, .84f);
            colors.disabledColor = new Color(.57f, .57f, .57f);
            button.colors = colors;
        }

        /// <summary>列表和回执共用一个竖向滚动结构，视口裁掉越界文字。</summary>
        private static ScrollRect Scroller(RectTransform rect)
        {
            Surface(rect, Well);
            var scroll = rect.gameObject.AddComponent<ScrollRect>();
            var viewport = Node(rect, "Viewport", 0, 0, 0, 0);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = Node(viewport, "Content", 0, 0, 0, 0);
            content.anchorMax = Vector2.one;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = RowHeight;
            return scroll;
        }
    }
}
#endif
