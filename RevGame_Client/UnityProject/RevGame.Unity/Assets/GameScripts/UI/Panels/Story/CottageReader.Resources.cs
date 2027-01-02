using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>同版讲稿和讲板共用小屋分包。阅读期间只持有正在用的背景和讲板，归还时先释放画面引用。</summary>
    internal sealed partial class CottageReader
    {
        /// <summary>美术和正文统一使用这个逻辑目录，入口必须先通过 Cottage 分组检查。</summary>
        internal const string ContentRoot = "CottageLecture";
        /// <summary>讲稿、提问和收尾使用的现有差分。07 的资源名沿用旧版命名。</summary>
        private static readonly int[] PortraitIds = { 1, 2, 3, 5, 7, 11, 18, 19, 23 };
        /// <summary>本会话每本图集只借一次，同图集的几张表情共享像素。</summary>
        private readonly Dictionary<string, GameSpriteAtlasService.ScopedAtlasLease> _atlases = new();
        /// <summary>每种表情只克隆一次精灵，离场时由读本销毁。</summary>
        private readonly Dictionary<int, Sprite> _portraits = new();
        /// <summary>控件和正在展示的画面按逻辑名去重。准备下一页时短暂保留上一页。</summary>
        private readonly Dictionary<string, RevResLease> _pictures = new(StringComparer.Ordinal);
        /// <summary>每页使用的背景和讲板名。控件贯穿整本，只有这两项随页归还。</summary>
        private string _backgroundName;
        /// <summary>封面、目录和风景预览不需要讲板，届时为空。</summary>
        private string _boardName;
        /// <summary>首屏加载后继续使用项目中文字库，切回大厅时归还。</summary>
        private RevResLease _fontLease;
        /// <summary>只在开始创建视图后调用其清理回调。</summary>
        private bool _viewStarted;
        /// <summary>正文和按钮共用的项目字体。</summary>
        private Font ReaderFont => _fontLease.Handle.Get<Font>();

        /// <summary>首屏准备与过场共用取消令牌。按批次预取共用资源，失败由流程统一关页。</summary>
        internal async RevTask PrepareAsync(RevCancellationToken token)
        {
            token.Register(Close);
            token.ThrowIfCancelled();
            using var book = RevResManager.LoadOwnedAsync(ContentRoot, "Book", typeof(TextAsset), nameof(CottageReader), group: RevResGroup.Scene);
            _fontLease = RevResManager.LoadOwnedAsync("Fonts/CJK", "NotoSansCJKsc-Bold", typeof(Font), nameof(CottageReader), group: RevResGroup.UI);
            FrontFrameTrace.Mark("cottageResources");
            RequestPicture("Bg0");
            for (int i = 0; i < StaticTextures.Length; i++)
            {
                if (i % 3 == 0)
                {
                    await RevTask.Yield();
                    token.ThrowIfCancelled();
                    if (_closed)
                    {
                        throw new OperationCanceledException();
                    }
                }
                RequestPicture(StaticTextures[i]);
            }
            var service = RevServices.GetRequired<GameSpriteAtlasService>();
            foreach (int id in PortraitIds)
            {
                string atlas = AtlasName(id);
                if (!_atlases.ContainsKey(atlas))
                {
                    _atlases.Add(atlas, service.AcquireScopedAtlas(atlas));
                }
            }

            await WaitAsync(book, "Book");
            ReadBook(book.Handle.Get<TextAsset>().text);
            await WaitAsync(_fontLease, "NotoSansCJKsc-Bold");
            foreach (string name in StaticTextures)
            {
                await WaitAsync(_pictures[name], name);
            }
            foreach (var lease in _atlases.Values)
            {
                await lease.WaitReadyAsync();
                token.ThrowIfCancelled();
            }
            for (int i = 0; i < PortraitIds.Length; ++i)
            {
                if (i % 3 == 0)
                {
                    await RevTask.Yield();
                    token.ThrowIfCancelled();
                    if (_closed)
                    {
                        throw new OperationCanceledException();
                    }
                }
                int id = PortraitIds[i];
                _portraits.Add(id, _atlases[AtlasName(id)].GetPackedSprite(SpriteName(id)));
            }
            FrontFrameTrace.Mark("cottagePortraits");
            if (!ResolveBookmark(out _, out _))
            {
                _bookmark.Set(0);
            }
            await PresentAsync(_position);
            _ready = true;
        }

        /// <summary>先校验目录、图名、表情和题目，避免损坏的一页让读者在中途卡死。</summary>
        private void ReadBook(string json)
        {
            Lessons = JsonUtility.FromJson<Book>(json)?.lessons;
            if (Lessons == null || Lessons.Length != 15)
            {
                throw new InvalidOperationException("小屋讲稿目录不完整");
            }
            for (int i = 0; i < Lessons.Length; i++)
            {
                Lesson lesson = Lessons[i];
                if (lesson == null || string.IsNullOrWhiteSpace(lesson.title) || lesson.bg < 0 || lesson.bg > 3 ||
                    lesson.pages == null || lesson.pages.Length == 0 || lesson.pages.Length > 65535)
                {
                    throw new InvalidOperationException("讲稿缺少正文或背景，第 " + (i + 1) + " 讲");
                }
                foreach (Slide page in lesson.pages)
                {
                    if (page == null || string.IsNullOrWhiteSpace(page.text) || string.IsNullOrWhiteSpace(page.lines) ||
                        page.seconds < 1 || Array.IndexOf(PortraitIds, page.face) < 0 || string.IsNullOrWhiteSpace(page.board) ||
                        (!page.board.StartsWith("Board", StringComparison.Ordinal) && Array.IndexOf(StaticTextures, page.board) < 0))
                    {
                        throw new InvalidOperationException("讲稿页内容不完整，第 " + (i + 1) + " 讲");
                    }
                }
                // Unity 反序列化缺少的内嵌对象时可能给出空实例。没有题目的讲次不进入答题态。
                Quiz quiz = lesson.quiz;
                if (quiz == null || (string.IsNullOrEmpty(quiz.q) && (quiz.choices == null || quiz.choices.Length == 0)))
                {
                    lesson.quiz = null;
                }
                else if (string.IsNullOrWhiteSpace(quiz.q) || quiz.choices?.Length != 2 || quiz.why?.Length != 2 ||
                    quiz.right < 0 || quiz.right > 1 || Array.Exists(quiz.why, string.IsNullOrWhiteSpace) ||
                    Array.Exists(quiz.choices, string.IsNullOrWhiteSpace))
                {
                    throw new InvalidOperationException("小测缺少答案或讲解，第 " + (i + 1) + " 讲");
                }
            }
        }

        /// <summary>沿用原图资源名，避免给同一张立绘再生成一份素材。</summary>
        private static string SpriteName(int id)
        {
            return id == 7 ? "GalYaya_07" : "YayaExpression_" + id.ToString("00");
        }

        /// <summary>与项目图集构建工具使用同一份归属表。</summary>
        private static string AtlasName(int id)
        {
            return YayaPortraitGroups.AtlasFor("Art/Characters/Yaya/Expressions/" + SpriteName(id));
        }

        /// <summary>取得已经准备好的原画精灵，视图只借用，不能自行销毁。</summary>
        private Sprite Portrait(int id)
        {
            return _portraits[id];
        }

        /// <summary>视图只在素材就绪后重绘，绘制过程无需发起额外加载。</summary>
        private Texture2D Texture(string name)
        {
            return _pictures[name].Handle.Get<Texture2D>();
        }

        /// <summary>多个页面使用同名画面时复用已有租约，静态互动图也经过这条入口。</summary>
        private RevResLease RequestPicture(string name)
        {
            if (!_pictures.TryGetValue(name, out var lease))
            {
                lease = RevResManager.LoadOwnedAsync(ContentRoot, name, typeof(Texture2D), nameof(CottageReader), group: RevResGroup.Scene);
                _pictures.Add(name, lease);
            }
            return lease;
        }

        /// <summary>等资源系统真正交出可用对象。取消与加载失败分开处理，错误附带实际资源名。</summary>
        private async RevTask WaitAsync(RevResLease lease, string name)
        {
            float deadline = Time.realtimeSinceStartup + 30f;
            while (!_closed && lease.Handle.IsLoading)
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    throw new TimeoutException("小屋资源等待超时 " + name);
                }
                await RevTask.Yield();
            }
            if (_closed)
            {
                throw new OperationCanceledException();
            }
            if (!lease.IsReady || lease.Handle.Content == null)
            {
                throw new InvalidOperationException("小屋资源不可用 " + name + "，" + lease.Handle.ErrorReason);
            }
        }

        /// <summary>翻页期间拒绝重入。加载失败保留原页和书签，停下自动阅读，允许再次点击。</summary>
        private async RevTask ShowAsync(Position next)
        {
            _ready = false;
            try
            {
                await PresentAsync(next);
                _pageError = "";
            }
            catch (Exception error)
            {
                if (!_closed)
                {
                    _position.Auto = false;
                    _pageError = error.Message;
                    RevLog.Exception(error, "小屋翻页失败", "RevGame");
                    ShowPageError();
                }
            }
            finally
            {
                _ready = !_closed;
            }
        }

        /// <summary>先发出两张新图的请求，再更新位置、控件和书签。无论成功失败，最后仅回收没有上屏的图。</summary>
        private async RevTask PresentAsync(Position next)
        {
            Lesson lesson = Lessons[next.Lesson];
            bool cover = next.Step == "home" || next.Step == "end" || next.Over == "index";
            int bg = next.Over == "bare" ? next.Land : cover ? 0 : lesson.bg;
            string background = "Bg" + bg;
            string board = cover || next.Over == "bare" ? null : lesson.pages[next.Slide].board;
            string previousBackground = _backgroundName;
            string previousBoard = _boardName;
            try
            {
                var scene = RequestPicture(background);
                var panel = board == null ? null : RequestPicture(board);
                await WaitAsync(scene, background);
                if (panel != null)
                {
                    await WaitAsync(panel, board);
                }
                if (_closed)
                {
                    return;
                }
                // 同页更新实验或自动阅读按钮时保持画面稳定，只为实际翻页和新浮层入场。
                bool reveal = !_viewStarted || Step != next.Step || Over != next.Over ||
                    Num != next.Lesson || Page != next.Slide;
                _position = next;
                _backgroundName = background;
                _boardName = board;
                _viewStarted = true;
                await RenderAsync(reveal);
                if (_closed)
                {
                    return;
                }
                FrontFrameTrace.Mark("cottagePage");
                if (reveal)
                {
                    string kind = Over == "index" || Over == "note" ? "sheet" :
                        Over == "zoom" || Step == "end" ? "dialog" : Step == "home" ? "page" : "talk";
                    FrontMotion.Enter(_sheet.transform, kind);
                }
                else
                {
                    ButtonFeedback.AttachTree(_sheet.transform);
                }

                // 独立预览画面不改变阅读进度，读到结尾时清掉旧书签。
                if (Step == "read" && Over.Length == 0)
                {
                    _bookmark.Set((Num << 16) | (Page + 1));
                }
                else if (Step == "end")
                {
                    _bookmark.Set(0);
                }
                _remaining = Step == "quiz" ? 23f : Step == "explain"
                    ? Mathf.Ceil(Current.quiz.why[Answer].Length * 60f / 175f + 2.5f) : Entry.seconds;
            }
            finally
            {
                Retire(previousBackground);
                Retire(previousBoard);
                Retire(background);
                Retire(board);
            }
        }

        /// <summary>翻页后只留控件、当前背景与讲板。重复归还和静态图名不会影响正在使用的资源。</summary>
        private void Retire(string name)
        {
            if (name != null && name != _backgroundName && name != _boardName && Array.IndexOf(StaticTextures, name) < 0 &&
                _pictures.TryGetValue(name, out var lease))
            {
                _pictures.Remove(name);
                lease.Dispose();
            }
        }

        /// <summary>缺图时直接在原页面提示重试，不再请求额外的提示面板或分包。</summary>
        private void ShowPageError()
        {
            var node = new GameObject("PageError", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text)) { layer = gameObject.layer };
            var label = node.GetComponent<Text>();
            label.rectTransform.SetParent(transform, false);
            label.rectTransform.sizeDelta = new Vector2(800, 80);
            label.raycastTarget = false;
            label.alignment = TextAnchor.MiddleCenter;
            label.font = ReaderFont;
            label.fontSize = 32;
            label.text = "这页没能打开，请重试或返回大厅";
            node.AddComponent<Outline>().effectColor = Color.black;
            Destroy(node, 3f);
        }

        /// <summary>流程离场、首屏取消或初始化失败时立即关掉输入并回收，根节点交回创建它的场景流程销毁。</summary>
        internal void Close()
        {
            if (!_closed)
            {
                gameObject.SetActive(false);
                ReleaseSession();
            }
        }

        /// <summary>宿主被外部场景生命周期销毁时也执行同一份收尾。</summary>
        private void OnDestroy()
        {
            ReleaseSession();
        }

        /// <summary>控制器先解除绘制引用，随后按精灵副本、图集、独立资源和书签的顺序归还。</summary>
        private void ReleaseSession()
        {
            if (_closed)
            {
                return;
            }
            _closed = true;
            _ready = false;
            if (_viewStarted)
            {
                ReleaseView();
            }
            foreach (var sprite in _portraits.Values)
            {
                Destroy(sprite);
            }
            _portraits.Clear();
            foreach (var lease in _atlases.Values)
            {
                lease.Dispose();
            }
            _atlases.Clear();
            foreach (var lease in _pictures.Values)
            {
                lease.Dispose();
            }
            _pictures.Clear();
            _fontLease?.Dispose();
            _bookmark?.Dispose();
        }
    }
}
