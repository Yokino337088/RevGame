using System;
using RevGame.Flow;
using Revolution;
using UnityEngine;

namespace RevGame.UI
{
    /// <summary>小屋的讲解播放器。游戏流程持有当前会话，离场时连同讲板、立绘和书签一起收尾。</summary>
    internal sealed partial class CottageReader : MonoBehaviour
    {
        /// <summary>整本讲稿与美术文件同包交付，各讲依次编号。逻辑代码仍随客户端交付。</summary>
        [Serializable]
        private sealed class Book
        {
            /// <summary>阅读顺序和目录共用这一份列表。</summary>
            public Lesson[] lessons = null;
        }

        /// <summary>目录、笔记和正文共用的单讲内容。小测可以缺省。</summary>
        [Serializable]
        private sealed class Lesson
        {
            /// <summary>目录上的问题标题。</summary>
            public string title = "";
            /// <summary>笔记页用一句话回顾这讲的要点。</summary>
            public string intro = "";
            /// <summary>笔记页引导玩家复述的提问。</summary>
            public string prompt = "";
            /// <summary>本讲使用的背景编号，取 0 至 3。</summary>
            public int bg = 0;
            /// <summary>按读者翻页顺序排列的正文，至少一页。</summary>
            public Slide[] pages = null;
            /// <summary>正文结束后可选的两项小测。没有题目时直接进入下一讲。</summary>
            public Quiz quiz = null;
        }

        /// <summary>一次对白及其配图，不持有加载对象。</summary>
        [Serializable]
        private sealed class Slide
        {
            /// <summary>不带排版换行的原句，也供状态查询使用。</summary>
            public string text = "";
            /// <summary>审稿时按对话框宽度分好的行。</summary>
            public string lines = "";
            /// <summary>鸦鸦现有表情编号。</summary>
            public int face = 0;
            /// <summary>本页讲板的资源名，不含目录和扩展名。</summary>
            public string board = "";
            /// <summary>自动阅读时本句停留的秒数。</summary>
            public int seconds = 0;
        }

        /// <summary>小测给每种选择单独的回应，不影响游戏进度或分数。</summary>
        [Serializable]
        private sealed class Quiz
        {
            /// <summary>题干。</summary>
            public string q = "";
            /// <summary>按按钮顺序排列的两项答案。</summary>
            public string[] choices = null;
            /// <summary>推荐答案的下标，0 或 1。</summary>
            public int right = 0;
            /// <summary>两种答案各自对应的讲解。</summary>
            public string[] why = null;
        }

        /// <summary>翻页时先复制位置，等配图都可用再一起换页，避免旧图配上新对白。</summary>
        private struct Position
        {
            /// <summary>当前讲从 0 开始编号。</summary>
            public int Lesson;
            /// <summary>当前讲里的正文页下标，答题时停留在最后一页。</summary>
            public int Slide;
            /// <summary>封面、正文、题目、回应或结尾。</summary>
            public string Step;
            /// <summary>非空时显示目录、笔记、放大图解或纯背景。</summary>
            public string Over;
            /// <summary>纯背景预览的编号，独立于讲稿页。</summary>
            public int Land;
            /// <summary>题目已选答案，未选时为 -1。</summary>
            public int Answer;
            /// <summary>读者主动打开的自动阅读，浮层期间只暂停计时。</summary>
            public bool Auto;
        }

        /// <summary>专用书签只记录讲号、页号，从不读写旧剧情的对话存档。</summary>
        private const string SaveKey = "RevGame.Cottage.Lecture.Position.v1";
        /// <summary>只有正式玩家使用持久化模型。编辑器预览和自动化使用内存模型。</summary>
        private RevModelStore<int> _bookmark;
        /// <summary>本次打开的流程，用于判断过场和请求退出。</summary>
        private GameFlow _flow;
        /// <summary>已显示的页面，初次打开总是先给出封面。</summary>
        private Position _position = new Position { Step = "home", Over = "", Answer = -1 };
        /// <summary>首次展示完成且没有下一页正在准备时，才接收翻页操作。</summary>
        private bool _ready;
        /// <summary>离场先撤销所有迟到的翻页回调，再归还资源。</summary>
        private bool _closed;
        /// <summary>应用退入后台时停止自动翻页。</summary>
        private bool _paused;
        /// <summary>失去焦点时保留本句剩余秒数。</summary>
        private bool _unfocused;
        /// <summary>本页自动阅读还剩多少秒，按前台真实时间递减。</summary>
        private float _remaining;
        /// <summary>本次操作失败时留下第一条错误供定位，下一次成功后清除。</summary>
        private string _pageError = "";
        /// <summary>第九讲互动示例选中的输入顺序，-1 表示原稿。</summary>
        private int TurnDemo = -1;
        /// <summary>目录与正文读取同一份已校验的讲稿。</summary>
        private Lesson[] Lessons;
        /// <summary>当前讲号，从 0 开始。</summary>
        private int Num => _position.Lesson;
        /// <summary>当前页号，从 0 开始。</summary>
        private int Page => _position.Slide;
        /// <summary>阅读的主页面，浮层关闭后回到此页。</summary>
        private string Step => _position.Step;
        /// <summary>当前浮层的动作名，空字符串表示未覆盖。</summary>
        private string Over => _position.Over;
        /// <summary>纯背景浏览的当前编号。</summary>
        private int Land => _position.Land;
        /// <summary>小测答案下标，选择前为 -1。</summary>
        private int Answer => _position.Answer;
        /// <summary>打开浮层临时停止倒计时，回到正文时按原选择继续。</summary>
        private bool Auto => _position.Auto && Over.Length == 0;
        /// <summary>书签已经过本版讲稿的边界检查。</summary>
        private bool HasSave => _bookmark.Read() > 0;
        /// <summary>为笔记、目录和下一页按钮取当前讲。</summary>
        private Lesson Current => Lessons[Num];
        /// <summary>为讲板、表情、页码和对白取当前页。</summary>
        private Slide Entry => Current.pages[Page];

        /// <summary>通过加载遮挡所在的公共层挂接全屏讲堂，始终在遮挡与 GM 下面。</summary>
        internal static CottageReader Create(Transform parent, GameFlow flow, bool isolated)
        {
            var root = new GameObject("CottageReader", typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)root.transform;
            rect.SetParent(parent, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var reader = root.AddComponent<CottageReader>();
            reader._flow = flow;
            reader._bookmark = isolated ? RevModel.Create(0) :
                RevModel.CreatePersistent(() => PlayerPrefs.GetInt(SaveKey, 0), SaveBookmark);
            return reader;
        }

        /// <summary>由框架合并连续翻页的存储操作，暂停和关闭时补交最后一次变化。</summary>
        private static void SaveBookmark(in int packed)
        {
            PlayerPrefs.SetInt(SaveKey, packed);
            PlayerPrefs.Save();
        }

        /// <summary>书签高位保留讲号，低 16 位记录页号加一，零表示已读完或从未打开。</summary>
        private bool ResolveBookmark(out int lesson, out int page)
        {
            int saved = _bookmark.Read();
            lesson = saved >> 16;
            page = (saved & 65535) - 1;
            return ValidPage(lesson, page);
        }

        /// <summary>书签、目录和测试跳页都必须落在已加载的讲稿范围内。</summary>
        private bool ValidPage(int lesson, int page)
        {
            return lesson >= 0 && lesson < Lessons.Length && page >= 0 && page < Lessons[lesson].pages.Length;
        }

        /// <summary>创建目标正文页。主动选讲或回看会停下自动阅读。</summary>
        private static Position Reading(int lesson, int page, bool auto = false)
        {
            return new Position { Lesson = lesson, Slide = page, Step = "read", Over = "", Answer = -1, Auto = auto };
        }

        /// <summary>所有视图按钮只传动作名，与自动播放、键盘和开发态命令走同一条路径。</summary>
        private void Act(string action)
        {
            TryAct(action);
        }

        /// <summary>先拒绝已关闭或仍在交接的页面。返回大厅即使翻页资源未到也能执行。</summary>
        private bool TryAct(string action)
        {
            if (_closed || _flow.IsTransitioning || string.IsNullOrEmpty(action))
            {
                return false;
            }
            if (action == "exit")
            {
                return _flow.CloseGal();
            }
            if (!_ready)
            {
                return false;
            }

            if (TryContact(action))
            {
                return true;
            }

            // 实验只改变小屋示例。操作实验后停掉自动播放，以免读者还没看清就翻页。
            Position next = _position;
            if (TryExperiment(action))
            {
                next.Auto = false;
            }
            else if (!Navigate(action, ref next))
            {
                return false;
            }
            else if (action != "auto" && action != "zoom" && action != "back")
            {
                TurnDemo = -1;
            }
            ShowAsync(next).Forget();
            return true;
        }

        /// <summary>只允许访问当前页面开放的操作。浮层关闭要恢复原页，目录跳转则从选中一讲的开头读起。</summary>
        private bool Navigate(string action, ref Position next)
        {
            if (action == "home")
            {
                next = new Position { Step = "home", Over = "", Answer = -1 };
            }
            else if (action == "back" && Over.Length != 0)
            {
                next.Over = "";
            }
            else if (action == "index" && (Over.Length == 0 || Over == "note"))
            {
                next.Over = action;
            }
            else if (action.StartsWith("go", StringComparison.Ordinal) && int.TryParse(action.Substring(2), out int lesson)
                && ValidPage(lesson, 0))
            {
                next = Reading(lesson, 0);
            }
            else if (Over == "bare" && (action == "bgprev" || action == "bgnext"))
            {
                next.Land = (Land + (action == "bgprev" ? 3 : 1)) % 4;
            }
            else if (Over.Length != 0)
            {
                return false;
            }
            else if (action == "bare")
            {
                next.Land = Step == "home" || Step == "end" ? 0 : Current.bg;
                next.Over = action;
            }
            else if (Step == "home" && (action == "resume" || action == "next"))
            {
                next = ResolveBookmark(out int saved, out int page) ? Reading(saved, page) : Reading(0, 0);
            }
            else if (action == "prev")
            {
                next.Auto = false;
                if (Step == "explain")
                {
                    next.Step = "quiz";
                    next.Answer = -1;
                }
                else if (Step == "quiz")
                {
                    next.Step = "read";
                }
                else if (Step == "end" || Page > 0)
                {
                    next = Reading(Num, Step == "end" ? Page : Page - 1);
                }
                else if (Num > 0)
                {
                    next = Reading(Num - 1, Lessons[Num - 1].pages.Length - 1);
                }
                else if (Step == "read")
                {
                    next.Step = "home";
                }
                else
                {
                    return false;
                }
            }
            else if (Step == "home" || Step == "end")
            {
                return false;
            }
            else if (action == "auto")
            {
                next.Auto = !Auto;
            }
            else if (action == "note" || action == "zoom")
            {
                next.Over = action;
            }
            else if (Step == "quiz" && (action == "ans0" || action == "ans1"))
            {
                next.Answer = action == "ans0" ? 0 : 1;
                next.Step = "explain";
            }
            else if (Step == "quiz" ? action == "skip" : action == "next")
            {
                // 答题后和跳过题目都汇入下一讲，最后一讲进入结尾并清除续读书签。
                if (Step == "read" && Page + 1 < Current.pages.Length)
                {
                    next.Slide++;
                }
                else if (Step == "read" && Current.quiz != null)
                {
                    next.Step = "quiz";
                }
                else if (Num + 1 < Lessons.Length)
                {
                    next = Reading(Num + 1, 0, Auto);
                }
                else
                {
                    next.Step = "end";
                    next.Auto = false;
                }
            }
            else
            {
                return false;
            }
            return true;
        }

        /// <summary>在可操作的前台读秒。只接收单次按键，避免按住方向键连续触发多次加载。</summary>
        private void Update()
        {
            if (!_ready || _paused || _unfocused || _flow.IsTransitioning || RevUI.TopOf(RevUILayer.Top) != null)
            {
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Act(Over.Length != 0 ? "back" : Step == "home" ? "exit" : "home");
            }
            else if (Input.GetKeyDown(KeyCode.LeftArrow))
            {
                Act(Over == "bare" ? "bgprev" : "prev");
            }
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Space))
            {
                Act(Over == "bare" ? "bgnext" : "next");
            }
            else if (Auto && (_remaining -= Mathf.Min(Time.unscaledDeltaTime, .25f)) <= 0f)
            {
                Act(Step == "quiz" ? (Current.quiz.right == 0 ? "ans0" : "ans1") : "next");
            }
        }

        /// <summary>安卓切到后台后停表，重新进入时保留尚未消耗的时间。</summary>
        private void OnApplicationPause(bool paused)
        {
            _paused = paused;
        }

        /// <summary>在网页和桌面切换窗口时暂停自动阅读。</summary>
        private void OnApplicationFocus(bool focused)
        {
            _unfocused = !focused;
        }
    }
}
