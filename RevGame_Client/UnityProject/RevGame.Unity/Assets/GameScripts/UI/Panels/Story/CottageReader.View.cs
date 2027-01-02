using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>小屋技术讲解的舞台。背景铺满屏幕，全身立绘、讲板和点击区统一使用安全框坐标。</summary>
    internal sealed partial class CottageReader
    {
        /// <summary>本次会话共用的画面。章节大图和逐页讲板由会话按需要切换。</summary>
        private static readonly string[] StaticTextures =
        {
            "JourneyCover", "Contents", "Closing", "BaseGreen", "BaseCream", "Paper", "Foot", "Talk",
            "OptionBase", "OptionSheet", "Frame0", "Frame1", "Frame2"
        };

        /// <summary>奶白面板上的深色字。</summary>
        private static Color Ink => new Color32(18, 63, 61, 255);

        /// <summary>主操作和暗色背景使用的亮字。</summary>
        private static Color Cream => new Color32(255, 249, 225, 255);

        /// <summary>始终铺满屏幕的场景底图，负责拦截安全框以外的点击。</summary>
        private RawImage _scenery;

        /// <summary>当前页面。只在翻页或主动操作后换页，等待读图时保留原画面。</summary>
        private RectTransform _sheet;

        /// <summary>按设计稿左上角坐标布置节点，避免图与点击区各自缩放。</summary>
        private static RectTransform Box(Transform parent, string name, float x, float y, float width, float height)
        {
            var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)node.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>从会话已取得的纹理绘图，图层本身不截获按钮事件。</summary>
        private RawImage Art(Transform parent, string name, float x, float y, float width, float height)
        {
            var image = Box(parent, name, x, y, width, height).gameObject.AddComponent<RawImage>();
            image.texture = Texture(name);
            image.raycastTarget = false;
            return image;
        }

        /// <summary>正文与按钮沿用游戏字库，给跨平台字宽差异留出缩字余量。</summary>
        private Text Label(Transform parent, string text, float x, float y, float width, float height, int size, Color color)
        {
            var label = Box(parent, "Text", x, y, width, height).gameObject.AddComponent<Text>();
            label.font = ReaderFont;
            label.text = text;
            label.color = color;
            label.supportRichText = false;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = size;
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = size;
            label.resizeTextMinSize = Mathf.Min(size, 18);
            label.raycastTarget = false;
            return label;
        }

        /// <summary>给烘焙图上的按钮设置命中区，所有操作走同一个会话入口。</summary>
        private void Hit(Transform parent, string action, float x, float y, float width, float height)
        {
            var rect = Box(parent, action, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => Act(action));
        }

        /// <summary>可变文案按钮共用两套底板，抬手后再提交动作。</summary>
        private void Key(Transform parent, string action, string text, float x, float y, float width, float height,
            bool active = false, int size = 30)
        {
            var face = Art(parent, active ? "BaseGreen" : "BaseCream", x, y, width, height);
            face.name = action;
            face.raycastTarget = true;
            Label(parent, text, x + 8, y, width - 16, height - 6, size, active ? Cream : Ink);
            var button = face.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => Act(action));
        }

        /// <summary>卸掉旧页之前先禁用点击，防止同一帧的第二个手指操作上一页。</summary>
        private void ReleaseView()
        {
            _contactTip = null;
            if (_sheet != null)
            {
                _sheet.gameObject.SetActive(false);
                Destroy(_sheet.gameObject);
                _sheet = null;
            }
        }

        /// <summary>按会话提交后的页面重画。背景、目录和放大模式互斥，不让遮挡下面的按钮生效。</summary>
        private async RevTask RenderAsync(bool reveal)
        {
            _contactTip = null;
            int bg = Over == "bare" ? Land : Over == "index" || Step == "home" || Step == "end" ? 0 : Current.bg;
            if (_scenery == null)
            {
                _scenery = Art(transform, "Bg" + bg, 0, 0, 1920, 1080);
                _scenery.name = "Backdrop";
                _scenery.raycastTarget = true;
                GameMobileLayout.EnableSafePanel(transform, "Backdrop");
            }
            // 新控件装配期间保持旧页。中途退出时只清理候选，不越过读本会话的释放边界。
            RectTransform previous = _sheet;
            RectTransform candidate = Box(transform, "PreparingPage", 0, 0, 1920, 1080);
            candidate.gameObject.SetActive(false);
            _sheet = candidate;
            try
            {
                await FillSheetAsync(reveal);
                if (_closed)
                {
                    return;
                }
                _scenery.texture = Texture("Bg" + bg);
                _scenery.color = Over == "bare" ? Color.white : new Color(.9f, .92f, .91f);
                if (previous != null)
                {
                    previous.gameObject.SetActive(false);
                    Destroy(previous.gameObject);
                }
                candidate.name = "Page";
                candidate.gameObject.SetActive(true);
            }
            catch
            {
                if (candidate != null)
                {
                    Destroy(candidate.gameObject);
                }
                _sheet = previous;
                throw;
            }
        }

        /// <summary>只在进入新页面时拆帧，原页开关或实验的即时更新不插入等待。</summary>
        private async RevTask FillSheetAsync(bool reveal)
        {
            if (Over == "index")
            {
                await ContentsViewAsync();
                return;
            }
            if (Over == "bare" || Over == "zoom")
            {
                if (Over == "bare")
                {
                    Key(_sheet, "bgprev", "上一张", 60, 945, 215, 80);
                    Key(_sheet, "bgnext", "下一张", 1645, 945, 215, 80);
                }
                else
                {
                    LectureBoard(true);
                }
                Key(_sheet, "back", "返回", 1630, 40, 230, 80);
                return;
            }
            DrawSpeaker();
            if (reveal)
            {
                await RevTask.Yield();
                if (_closed)
                {
                    return;
                }
            }
            if (Over == "note")
            {
                Notebook();
            }
            else if (Step == "home")
            {
                CoverView();
            }
            else if (Step == "end")
            {
                ClosingView();
            }
            else
            {
                await ReadingViewAsync(reveal);
            }
        }

        /// <summary>本次结尾的复制反馈。换页时随控件解除引用。</summary>
        private Text _contactTip;

        /// <summary>原结尾图和按钮一起等比缩放，下方复用项目公开资料，无需下载开源书分包。</summary>
        private void ClosingView()
        {
            var closing = Box(_sheet, "Recap", 818, 24, 1076, 812);
            closing.localScale = Vector3.one * .9f;
            Art(closing, "Closing", 0, 0, 1076, 812);
            Hit(closing, "index", 106, 641, 391, 97);
            Hit(closing, "home", 546, 641, 424, 97);

            Art(_sheet, "Paper", 756, 762, 1094, 291);
            Label(_sheet, "项目仓库", 813, 788, 206, 66, 34, Ink).alignment = TextAnchor.MiddleLeft;
            Label(_sheet, ProjectOpenSourcePanel.RepositoryUrl, 813, 846, 972, 64, 36, Ink).alignment = TextAnchor.MiddleLeft;
            Key(_sheet, "repository", "打开仓库", 1326, 786, 218, 72, true);
            Key(_sheet, "copyRepository", "复制链接", 1560, 786, 225, 72);
            Label(_sheet, "技术交流 QQ 群    " + ProjectOpenSourcePanel.GroupNumber, 813, 920, 495, 76, 36, Ink)
                .alignment = TextAnchor.MiddleLeft;
            Key(_sheet, "joinGroup", "点击加群", 1326, 920, 218, 78, true);
            Key(_sheet, "copyGroup", "复制群号", 1560, 920, 225, 78);
            _contactTip = Label(_sheet, "", 1018, 788, 296, 66, 26, Ink);
        }

        /// <summary>外链与复制只响应结尾操作，保留页面和已完成的书签状态。</summary>
        private bool TryContact(string action)
        {
            if (Step != "end" || Over.Length != 0)
            {
                return false;
            }
            if (action == "repository")
            {
                ProjectOpenSourcePanel.OpenRepositoryLink();
                return true;
            }
            if (action == "joinGroup")
            {
                // 系统不保证设备安装了 QQ，保留群号和手动搜索入口。
                _contactTip.text = "未打开可复制群号";
                ProjectOpenSourcePanel.OpenGroupCard();
                return true;
            }
            if (action != "copyRepository" && action != "copyGroup")
            {
                return false;
            }
            bool group = action == "copyGroup";
            string value = group ? ProjectOpenSourcePanel.GroupNumber : ProjectOpenSourcePanel.RepositoryUrl;
            // 部分平台限制剪贴板访问，失败时仍保留可供手动输入的地址和群号。
            try
            {
                GUIUtility.systemCopyBuffer = value;
                _contactTip.text = GUIUtility.systemCopyBuffer == value
                    ? (group ? "已复制群号" : "已复制仓库链接") : "请手动复制";
            }
            catch (System.Exception)
            {
                _contactTip.text = "请手动复制";
            }
            return true;
        }

        /// <summary>角色保留完整透明画幅，最右侧发梢与对白区不相交。</summary>
        private void DrawSpeaker()
        {
            bool atHome = Step == "home" || Step == "end";
            int id = atHome ? (Step == "end" ? 7 : 18) : Entry.face;
            if (Step == "quiz")
            {
                id = 2;
            }
            else if (Step == "explain")
            {
                id = Answer == Current.quiz.right ? 3 : 18;
            }
            else if (Num == 8 && (Page == 12 || Page == 13) && TurnDemo >= 0)
            {
                id = TurnDemo == 0 ? 3 : TurnDemo == 1 ? 11 : 1;
            }
            int shift = atHome ? 26 : 0;
            Art(_sheet, "Foot", 50 + shift, 925, 620, 144);
            var actor = Box(_sheet, "Yaya", 15 + shift, 1, 700, 1050).gameObject.AddComponent<Image>();
            actor.sprite = Portrait(id);
            actor.preserveAspect = true;
            actor.raycastTarget = false;
        }

        /// <summary>从任意篇开始，或接着本机记录继续。退出始终可见。</summary>
        private void CoverView()
        {
            Art(_sheet, "JourneyCover", 775, 0, 1070, 926);
            Hit(_sheet, "go0", 806, 443, 980, 143);
            Hit(_sheet, "go4", 806, 606, 980, 143);
            Hit(_sheet, "go11", 806, 769, 980, 143);
            Key(_sheet, "index", "讲解目录", 807, 946, 304, 91);
            Key(_sheet, HasSave ? "resume" : "go0", HasSave ? "继续阅读" : "开始阅读", 1133, 946, 350, 91, true, 35);
            Key(_sheet, "bare", "看背景", 1504, 946, 282, 91);
            Key(_sheet, "exit", "返回大厅", 1620, 45, 236, 80);
        }

        /// <summary>三篇的项目数不同，按每列的首讲偏移计算按钮位置。</summary>
        private async RevTask ContentsViewAsync()
        {
            Art(_sheet, "Contents", 0, 0, 1920, 1080);
            KeyHit("home", 61);
            KeyHit("back", 1638);
            for (int i = 0; i < Lessons.Length; i++)
            {
                // 目录按原来三列的边界分帧，按钮的原坐标和命中范围不变。
                if (i == 4 || i == 11)
                {
                    await RevTask.Yield();
                    if (_closed)
                    {
                        return;
                    }
                }
                int column = i < 4 ? 0 : i < 11 ? 1 : 2;
                int row = i - (i < 4 ? 0 : i < 11 ? 4 : 11);
                Hit(_sheet, "go" + i, 110 + 600 * column, 377 + row * 85, 501, 71);
            }
        }

        /// <summary>目录两边沿用设计稿的原始按钮尺寸。</summary>
        private void KeyHit(string action, int x)
        {
            Hit(_sheet, action, x, 53, 218, 80);
        }

        /// <summary>笔记只回顾当前讲的要点，不改动阅读位置。</summary>
        private void Notebook()
        {
            Art(_sheet, "Paper", 705, 180, 1162, 650);
            Label(_sheet, Current.title, 755, 228, 1060, 85, 48, Ink);
            Label(_sheet, Current.intro, 792, 334, 992, 165, 40, Ink);
            Label(_sheet, "鸦鸦问你  ·  " + Current.prompt, 773, 500, 1030, 118, 34, Ink);
            Key(_sheet, "go" + Num, "从这里重读", 795, 667, 310, 90);
            Key(_sheet, "index", "目录", 1145, 667, 224, 90);
            Key(_sheet, "back", "接着看", 1473, 667, 302, 90, true);
        }

        /// <summary>同一份讲板既能正常看，也能放大。交互区跟随讲板一起等比变化。</summary>
        private void LectureBoard(bool zoom)
        {
            var board = Box(_sheet, "Lecture", zoom ? 88 : 705, zoom ? 142 : 132, 1118, 534);
            board.localScale = Vector3.one * (zoom ? 1.56f : 1.038f);
            if (Num == 8 && (Page == 12 || Page == 13))
            {
                BuildExperiment(board, false, Page);
            }
            else if (Num == 5 && Page >= 8)
            {
                BuildExperiment(board, true, Page);
            }
            else
            {
                Art(board, Entry.board, 0, 0, 1118, 534);
            }
        }

        /// <summary>用两个按钮展示问题，回答不计分，允许跳过。</summary>
        private void Ask()
        {
            Art(_sheet, "Paper", 705, 132, 1162, 554);
            Label(_sheet, "冒险家，换你来猜！", 763, 179, 1048, 86, 43, Ink);
            Label(_sheet, Current.quiz.q, 765, 290, 1040, 160, 39, Ink);
            for (int i = 0; i < 2; i++)
            {
                Key(_sheet, "ans" + i, Current.quiz.choices[i], 764 + i * 525, 494, 504, 113, false, 31);
            }
        }

        /// <summary>帧同步试验的对白和到达次序保持一致，翻页后仍按下一段讲稿继续。</summary>
        private string Speech()
        {
            if (Step == "quiz")
            {
                return "点一点你觉得合适的答案吧。就算猜错了，鸦鸦也会和你一起看看原因。";
            }
            if (Step == "explain")
            {
                return Current.quiz.why[Answer];
            }
            if (Num == 8 && (Page == 12 || Page == 13))
            {
                switch (TurnDemo)
                {
                    case 0: return "第二十一步已经收齐，可以算了。第二十二步还没到？不用等它！";
                    case 1: return "第二十二步先跑到了。第二十一步还没来，得先补回它，可不能直接跳过去。";
                    case 2: return "找回第二十一步啦！先算它，再算手里的第二十二步。积得多了就分几次追。";
                }
            }
            return Entry.lines;
        }

        /// <summary>讲解、题目、反馈共用翻页栏。开场先展示完整风景，不显示地点标签。</summary>
        private async RevTask ReadingViewAsync(bool reveal)
        {
            Key(_sheet, "home", "小屋", 705, 40, 175, 79);
            Key(_sheet, "index", "目录", 1231, 40, 181, 79);
            Key(_sheet, "zoom", "放大图解", 1429, 40, 238, 79);
            Key(_sheet, "auto", Auto ? "暂停" : "自动", 1684, 40, 183, 79, Auto);
            if (Step == "quiz")
            {
                Ask();
            }
            else if (Page == 0 && (Num == 0 || Num == 4 || Num == 9 || Num == 11))
            {
                Label(_sheet, Current.title, 757, 497, 1060, 105, 64, Cream)
                    .gameObject.AddComponent<Outline>().effectDistance = new Vector2(3, -3);
            }
            else
            {
                LectureBoard(false);
            }
            if (reveal)
            {
                await RevTask.Yield();
                if (_closed)
                {
                    return;
                }
            }
            Art(_sheet, "Talk", 699, 663, 1174, 384);
            Label(_sheet, $"第 {Num + 1:00} 讲", 1023, 706, 168, 54, 28, Ink);
            int total = Current.pages.Length;
            Label(_sheet, $"{Page + 1} / {total}", 1642, 706, 190, 54, 28, Ink);
            Bar(250, new Color32(214, 225, 204, 255));
            Bar(250f * (Page + 1) / total, new Color32(27, 127, 105, 255));
            var speech = Label(_sheet, Speech(), 760, 751, 1054, 165, 37, Ink);
            speech.alignment = TextAnchor.MiddleLeft;
            if (Step != "quiz")
            {
                Hit(_sheet, "next", 760, 751, 1054, 165);
            }
            Key(_sheet, "prev", "上一页", 750, 939, 210, 72);
            Key(_sheet, "note", "本讲笔记", 981, 939, 227, 72);
            Key(_sheet, "bare", "看背景", 1300, 939, 206, 72);
            bool last = Page + 1 == total;
            string next = !last ? "下一页" : Num + 1 == Lessons.Length ? "合上笔记" :
                Step == "read" && Current.quiz != null && !string.IsNullOrEmpty(Current.quiz.q) ? "猜一猜" : "下一讲";
            Key(_sheet, Step == "quiz" ? "skip" : "next", Step == "quiz" ? "跳过" : next, 1529, 936, 294, 78, true, 33);
        }

        /// <summary>进度按当前讲的页数计算，最末一页正好填满。</summary>
        private void Bar(float width, Color color)
        {
            var image = Box(_sheet, "Progress", 1421, 728, width, 12).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }
    }
}
