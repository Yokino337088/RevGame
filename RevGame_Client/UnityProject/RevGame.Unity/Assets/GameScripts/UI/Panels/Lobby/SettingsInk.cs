using RevGame.Patches;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>用图集切片显示山景、按钮和棋子。只有制作素材或旧包缺图时才生成原始矢量。</summary>
    [ExecuteAlways, RequireComponent(typeof(CanvasRenderer))]
    public sealed partial class SettingsInk : Image
    {
        /// <summary>控件外观，四种开关分别使用独立图标。</summary>
        public enum Style
        {
            /// <summary>象牙白内容卡。</summary>
            Paper,
            /// <summary>共用青瓷底板与远山装饰。</summary>
            Landscape,
            /// <summary>关闭按钮。</summary>
            Close,
            /// <summary>音量空轨道与填充。</summary>
            Track,
            /// <summary>滑杆拖动的棋子。</summary>
            Knob,
            /// <summary>音量百分比浅色底。</summary>
            Badge,
            /// <summary>音乐音符。</summary>
            Music,
            /// <summary>扬声器与声波。</summary>
            Speaker,
            /// <summary>静音扬声器。</summary>
            Mute,
            /// <summary>章节重播。</summary>
            Replay,
            /// <summary>显示器。</summary>
            Monitor,
            /// <summary>试听。</summary>
            Play,
            /// <summary>玉色或未选中的按钮。</summary>
            Choice,
            /// <summary>强调操作。</summary>
            Gold,
            /// <summary>滑动开关。</summary>
            Switch,
            /// <summary>黑白棋子。</summary>
            Stones,
            /// <summary>山景。</summary>
            Mountain,
            /// <summary>星光。</summary>
            Star,
            /// <summary>伤害字。</summary>
            Number,
            /// <summary>震动。</summary>
            Shake,
            /// <summary>同步。</summary>
            Sync,
            /// <summary>分隔线。</summary>
            Rule,
            /// <summary>远征山旗。</summary>
            Campaign,
            /// <summary>无尽沙漏。</summary>
            Hourglass,
            /// <summary>对战双子。</summary>
            Match,
            /// <summary>退出门扉。</summary>
            Exit,
            /// <summary>开源代码。</summary>
            Source,
            /// <summary>标题黑白棋纹章。</summary>
            Crest,
            /// <summary>大厅设置入口。</summary>
            Gear,
            /// <summary>鸦鸦的收藏册。</summary>
            Album,
            /// <summary>小屋剧情。</summary>
            Cottage,
            /// <summary>网页回看序章。</summary>
            Opening,
            /// <summary>网页重玩教学。</summary>
            Tutorial,
            /// <summary>选关推荐入口。</summary>
            Recommended,
            /// <summary>可挑战的章节。</summary>
            Ready,
            /// <summary>已通关的章节。</summary>
            Cleared,
            /// <summary>尚未解锁的章节。</summary>
            Locked,
            /// <summary>选关回到大厅。</summary>
            Back,
            /// <summary>选关提示衬底。</summary>
            Note,
            /// <summary>选章确认的山景底板和棋子纹章。</summary>
            EntryFrame,
            /// <summary>通用确认卡片，选中态为大厅告别主题。</summary>
            Dialog,
            /// <summary>无尽资源的沙漏。</summary>
            DownloadEndless,
            /// <summary>回忆资源的书册。</summary>
            DownloadMemories,
            /// <summary>小屋资源的房子。</summary>
            DownloadCottage,
            /// <summary>下载箭头。</summary>
            DownloadArrow,
            /// <summary>已安装标记。</summary>
            DownloadDone
        }

        /// <summary>由创建方指定的图形种类。</summary>
        [SerializeField] private Style _style;
        /// <summary>首次配置需要设置命中状态，后续相同外观复用已生成的网格。</summary>
        private bool _configured;
        /// <summary>控件当前是否点亮。</summary>
        [SerializeField] private bool _selected;
        /// <summary>轮廓深色墨线。</summary>
        private static readonly Color Ink = new Color32(22, 68, 61, 255);
        /// <summary>青玉描边。</summary>
        private static readonly Color Jade = new Color32(24, 112, 95, 255);
        /// <summary>纸张高光。</summary>
        private static readonly Color Cream = new Color32(255, 251, 234, 255);
        /// <summary>金色装饰。</summary>
        private static readonly Color Amber = new Color32(244, 177, 67, 255);

        /// <summary>已装配的图片交给 Image 管理图集晚绑定；无图片的制作网格使用白色纹理。</summary>
        public override Texture mainTexture => sprite != null && sprite.texture != null ? base.mainTexture : Texture2D.whiteTexture;

        /// <summary>静态图形不拦截点按；按钮仅在选中变化时标脏。</summary>
        public void Configure(Style style, bool selected = false)
        {
            if (_configured && _style == style && _selected == selected)
            {
                return;
            }
            _configured = true;
            _style = style;
            _selected = selected;
            BindPicture(GetComponentInParent<JadePalette>(true));
            raycastTarget = style == Style.Choice || style == Style.Gold || style == Style.Close;
            SetVerticesDirty();
        }

        /// <summary>每次切换状态只读取本页切片，沿用 Image 的延迟图集绑定与材质更新。</summary>
        internal void BindPicture(JadePalette palette)
        {
            if (palette != null)
            {
                sprite = palette.Read(_style, _selected);
            }
        }

        /// <summary>小图标保留设计尺寸，整幅入口图等比居中，长条按切片边距延展中段。</summary>
        private void PopulatePicture(VertexHelper vh)
        {
            vh.Clear();
            Rect area = rectTransform.rect;
            Vector4 border = sprite.border;
            Vector2 original = sprite.rect.size;
            if (_style is Style.Crest or Style.Stones or Style.Music or Style.Mute or Style.Replay or Style.Play
                or Style.Number or Style.Shake or Style.Sync or Style.Mountain or Style.Star or Style.Monitor or Style.Speaker)
            {
                area = new Rect(-original * .5f, original);
            }
            else
            {
                area = new Rect(area.min - Vector2.one * 10, area.size + Vector2.one * 20);
            }
            // 轨道的点击面比可见进度更高，填充和空轨仍使用相同的中线与像素厚度。
            if (_style == Style.Track)
            {
                area.y = -original.y * .5f;
                area.height = original.y;
            }
            // 大厅入口把圆章、箭头和边框烘在同一张图上。按最终布局等比适配，不改变文字和点击框。
            if (_style is Style.Back or Style.Campaign or Style.Hourglass or Style.Match or Style.Exit or Style.Source
                or Style.Album or Style.Cottage or Style.Opening or Style.Tutorial or Style.Switch or Style.Close)
            {
                float scale = Mathf.Min(area.width / original.x, area.height / original.y);
                area = new Rect(-original * (.5f * scale), original * scale);
            }
            // 普通确认卡的金边和山景留在边缘。退出插画有整幅夕阳，保持其原有独立布局。
            if (_style == Style.Dialog && !_selected && original.x >= 100 && original.y >= 100)
            {
                border = new Vector4(32, 48, 32, 32);
            }
            // 星标处于按钮左侧中线，纵向切片会压扁它。上下整幅等比缩放，仅左右之间的直边改变宽度。
            Vector4 displayBorder = border;
            if (_style == Style.Choice)
            {
                border = new Vector4(44, 0, 37, 0);
                // 在切片网格展开前算一次缩放。源像素和顶点生成仍由此控件持有。
                float scale = GameRulesPatch.ChoiceScale(area.height, original.y);
                displayBorder = border * (scale > 0f && scale <= 16f ? scale : area.height / original.y);
            }
            else if (_style == Style.Paper)
            {
                // 设置行原图的内圆角接近短行高度的三分之一。保留所有源边距，等比收紧四角与下沿。
                // 传入单位边距，四个方向共用一个结果，避免逐顶点调用补丁。
                float ratio = GameRulesPatch.PanelBorder(1f);
                displayBorder = border * (ratio > 0f && ratio <= 1f ? ratio : .70f);
            }
            Vector4 uv = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
            bool sliced = border != Vector4.zero;
            int count = sliced ? 4 : 2;
            for (int row = 0; row < count; row++)
            {
                for (int col = 0; col < count; col++)
                {
                    float x = SlicePosition(col, count, area.width, displayBorder.x, displayBorder.z);
                    float y = SlicePosition(row, count, area.height, displayBorder.y, displayBorder.w);
                    float u = SlicePosition(col, count, original.x, border.x, border.z) / original.x;
                    float v = SlicePosition(row, count, original.y, border.y, border.w) / original.y;
                    int i = vh.currentVertCount;
                    vh.AddVert(area.min + new Vector2(x, y), color, new Vector2(Mathf.Lerp(uv.x, uv.z, u), Mathf.Lerp(uv.y, uv.w, v)));
                    if (row > 0 && col > 0)
                    {
                        vh.AddTriangle(i - count - 1, i - 1, i);
                        vh.AddTriangle(i, i - count, i - count - 1);
                    }
                }
            }
        }

        /// <summary>两端固定像素，窄按钮等比收缩边界，防止中间片翻转。</summary>
        private static float SlicePosition(int index, int count, float length, float start, float end)
        {
            if (index == 0 || index == count - 1)
            {
                return index == 0 ? 0 : length;
            }
            float scale = Mathf.Min(1, length / Mathf.Max(1, start + end));
            return index == 1 ? start * scale : length - end * scale;
        }

#if UNITY_EDITOR
        /// <summary>只在隔离的编辑器副本把原始矢量网格交给素材生成器，正式图集不会被反向采样。</summary>
        public void GenerateSource(Mesh target, RectTransform window)
        {
            _previewFrame = window;
            using var vertices = new VertexHelper();
            OnPopulateMesh(vertices);
            vertices.FillMesh(target);
        }
#endif

        /// <summary>在中心锚点坐标系内绘制，图标均为矢量，可以跟随安全区缩放。</summary>
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            if (sprite != null && sprite.texture != null)
            {
                PopulatePicture(vh);
                return;
            }
            vh.Clear();
            Vector2 size = rectTransform.rect.size;
            Vector2 origin = Vector2.zero;
            switch (_style)
            {
                case Style.Dialog:
                    DrawDialog(vh, size);
                    break;
                case Style.EntryFrame:
                    DrawEntryFrame(vh, size);
                    break;
                case Style.Recommended:
                case Style.Ready:
                case Style.Cleared:
                case Style.Locked:
                    DrawChapter(vh, size);
                    break;
                case Style.Back:
                case Style.Note:
                    DrawChapterNavigation(vh, size);
                    break;
                case Style.Crest:
                    DrawCrest(vh);
                    break;
                case Style.Gear:
                    DrawGear(vh, size);
                    break;
                case Style.Album:
                case Style.Cottage:
                case Style.Opening:
                case Style.Tutorial:
                    DrawStoryEntry(vh, size);
                    break;
                case Style.Campaign:
                case Style.Hourglass:
                case Style.Match:
                case Style.Exit:
                case Style.Source:
                    DrawLobby(vh, size);
                    break;
                case Style.Landscape:
                    DrawLandscape(vh, size);
                    break;
                case Style.Paper:
                    Box(vh, Vector2.down * 3, size, 23, new Color32(79, 117, 97, 29), rim: 5);
                    Box(vh, origin, size, 23, new Color32(255, 255, 255, 240), rim: 3);
                    Box(vh, origin, size - Vector2.one * 3, 22, new Color32(255, 253, 243, 255));
                    break;
                case Style.Gold:
                case Style.Choice:
                    bool gold = _style == Style.Gold;
                    Color edge = gold ? new Color32(197, 124, 42, 255) : _selected ? Ink : new Color32(196, 173, 128, 255);
                    Color fill = gold ? new Color32(255, 197, 92, 255) : _selected ? Jade : new Color32(255, 241, 204, 255);
                    Box(vh, Vector2.down * 2, size, 17, edge, rim: 6);
                    Box(vh, Vector2.up, size - Vector2.one * 2, 16, fill, Color.Lerp(fill, Color.white, gold ? .32f : .09f));
                    Line(vh, -size.x / 2 + 18, size.y / 2 - 4, size.x / 2 - 18, size.y / 2 - 4, 1.5f,
                        new Color(1f, 1f, .96f, _selected ? .28f : .85f));
                    if (_selected)
                    {
                        Spark(vh, new Vector2(-size.x / 2 + 21, 0), 8, Amber);
                    }
                    break;
                case Style.Close:
                    Disc(vh, 0, -2, 31, new Color32(123, 161, 138, 255));
                    Disc(vh, 0, 1, 30, Cream);
                    Line(vh, -10, -9, 10, 11, 4, Jade);
                    Line(vh, -10, 11, 10, -9, 4, Jade);
                    break;
                case Style.Switch:
                    Box(vh, origin, size, size.y / 2, _selected ? Jade : new Color32(153, 172, 159, 255));
                    Box(vh, origin, size - Vector2.one * 3, size.y / 2 - 1.5f,
                        _selected ? Jade : new Color32(182, 197, 183, 255));
                    Disc(vh, _selected ? 22 : -22, -1, 19, new Color32(29, 62, 49, 85));
                    Disc(vh, _selected ? 22 : -22, 1, 18, Cream);
                    if (_selected)
                    {
                        Line(vh, -30, 0, -24, -6, 4, Cream);
                        Line(vh, -24, -6, -13, 7, 4, Cream);
                    }
                    break;
                case Style.Track:
                    Box(vh, origin, new Vector2(size.x, 16), 8,
                        _selected ? Jade : new Color32(221, 230, 215, 255),
                        _selected ? new Color32(61, 163, 135, 255) : new Color32(203, 219, 204, 255));
                    break;
                case Style.Knob:
                    Disc(vh, 0, -2, 21, new Color32(32, 85, 70, 80));
                    Disc(vh, 0, 0, 20, Jade);
                    Disc(vh, 0, 0, 17, Cream);
                    Disc(vh, 0, 0, 8, Amber);
                    Disc(vh, -2, 3, 3, new Color32(255, 228, 157, 255));
                    break;
                case Style.Badge:
                    Box(vh, origin, size, size.y / 2, new Color32(225, 241, 228, 255));
                    break;
                case Style.Music:
                    Disc(vh, -11, -10, 7, Jade);
                    Disc(vh, 10, -5, 7, Jade);
                    Line(vh, -6, -10, -6, 12, 4, Jade);
                    Line(vh, 15, -5, 15, 17, 4, Jade);
                    Line(vh, -8, 10, 17, 15, 6, Jade);
                    Spark(vh, new Vector2(-16, 13), 6, Amber);
                    break;
                case Style.Mute:
                case Style.Speaker:
                    Box(vh, new Vector2(-13, 0), new Vector2(12, 16), 3, Jade);
                    Triangle(vh, new Vector2(-17, 0), new Vector2(1, 16), new Vector2(1, -16), Jade);
                    if (_style == Style.Mute)
                    {
                        Line(vh, 8, 6, 20, -6, 4, Jade);
                        Line(vh, 8, -6, 20, 6, 4, Jade);
                    }
                    else
                    {
                        Arc(vh, 11, -40, 40, Jade);
                        Arc(vh, 19, -40, 40, new Color32(215, 145, 38, 255));
                    }
                    break;
                case Style.Replay:
                    Arc(vh, 15, 150, 460, Jade);
                    Triangle(vh, new Vector2(-18, 18), new Vector2(-17, 2), new Vector2(-3, 7), Jade);
                    Triangle(vh, new Vector2(-4, 7), new Vector2(7, 0), new Vector2(-4, -7), Jade);
                    break;
                case Style.Play:
                    Triangle(vh, new Vector2(-7, 12), new Vector2(11, 0), new Vector2(-7, -12), Jade);
                    break;
                case Style.Monitor:
                    Box(vh, Vector2.up * 3, new Vector2(40, 29), 5, Jade);
                    Box(vh, Vector2.up * 3, new Vector2(32, 21), 2, Cream);
                    Line(vh, 0, -10, 0, -17, 4, Jade);
                    Line(vh, -11, -17, 11, -17, 4, Jade);
                    break;
                case Style.Rule:
                    Color rule = new Color32(134, 155, 126, 135);
                    Line(vh, -size.x / 2, 0, -12, 0, 1.5f, rule);
                    Line(vh, 12, 0, size.x / 2, 0, 1.5f, rule);
                    Spark(vh, origin, 8, new Color32(206, 149, 60, 255));
                    break;
                case Style.Stones:
                    Disc(vh, -9, 6, 23, Ink);
                    Disc(vh, -15, 13, 7, new Color32(101, 125, 108, 255));
                    Disc(vh, 12, -8, 22, Ink);
                    Disc(vh, 12, -8, 19, Cream);
                    Disc(vh, 7, -2, 6, Color.white);
                    Spark(vh, new Vector2(22, 21), 10, new Color32(182, 106, 31, 255));
                    break;
                case Style.Mountain:
                    Disc(vh, 10, 12, 5, new Color32(203, 120, 37, 255));
                    Line(vh, -18, -11, -5, 12, 4, Jade);
                    Line(vh, -5, 12, 8, -11, 4, Jade);
                    Line(vh, 2, -1, 9, 6, 4, Jade);
                    Line(vh, 9, 6, 18, -11, 4, Jade);
                    Line(vh, -19, -12, 19, -12, 4, Jade);
                    break;
                case Style.Star:
                    Spark(vh, new Vector2(-4, 1), 18, Jade);
                    Spark(vh, new Vector2(12, 11), 7, new Color32(195, 117, 28, 255));
                    Spark(vh, new Vector2(10, -9), 6, Jade);
                    break;
                case Style.Number:
                    for (int i = -1; i <= 1; i += 2)
                    {
                        Line(vh, -16, 6*i, 16, 6*i, 4, Jade);
                        Line(vh, 6*i - 3, -16, 6*i + 3, 16, 4, Jade);
                    }
                    break;
                case Style.Shake:
                    for (int i = -2; i <= 2; i++)
                    {
                        float h = 17 - Mathf.Abs(i)*5;
                        Line(vh, 8*i, -h, 8*i, h, 4, Jade);
                    }
                    break;
                case Style.Sync:
                    Line(vh, -16, 7, 15, 7, 4, Jade);
                    Line(vh, 7, 15, 16, 6, 4, Jade);
                    Line(vh, 16, -7, -15, -7, 4, Jade);
                    Line(vh, -7, -15, -16, -6, 4, Jade);
                    break;
            }
        }

        /// <summary>用固定设计坐标画一枚青瓷面板，远山收在页签右侧与下沿，给文字留出干净的底色。</summary>
        private static void DrawLandscape(VertexHelper vh, Vector2 size)
        {
            Box(vh, Vector2.down * 7, size + Vector2.one * 3, 44, new Color32(6, 42, 40, 115), rim: 12);
            Box(vh, Vector2.zero, size, 42, new Color32(36, 106, 91, 255), new Color32(119, 175, 147, 255), rim: 7);
            Box(vh, Vector2.zero, size - Vector2.one * 11, 37, new Color32(230, 195, 124, 255), Cream, 4);
            Box(vh, Vector2.zero, size - Vector2.one * 16, 34, new Color32(220, 235, 215, 255), new Color32(255, 248, 222, 255));

            // 暖阳与流云穿插在页签和关闭钮之间，山脚在分隔线上方淡出。
            Disc(vh, 376, 344, 26, new Color32(252, 198, 102, 210));
            Box(vh, new Vector2(351, 348), new Vector2(65, 6), 3, new Color32(255, 253, 237, 226));
            Box(vh, new Vector2(410, 337), new Vector2(49, 5), 2, Cream);
            Ridge(vh, 284, 467, 275, 50, new Color32(148, 197, 167, 190), 1);
            Ridge(vh, 278, 468, 273, 34, new Color32(73, 148, 125, 183), 3);
            Spark(vh, new Vector2(327, 360), 6, Amber);
            Spark(vh, new Vector2(420, 366), 4, Amber);
            Ridge(vh, -561, -103, -397, 42, new Color32(106, 174, 143, 91), 2);
            Ridge(vh, -557, 145, -397, 38, new Color32(76, 153, 130, 112), 0);
            Ridge(vh, 192, 558, -397, 37, new Color32(80, 160, 134, 84), 4);
        }

        /// <summary>一条三角带构成渐隐山脊，两端宽度收零，避免越过圆角边框。</summary>
        private static void Ridge(VertexHelper vh, float left, float right, float bottom, float height, Color tint, int phase)
        {
            Color fade = tint;
            fade.a = 0;
            for (int i = 0; i <= 72; i++)
            {
                float t = i / 72f;
                float x = Mathf.Lerp(left, right, t);
                float h = (.7f + .24f * Mathf.Cos(t * 18 + phase) + .06f * Mathf.Sin(t * 39)) * Mathf.Sin(Mathf.PI * t);
                int n = vh.currentVertCount;
                Point(vh, new Vector2(x, bottom), fade);
                Point(vh, new Vector2(x, bottom + height * h), tint);
                if (i != 0)
                {
                    vh.AddTriangle(n - 2, n - 1, n);
                    vh.AddTriangle(n, n - 1, n + 1);
                }
            }
        }

        /// <summary>使用相同宽度的线段画出声波与回转箭头。</summary>
        private static void Arc(VertexHelper vh, float radius, float from, float to, Color color)
        {
            // 相邻弧段共用端点，较小的扬声器图标不会露出断口。
            for (int i = 0; i <= 24; i++)
            {
                float a = Mathf.Lerp(from, to, i / 24f) * Mathf.Deg2Rad;
                Vector2 normal = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                int start = vh.currentVertCount;
                Point(vh, normal * (radius - 2), color);
                Point(vh, normal * (radius + 2), color);
                if (i > 0)
                {
                    vh.AddTriangle(start - 2, start, start - 1);
                    vh.AddTriangle(start - 1, start, start + 1);
                }
            }
        }

        /// <summary>为播放箭头和扬声器补充实心三角形。</summary>
        private static void Triangle(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            int start = vh.currentVertCount;
            Point(vh, a, color);
            Point(vh, b, color);
            Point(vh, c, color);
            vh.AddTriangle(start, start + 1, start + 2);
        }

        /// <summary>顶点色和按钮的原生 ColorTint 使用同一绘制通道。</summary>
        private static void Point(VertexHelper vh, Vector2 p, Color tint)
        {
            vh.AddVert(p, tint, Vector2.zero);
        }

        /// <summary>同一个圆角矩形也可画圆形旋钮。</summary>
        private static void Disc(VertexHelper vh, float x, float y, float radius, Color tint)
        {
            Box(vh, new Vector2(x,y), Vector2.one * radius * 2, radius, tint);
        }

        /// <summary>圆角轮廓按高度插值，外沿增加一个透明像素，缩放时柔化锯齿。</summary>
        private static void Box(VertexHelper vh, Vector2 center, Vector2 size, float radius, Color tint, Color? top = null, float rim = 0)
        {
            int start = vh.currentVertCount;
            Color light = top ?? tint;
            // 大底板、卡片和按钮的外圈只画窄边，避免多层全幅底色被内层遮住。
            if (rim == 0)
            {
                Point(vh, center, Color.Lerp(tint, light, .5f));
            }
            Vector2 half = size * .5f - Vector2.one * radius;
            const int Segments = 9;
            const int Count = (Segments + 1) * 4;
            for (int quadrant = 0; quadrant < 4; quadrant++)
            {
                Vector2 corner = new Vector2(quadrant == 0 || quadrant == 3 ? half.x : -half.x, quadrant < 2 ? half.y : -half.y);
                for (int i = 0; i <= Segments; i++)
                {
                    float a = (quadrant + (float)i / Segments) * Mathf.PI * .5f;
                    Vector2 direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    Vector2 offset = corner + direction * radius;
                    Color edge = Color.Lerp(tint, light, offset.y / size.y + .5f);
                    if (rim > 0)
                    {
                        Point(vh, center + offset - direction * rim, edge);
                    }
                    Point(vh, center + offset, edge);
                    edge.a = 0;
                    Point(vh, center + offset + direction, edge);
                }
            }
            for (int i = 0; i < Count; i++)
            {
                int stride = rim > 0 ? 3 : 2;
                int current = start + 1 + i * stride;
                int next = start + 1 + (i + 1) % Count * stride;
                if (rim > 0)
                {
                    vh.AddTriangle(current - 1, next - 1, current);
                    vh.AddTriangle(current, next - 1, next);
                }
                else
                {
                    vh.AddTriangle(start, next, current);
                }
                vh.AddTriangle(current, next, current + 1);
                vh.AddTriangle(current + 1, next, next + 1);
            }
        }

        /// <summary>绘制指定画布宽度的实线。</summary>
        private static void Line(VertexHelper vh, float x, float y, float tx, float ty, float width, Color tint)
        {
            Vector2 a = new Vector2(x, y), b = new Vector2(tx, ty);
            Vector2 n = new Vector2(y - ty, tx - x).normalized * (width * .5f);
            int index = vh.currentVertCount;
            Point(vh, a + n, tint);
            Point(vh, b + n, tint);
            Point(vh, b - n, tint);
            Point(vh, a - n, tint);
            vh.AddTriangle(index, index + 1, index + 2);
            vh.AddTriangle(index, index + 2, index + 3);
        }

        /// <summary>四角星用于标记选中项，让选择状态也能靠形状识别。</summary>
        private static void Spark(VertexHelper vh, Vector2 center, float radius, Color tint)
        {
            int index = vh.currentVertCount;
            Point(vh, center, tint);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4;
                Point(vh, center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? radius : radius * .4f), tint);
            }
            for (int i = 0; i < 8; i++)
            {
                vh.AddTriangle(index, index + (i + 1) % 8 + 1, index + i + 1);
            }
        }
    }
}
