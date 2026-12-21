#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RevGame.Bootstrap
{
    /// <summary>隔离实战采样。主相机 GPU 标记与单类渲染器离屏重绘轮转，诊断窗口不用于评估正常帧率。</summary>
    internal sealed class FightDrawStats : IDisposable
    {
        /// <summary>紧凑样本，只在结束后排序。</summary>
        private sealed class Series
        {
            /// <summary>有效观测值，零计数也保留。</summary>
            internal readonly List<double> Values = new List<double>(640);
            /// <summary>按最近秩返回中值、长尾和峰值，缺样明确返回空。</summary>
            internal object Summary()
            {
                Values.Sort();
                int count = Values.Count;
                if (count == 0)
                {
                    return null;
                }
                return new Dictionary<string, object>
                {
                    ["n"] = count, ["p50"] = Values[(count - 1) / 2], ["p95"] = Values[(int)Math.Ceiling(count * .95) - 1],
                    ["max"] = Values[count - 1]
                };
            }
        }

        /// <summary>独立 GPU 查询，限制同时在途数量。</summary>
        private readonly RevGpuBatchTimer _timer = RevGpuBatchTimer.Create();
        /// <summary>离屏绘制命令，重用同一缓冲。</summary>
        private readonly UnityEngine.Rendering.CommandBuffer _commands = new UnityEngine.Rendering.CommandBuffer();
        /// <summary>与游戏相机同规格的离屏靶。</summary>
        private readonly RenderTexture _target;
        /// <summary>采样期间的唯一主相机。</summary>
        private readonly Camera _camera;
        /// <summary>相机总区间以及可重绘的场景组。</summary>
        private readonly string[] _names = { "camera", "projectile", "text", "piece", "pattern", "melee", "other", "attackText" };
        /// <summary>按层保存当前可提交对象，不包含隐藏和未启用的子节点。</summary>
        private readonly List<Renderer>[] _groups = new List<Renderer>[8];
        /// <summary>同一口径的时间与数量序列。</summary>
        private readonly Dictionary<string, Series> _stats = new Dictionary<string, Series>();
        /// <summary>引擎全帧数据含编辑器其它绘制。主线程和渲染线程耗时转成毫秒。</summary>
        private readonly string[] _counterNames = { "Draw Calls Count", "Total Batches Count", "SetPass Calls Count", "Triangles Count", "Vertices Count", "Main Thread", "Render Thread" };
        /// <summary>可复现的相机排序输入，平局稳定保留收集序号。未知排序组由后续实验显式拒绝。</summary>
        private struct DrawItem : IComparable<DrawItem>
        {
            /// <summary>活动渲染器，按帧释放。</summary>
            internal Renderer Source;
            /// <summary>使用实际图层值而非内部 ID。</summary>
            internal int Layer;
            /// <summary>透明渲染队列。</summary>
            internal int Queue;
            /// <summary>同层次序。</summary>
            internal int Order;
            /// <summary>正交镜头的前向距离。</summary>
            internal float Depth;
            /// <summary>原始收集序号，仅用于使对照可复现。</summary>
            internal int Index;
            /// <summary>本轮归属的测量图层。</summary>
            internal int Group;

            /// <summary>先按图层与显式次序，再按队列与深度，绝不按材质重排。</summary>
            public int CompareTo(DrawItem other)
            {
                int result = Layer.CompareTo(other.Layer);
                if (result == 0)
                {
                    result = Order.CompareTo(other.Order);
                }
                if (result == 0)
                {
                    result = Queue.CompareTo(other.Queue);
                }
                if (result == 0)
                {
                    result = other.Depth.CompareTo(Depth);
                }
                return result == 0 ? Index.CompareTo(other.Index) : result;
            }
        }
        /// <summary>所有可见对象共用的候选次序，其他图层作为合并屏障。</summary>
        private readonly List<DrawItem> _ordered = new List<DrawItem>(1024);
        /// <summary>每个渲染器在整张列表的位置，用来阻止跨外部对象合并。</summary>
        private readonly Dictionary<Renderer, int> _order = new Dictionary<Renderer, int>(1024);

        /// <summary>用实际场景材质验证相邻、断开、换纹理和重新开批的行为。</summary>
        internal static object CheckSegments()
        {
            var material = UnityEngine.UI.Graphic.defaultGraphicMaterial;
            using var batch = new RevOrderedDraw { ReuseGeometry = true };
            // 四角数据只进入独立临时网格，不挂到游戏场景。
            void Append(Texture page)
            {
                batch.Quad(material, page, Vector4.zero, Color.white, Vector3.zero, Vector3.right, Vector3.one, Vector3.up,
                    Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            }
            Append(Texture2D.whiteTexture);
            Append(Texture2D.whiteTexture);
            batch.Break();
            Append(Texture2D.whiteTexture);
            Append(Texture2D.blackTexture);
            Append(Texture2D.whiteTexture);
            batch.Upload();
            if (batch.Count != 4 || batch.Quads != 5)
            {
                throw new InvalidOperationException("相邻合并、跨层隔断或换页失败");
            }
            batch.Begin();
            Append(Texture2D.blackTexture);
            batch.Upload();
            batch.Begin();
            Append(Texture2D.blackTexture);
            batch.Upload();
            if (batch.Count != 1 || batch.Quads != 1 || batch.Reused != 1)
            {
                throw new InvalidOperationException("复用时残留上次网格");
            }
            return new Dictionary<string, object> { ["passed"] = true, ["segments"] = 4, ["reused"] = batch.Count };
        }

        /// <summary>同帧对照的候选网格，原场景始终使用正式路径。</summary>
        private readonly RevOrderedDraw _candidate = new RevOrderedDraw();
        /// <summary>候选和原图使用独立时间戳，不能复用同一在途查询。</summary>
        private readonly RevGpuBatchTimer _candidateTimer = RevGpuBatchTimer.Create();
        /// <summary>与参考图同尺寸和格式的离屏结果。</summary>
        private RenderTexture _candidateTarget;
        /// <summary>候选已经提交但还没有收到计时结果。</summary>
        private bool _waitingCandidate;
        /// <summary>当前批次是否有可以逐像素比较的完整候选。</summary>
        private bool _paired;
        /// <summary>只在请求的组上构建候选。零用于单纯的场景归因。</summary>
        private readonly int _trialGroup;
        /// <summary>只有两张工单均完成后才统计本批，窗口末尾半份记录直接丢弃。</summary>
        private double _trialMs;
        /// <summary>准备网格的托管耗时，按完成批次入账。</summary>
        private double _buildMs;
        /// <summary>反复使用的原图读回。</summary>
        private Texture2D _referencePixels;
        /// <summary>反复使用的候选读回。</summary>
        private Texture2D _candidatePixels;
        /// <summary>逐帧记录通道偏差和覆盖，拒绝空画面通过。</summary>
        private readonly List<object> _comparisons = new List<object>();
        /// <summary>原帧号，延迟读回时不能用当前帧代替。</summary>
        private int _sourceFrame;
        /// <summary>复用属性块，核对每一层原始图集区域。</summary>
        private readonly MaterialPropertyBlock _properties = new MaterialPropertyBlock();

        /// <summary>按精灵和当前图集代次复用局部四角，世界变换、着色与排序始终来自本帧。</summary>
        private readonly Dictionary<Sprite, (Vector3 min, Vector3 max, Vector4 uv, Texture page)> _artCache =
            new Dictionary<Sprite, (Vector3, Vector3, Vector4, Texture)>();
        /// <summary>图集重新绑定时丢弃整份旧模板。</summary>
        private int _atlasRevision = -1;
        /// <summary>当前批次真正复用的局部几何份数。</summary>
        private int _cacheHits;

        /// <summary>把原位姿和图集坐标写到四角。紧密网格、翻转、遮罩与排序组另行处理。</summary>
        private bool AddProjectile(Renderer renderer)
        {
            if (!(renderer is SpriteRenderer sprite) || sprite.sprite == null || sprite.flipX || sprite.flipY ||
                sprite.drawMode != SpriteDrawMode.Simple || sprite.maskInteraction != SpriteMaskInteraction.None ||
                sprite.GetComponentInParent<UnityEngine.Rendering.SortingGroup>() != null ||
                sprite.sharedMaterial.shader.name != "RevGame/Combat/RangedProjectile")
            {
                return false;
            }
            var art = sprite.sprite;
            if (!_candidate.ReuseGeometry || !_artCache.TryGetValue(art, out var shape) || shape.page == null)
            {
                if (UnityEngine.U2D.SpriteDataAccessExtensions.GetVertexCount(art) != 4 ||
                    (art.packed && art.packingRotation != SpritePackingRotation.None))
                {
                    return false;
                }
                var bounds = art.bounds;
                shape = (bounds.min, bounds.max, UnityEngine.Sprites.DataUtility.GetOuterUV(art), art.texture);
                if (_candidate.ReuseGeometry)
                {
                    _artCache[art] = shape;
                }
            }
            else
            {
                _cacheHits++;
            }
            sprite.GetPropertyBlock(_properties);
            Vector4 region = _properties.GetVector("_SpriteUV");
            var uv = shape.uv;
            var min = shape.min;
            var max = shape.max;
            var matrix = sprite.localToWorldMatrix;
            // SpriteRenderer 会按项目色彩空间转换顶点色，普通网格需要显式执行同一转换。
            var color = QualitySettings.activeColorSpace == ColorSpace.Linear ? sprite.color.linear : sprite.color;
            _candidate.Quad(sprite.sharedMaterial, shape.page, region, (Color32)color,
                matrix.MultiplyPoint3x4(new Vector3(min.x, min.y)), matrix.MultiplyPoint3x4(new Vector3(max.x, min.y)),
                matrix.MultiplyPoint3x4(new Vector3(max.x, max.y)), matrix.MultiplyPoint3x4(new Vector3(min.x, max.y)),
                new Vector2(uv.x, uv.y), new Vector2(uv.z, uv.y), new Vector2(uv.z, uv.w), new Vector2(uv.x, uv.w));
            return true;
        }

        /// <summary>仅数字对照启用，正文和四个方向分别按自身偏移烘焙透明度。</summary>
        private readonly bool _bakeText;
        /// <summary>线性遮罩图集，只保存本次窗口出现的字串，按页清理。</summary>
        private RenderTexture _atlas;
        /// <summary>诊断生成的着色器由窗口独占。</summary>
        private Shader _maskShader;
        /// <summary>把字体透明度写进图集的临时材质。</summary>
        private Material _maskMaterial;
        /// <summary>本轮新增字形的上传网格。</summary>
        private readonly RevOrderedDraw _masks = new RevOrderedDraw();
        /// <summary>按字体、字号和相对位置区分正文与四重描边。像素颜色与动画不写入缓存。</summary>
        private readonly Dictionary<(Font, int, FontStyle, string, Vector2, float, float), int> _tiles =
            new Dictionary<(Font, int, FontStyle, string, Vector2, float, float), int>();
        /// <summary>图集宽度，能整齐容纳八列。</summary>
        private const int AtlasWidth = 3072;
        /// <summary>每行可用像素，给上下描边预留余量。</summary>
        private const int TileHeight = 128;
        /// <summary>每个字串最多使用的像素宽度。</summary>
        private const int TileWidth = 384;
        /// <summary>当前字体版本失效时在下轮重新创建内容。</summary>
        private bool _resetAtlas = true;
        /// <summary>本批次若有旧纹理失效，禁止发布半份候选。</summary>
        private bool _fontChanged;
        /// <summary>计量新增遮罩的实际 GPU 代价。</summary>
        private RevGpuBatchTimer _bakeTimer;
        /// <summary>本次是否在等烘焙时间戳。</summary>
        private bool _waitingBake;
        /// <summary>本批独立的新增遮罩数。</summary>
        private int _newMasks;

        /// <summary>动态字体重建只登记失效，避免在回调中再生成文字。</summary>
        private void FontChanged(Font font)
        {
            _resetAtlas = _fontChanged = true;
        }

        /// <summary>还原每个图层的相对偏移。只烘焙覆盖，实时时刻仍读取原位置、淡出和遮挡颜色。</summary>
        private bool AddBakedText(Renderer renderer, TextMesh label, string content)
        {
            float scale = label.characterSize * .1f;
            if (!(scale > 0))
            {
                return false;
            }
            Vector2 offset = label.transform.localPosition;
            var key = (label.font, label.fontSize, label.fontStyle, content, offset, label.characterSize, label.lineSpacing);
            bool fresh = !_tiles.TryGetValue(key, out int tile);
            if (fresh)
            {
                tile = _tiles.Count;
                if (tile >= 192)
                {
                    _resetAtlas = true;
                    return false;
                }
                _tiles.Add(key, tile);
                _newMasks++;
            }
            else
            {
                _cacheHits++;
            }
            float px = tile % 8 * TileWidth;
            float py = tile / 8 * TileHeight;
            Vector2 shift = offset / scale;
            Vector2 origin = new Vector2(px + TileWidth * .5f, py + TileHeight * .5f) + shift;
            if (fresh)
            {
                var settings = new TextGenerationSettings
                {
                    font = label.font, fontSize = label.fontSize, fontStyle = label.fontStyle, color = Color.white,
                    lineSpacing = label.lineSpacing, scaleFactor = 1, textAnchor = label.anchor,
                    horizontalOverflow = HorizontalWrapMode.Overflow, verticalOverflow = VerticalWrapMode.Overflow,
                    generationExtents = Vector2.zero, pivot = new Vector2(.5f, .5f), updateBounds = true
                };
                if (!_generator.Populate(content, settings) || _fontChanged)
                {
                    return false;
                }
                _generator.GetVertices(_letters);
                if (_letters.Count < 4 || _letters.Count % 4 != 0)
                {
                    return false;
                }
                // 先把局部字形放到图集槽内，任何跨槽情况都放弃本批，禁止污染相邻文字。
                for (int i = 0; i < _letters.Count; i += 4)
                {
                    var a = _letters[i];
                    var b = _letters[i + 1];
                    var c = _letters[i + 2];
                    var d = _letters[i + 3];
                    if (a.position == c.position)
                    {
                        continue;
                    }
                    Vector2 lo = origin + (Vector2)d.position;
                    Vector2 hi = origin + (Vector2)b.position;
                    if (lo.x < px + 2 || hi.x > px + TileWidth - 2 || lo.y < py + 2 || hi.y > py + TileHeight - 2)
                    {
                        return false;
                    }
                    lo /= AtlasWidth;
                    hi /= AtlasWidth;
                    _masks.Quad(_maskMaterial, renderer.sharedMaterial.mainTexture, Vector4.zero, Color.white,
                        lo, new Vector3(hi.x, lo.y), hi, new Vector3(lo.x, hi.y), d.uv0, c.uv0, b.uv0, a.uv0);
                }
            }
            var matrix = renderer.localToWorldMatrix;
            Vector2 min = (new Vector2(px, py) - origin) * scale;
            Vector2 max = min + new Vector2(TileWidth, TileHeight) * scale;
            float left = px / AtlasWidth, right = (px + TileWidth) / AtlasWidth;
            float bottom = py / AtlasWidth, top = (py + TileHeight) / AtlasWidth;
            _candidate.Quad(renderer.sharedMaterial, _atlas, Vector4.zero, (Color32)label.color,
                matrix.MultiplyPoint3x4(min), matrix.MultiplyPoint3x4(new Vector3(max.x, min.y)),
                matrix.MultiplyPoint3x4(max), matrix.MultiplyPoint3x4(new Vector3(min.x, max.y)),
                new Vector2(left, bottom), new Vector2(right, bottom), new Vector2(right, top), new Vector2(left, top));
            return true;
        }

        /// <summary>仅绘制当前缺少的遮罩。清页与新增提交都在独立查询里结束。</summary>
        private void DrawMasks()
        {
            _masks.Draw(_commands);
        }

        /// <summary>同步生成单行字形，复用原生生成器和顶点列表，避免按外接矩形拉伸正文。</summary>
        private readonly TextGenerator _generator = new TextGenerator(32);
        /// <summary>单次文字的局部顶点，按左上、右上、右下、左下排列。</summary>
        private readonly List<UIVertex> _letters = new List<UIVertex>(132);
        /// <summary>未能完整还原的数字批次数，缺字时不能按空图通过。</summary>
        private int _unsupportedText;
        /// <summary>第一条文字的排版参数，仅在诊断结束后读出。</summary>
        private string _layout;
        /// <summary>同批次、同字体与同字号的相邻描边共享字形几何。换帧立即失效。</summary>
        private (Font font, string text, int size, FontStyle style, float spacing, Color32 color) _lastLine;
        /// <summary>保留第一份无法表达的输入原因，不把空批当作成功。</summary>
        private string _missing;

        /// <summary>按现有中锚点和单行字形排版，同时保留每一层的世界变换、颜色和纹理。</summary>
        private bool AddText(Renderer renderer)
        {
            var label = renderer.GetComponent<TextMesh>();
            if (label == null || label.font == null || renderer.sharedMaterial.mainTexture == null ||
                label.anchor != TextAnchor.MiddleCenter || renderer.GetComponentInParent<UnityEngine.Rendering.SortingGroup>() != null)
            {
                _unsupportedText++;
                return false;
            }
            string content = label.text;
            if (string.IsNullOrEmpty(content) || content.Length > 32 || content.IndexOfAny(Unsupported) >= 0)
            {
                _unsupportedText++;
                return false;
            }
            if (_bakeText)
            {
                if (AddBakedText(renderer, label, content))
                {
                    return true;
                }
                _unsupportedText++;
                return false;
            }
            var settings = new TextGenerationSettings
            {
                font = label.font, fontSize = label.fontSize, fontStyle = label.fontStyle, color = label.color,
                lineSpacing = label.lineSpacing, scaleFactor = 1, textAnchor = label.anchor, richText = false,
                horizontalOverflow = HorizontalWrapMode.Overflow, verticalOverflow = VerticalWrapMode.Overflow,
                generationExtents = Vector2.zero, pivot = new Vector2(.5f, .5f), updateBounds = true
            };
            var key = (settings.font, content, settings.fontSize, settings.fontStyle, settings.lineSpacing, (Color32)settings.color);
            if (!_lastLine.Equals(key))
            {
                if (!_generator.Populate(content, settings))
                {
                    _missing ??= "排版失败 " + content;
                    _unsupportedText++;
                    return false;
                }
                _generator.GetVertices(_letters);
                // 空格参与字距但不产生可见四边形。按生成器给出的顶点数绘制。
                if (_letters.Count == 0 || _letters.Count % 4 != 0)
                {
                    _missing ??= "字形数量不完整 " + content;
                    _unsupportedText++;
                    return false;
                }
                _lastLine = key;
            }
            var matrix = renderer.localToWorldMatrix;
            var material = renderer.sharedMaterial;
            var page = material.mainTexture;
            // 字形颜色使用生成器写出的八位值，避免对已经进入文字网格的颜色再次转换。
            float scale = label.characterSize * .1f;
            if (_layout == null)
            {
                _layout = $"{content} 字号{label.fontSize} 比例{scale} 原始{renderer.localBounds} 生成{_generator.rectExtents} 首顶点{_letters[0].position}";
            }
            for (int i = 0; i < _letters.Count; i += 4)
            {
                var a = _letters[i];
                var b = _letters[i + 1];
                var c = _letters[i + 2];
                var d = _letters[i + 3];
                if (a.position == c.position)
                {
                    continue;
                }
                _candidate.Quad(material, page, Vector4.zero, a.color,
                    matrix.MultiplyPoint3x4(d.position * scale), matrix.MultiplyPoint3x4(c.position * scale),
                    matrix.MultiplyPoint3x4(b.position * scale), matrix.MultiplyPoint3x4(a.position * scale),
                    d.uv0, c.uv0, b.uv0, a.uv0);
            }
            return true;
        }

        /// <summary>当前单行路径不解析富文本与换行。</summary>
        private static readonly char[] Unsupported = { '<', '\n', '\r', '\t' };

        /// <summary>完整组都能转换才比较。遇到不相关对象必须隔断，不能按材质重新排列。</summary>
        private bool BuildCandidate()
        {
            _candidate.Begin();
            if (_bakeText)
            {
                _masks.Begin();
                _fontChanged = false;
                _newMasks = 0;
                if (_resetAtlas)
                {
                    _tiles.Clear();
                }
            }
            _cacheHits = 0;
            if (_atlasRevision != GameSpriteAtlasService.BindingVersion)
            {
                _atlasRevision = GameSpriteAtlasService.BindingVersion;
                _artCache.Clear();
            }
            _lastLine = default;
            long start = Stopwatch.GetTimestamp();
            int previous = -1;
            foreach (var renderer in _groups[_pending])
            {
                int order = _order[renderer];
                if (order != previous + 1)
                {
                    _candidate.Break();
                }
                previous = order;
                if (!(_pending == 1 ? AddProjectile(renderer) : AddText(renderer)))
                {
                    _resetAtlas = true;
                    return false;
                }
            }
            if (_candidate.Count == 0)
            {
                return false;
            }
            if (_bakeText && _newMasks > 0)
            {
                _masks.Upload();
                _commands.Clear();
                _commands.SetRenderTarget(_atlas);
                _commands.SetViewport(new Rect(0, 0, AtlasWidth, AtlasWidth));
                if (_resetAtlas)
                {
                    _commands.ClearRenderTarget(false, true, Color.clear);
                }
                _bakeTimer.Submit(_atlas, _commands, DrawMasks);
                _waitingBake = true;
                _resetAtlas = false;
            }
            _candidate.Upload();
            _buildMs = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            _sourceFrame = Time.frameCount;
            return true;
        }

        /// <summary>同一批的两张图都在 GPU 确认完成后读取，统计差异与参考覆盖的真实像素数。</summary>
        private void CompareImages()
        {
            var old = RenderTexture.active;
            try
            {
                _referencePixels ??= new Texture2D(_target.width, _target.height, TextureFormat.RGBA32, false);
                _candidatePixels ??= new Texture2D(_target.width, _target.height, TextureFormat.RGBA32, false);
                var area = new Rect(0, 0, _target.width, _target.height);
                RenderTexture.active = _target;
                _referencePixels.ReadPixels(area, 0, 0, false);
                RenderTexture.active = _candidateTarget;
                _candidatePixels.ReadPixels(area, 0, 0, false);
                var a = _referencePixels.GetRawTextureData<Color32>();
                var b = _candidatePixels.GetRawTextureData<Color32>();
                int covered = 0, changed = 0, max = 0, output = 0, overThree = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    var x = a[i];
                    var y = b[i];
                    if ((x.r | x.g | x.b | x.a) != 0)
                    {
                        covered++;
                    }
                    if ((y.r | y.g | y.b | y.a) != 0)
                    {
                        output++;
                    }
                    int delta = Math.Max(Math.Max(Math.Abs(x.r - y.r), Math.Abs(x.g - y.g)),
                        Math.Max(Math.Abs(x.b - y.b), Math.Abs(x.a - y.a)));
                    if (delta > 0)
                    {
                        if (delta > 3)
                        {
                            overThree++;
                        }
                        changed++;
                        max = Math.Max(max, delta);
                    }
                }
                _comparisons.Add(new Dictionary<string, object>
                {
                    ["group"] = _names[_pending], ["frame"] = _sourceFrame, ["covered"] = covered,
                    ["output"] = output, ["changed"] = changed, ["maxDelta"] = max, ["overThree"] = overThree
                });
            }
            finally
            {
                RenderTexture.active = old;
            }
        }

        /// <summary>单独提交候选绘制，使用相同视图投影和清屏值。</summary>
        private void DrawCandidate()
        {
            _candidate.Draw(_commands);
        }

        /// <summary>按需开启引擎原生计数器。</summary>
        private readonly Unity.Profiling.ProfilerRecorder[] _recorders = new Unity.Profiling.ProfilerRecorder[7];
        /// <summary>当前正在等待的组号，负一表示没有。</summary>
        private int _pending = -1;
        /// <summary>每次从不同组开始寻找下一批。</summary>
        private int _cursor;
        /// <summary>防止取消和正常收尾重复释放。</summary>
        private bool _disposed;

        /// <summary>在进入统计窗后申请，避免给普通游戏挂常驻探针。</summary>
        internal FightDrawStats(int trialGroup)
        {
            _bakeText = trialGroup == 4;
            _trialGroup = _bakeText ? 2 : trialGroup == 3 ? 1 : trialGroup;
            _candidate.ReuseGeometry = trialGroup == 3 || _bakeText;
            _camera = Camera.main;
            _target = new RenderTexture(_camera.pixelWidth, _camera.pixelHeight, 24, RenderTextureFormat.ARGB32);
            try
            {
                if (!_target.Create())
                {
                    throw new InvalidOperationException("无法创建战斗采样目标");
                }
                for (int i = 0; i < _groups.Length; i++)
                {
                    _groups[i] = new List<Renderer>(512);
                    _stats.Add(_names[i], new Series());
                    _stats.Add(_names[i] + "Count", new Series());
                }
                if (_bakeText)
                {
                    _maskShader = RevGpuBatchTimer.CreateGlyphMask();
                    _maskMaterial = new Material(_maskShader);
                    _bakeTimer = RevGpuBatchTimer.Create();
                    _atlas = new RenderTexture(AtlasWidth, AtlasWidth, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                    {
                        filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false
                    };
                    if (!_atlas.Create())
                    {
                        throw new InvalidOperationException("无法创建文字遮罩图集");
                    }
                    Font.textureRebuilt += FontChanged;
                    _stats.Add("bakeMs", new Series());
                    _stats.Add("newMasks", new Series());
                }
                _candidateTarget = new RenderTexture(_target.descriptor);
                if (!_candidateTarget.Create())
                {
                    throw new InvalidOperationException("无法创建候选画面");
                }
                foreach (string key in new[] { "projectile", "text" })
                {
                    foreach (string suffix in new[] { "GeometryHits", "StaticSegments", "BuildMs", "Segments", "Inputs", "TrialMs", "OriginalMs" })
                    {
                        _stats.Add(key + suffix, new Series());
                    }
                }
                for (int i = 0; i < _recorders.Length; i++)
                {
                    _stats.Add(_counterNames[i], new Series());
                    var category = i < 5 ? Unity.Profiling.ProfilerCategory.Render : Unity.Profiling.ProfilerCategory.Internal;
                    _recorders[i] = Unity.Profiling.ProfilerRecorder.StartNew(category, _counterNames[i], 1);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>只在离屏取样时枚举，按实际所属对象分类。外层完整相机区间包括未分类内容。</summary>
        private void Collect()
        {
            foreach (var group in _groups)
            {
                group.Clear();
            }
            _ordered.Clear();
            _order.Clear();
            var axis = _camera.transform.forward;
            foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!renderer.enabled || renderer.forceRenderingOff || !renderer.isVisible ||
                    (_camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 || renderer.sharedMaterial == null)
                {
                    continue;
                }
                var effect = renderer.GetComponentInParent<BattleEffectView>();
                int group = 6;
                if (effect != null)
                {
                    group = effect.IsFloatingText ? (effect.IsAttackText ? 7 : 2) :
                        effect.IsPatternActive ? 4 : effect.ProbeProjectile ? 1 : 5;
                }
                else if (renderer.GetComponentInParent<PieceView>() != null)
                {
                    group = 3;
                }
                _ordered.Add(new DrawItem
                {
                    Source = renderer, Group = group, Layer = SortingLayer.GetLayerValueFromID(renderer.sortingLayerID),
                    Order = renderer.sortingOrder, Queue = renderer.sharedMaterial.renderQueue,
                    Depth = Vector3.Dot(renderer.bounds.center, axis), Index = _ordered.Count
                });
            }
            _ordered.Sort();
            for (int i = 0; i < _ordered.Count; i++)
            {
                var item = _ordered[i];
                _groups[item.Group].Add(item.Source);
                _order.Add(item.Source, i);
            }
            for (int i = 1; i < _groups.Length; i++)
            {
                _stats[_names[i] + "Count"].Values.Add(_groups[i].Count);
            }
        }

        /// <summary>按同一相机矩阵重绘指定组。此处只用于成本分类，不能代表 Unity 合批后的实际提交顺序。</summary>
        private void Draw()
        {
            foreach (var renderer in _groups[_pending])
            {
                _commands.DrawRenderer(renderer, renderer.sharedMaterial, 0, 0);
            }
        }

        /// <summary>相同相机与目标规格下交替提交两条路径，避免固定让候选承担第二次切换目标的开销。</summary>
        private void SubmitLayer(bool trial)
        {
            var target = trial ? _candidateTarget : _target;
            _commands.Clear();
            _commands.SetRenderTarget(target);
            _commands.ClearRenderTarget(true, true, Color.clear);
            _commands.SetViewProjectionMatrices(_camera.worldToCameraMatrix, GL.GetGPUProjectionMatrix(_camera.projectionMatrix, true));
            if (trial)
            {
                _candidateTimer.Submit(target, _commands, DrawCandidate);
                _waitingCandidate = true;
            }
            else
            {
                _timer.Submit(target, _commands, Draw);
            }
        }

        /// <summary>按主相机与离屏组轮流取样。计数器只记录上一帧没有额外重绘的相机样本。</summary>
        internal void Sample()
        {
            if (_pending >= 0)
            {
                if (_waitingBake)
                {
                    if (!_bakeTimer.Read(out double cost))
                    {
                        return;
                    }
                    _stats["bakeMs"].Values.Add(cost);
                    _stats["newMasks"].Values.Add(_newMasks);
                    _waitingBake = false;
                }
                if (_waitingCandidate)
                {
                    if (!_candidateTimer.Read(out double trial))
                    {
                        return;
                    }
                    _waitingCandidate = false;
                    _trialMs = trial;
                }
                if (!_timer.Read(out double ms))
                {
                    return;
                }
                if (_paired)
                {
                    string key = _names[_pending];
                    _stats[key + "GeometryHits"].Values.Add(_cacheHits);
                    _stats[key + "StaticSegments"].Values.Add(_candidate.Reused);
                    _stats[key + "TrialMs"].Values.Add(_trialMs);
                    _stats[key + "BuildMs"].Values.Add(_buildMs);
                    _stats[key + "Segments"].Values.Add(_candidate.Count);
                    _stats[key + "Inputs"].Values.Add(_groups[_pending].Count);
                    var series = _stats[key + "OriginalMs"].Values;
                    series.Add(ms);
                    if (series.Count == 2 || series.Count == 9 || series.Count == 16)
                    {
                        CompareImages();
                    }
                    _paired = false;
                }
                _stats[_names[_pending]].Values.Add(ms);
                if (_pending == 0)
                {
                    for (int i = 0; i < _recorders.Length; i++)
                    {
                        var recorder = _recorders[i];
                        if (recorder.Valid && recorder.Count > 0)
                        {
                            _stats[_counterNames[i]].Values.Add(recorder.LastValue * (i < 5 ? 1d : .000001));
                        }
                    }
                }
                _pending = -1;
            }
            if (_cursor != 0)
            {
                Collect();
                while (_cursor < _groups.Length && _groups[_cursor].Count == 0)
                {
                    _cursor++;
                }
                _cursor %= _groups.Length;
            }
            _pending = _cursor;
            _cursor = (_cursor + 1) % _groups.Length;
            if (_pending == 0)
            {
                _timer.ObserveCamera(_camera, _target);
                return;
            }
            _paired = _pending == _trialGroup && BuildCandidate();
            bool first = _paired && (_stats[_names[_pending] + "OriginalMs"].Values.Count & 1) != 0;
            if (first)
            {
                SubmitLayer(true);
            }
            SubmitLayer(false);
            if (_paired && !first)
            {
                SubmitLayer(true);
            }
        }

        /// <summary>结果只含数值，清除场景引用后仍可重复读取。</summary>
        internal object Result()
        {
            var result = new Dictionary<string, object>();
            result["images"] = _comparisons;
            result["layout"] = _layout;
            result["missing"] = _missing;
            result["unsupportedText"] = _unsupportedText;
            foreach (var item in _stats)
            {
                if (item.Key != "cameraCount")
                {
                    result[item.Key] = item.Value.Summary();
                }
            }
            return result;
        }

        /// <summary>取消未完成的查询，释放统计器、命令和目标，防止下一局采到旧引用。</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _timer.Dispose();
            _candidateTimer.Dispose();
            if (_bakeText)
            {
                Font.textureRebuilt -= FontChanged;
                _bakeTimer?.Dispose();
                _tiles.Clear();
                if (_atlas != null)
                {
                    _atlas.Release();
                    UnityEngine.Object.Destroy(_atlas);
                }
                UnityEngine.Object.Destroy(_maskMaterial);
                UnityEngine.Object.Destroy(_maskShader);
            }
            _masks.Dispose();
            _candidate.Dispose();
            _artCache.Clear();
            _lastLine = default;
            ((IDisposable)_generator).Dispose();
            UnityEngine.Object.Destroy(_referencePixels);
            UnityEngine.Object.Destroy(_candidatePixels);
            if (_candidateTarget != null)
            {
                _candidateTarget.Release();
                UnityEngine.Object.Destroy(_candidateTarget);
            }
            foreach (var recorder in _recorders)
            {
                if (recorder.Valid)
                {
                    recorder.Dispose();
                }
            }
            foreach (var group in _groups)
            {
                group?.Clear();
            }
            _ordered.Clear();
            _order.Clear();
            _commands.Release();
            _target.Release();
            UnityEngine.Object.Destroy(_target);
        }
    }

    /// <summary>隔离 Play 会话中的配对测量器。用真实墙钟采样已运行的游戏帧，只在读回时排序和序列化。</summary>
    [DefaultExecutionOrder(10000)]
    internal sealed class MathAbRun : MonoBehaviour
    {
        /// <summary>自动化注册所有者。本脚本只编译到编辑器，不进入任何独立包。</summary>
        private static readonly object Owner = new object();
        /// <summary>最近一份工单，完成后留给只读动作查询，开新工单时替换。</summary>
        private static MathAbRun _current;
        /// <summary>帧间隔和基准时钟使用同一频率，将平台计数换成毫秒。</summary>
        private static readonly double MillisecondsPerTick = 1000.0 / Stopwatch.Frequency;
        /// <summary>每局帧样本的硬上限。达到上限会将本轮标为失败，避免悄悄截掉慢段。</summary>
        private const int FrameCapacity = 65536;
        /// <summary>仅显式控制时钟时，每个渲染帧推进 1/60 模型秒。秒表仍用实际墙钟。</summary>
        private const float BattleCaptureStep = 1f / 60;
        /// <summary>帧上限的参考线，以目标 60 帧每秒换算。</summary>
        private const double FrameBudgetMs = 1000.0 / 60;
        /// <summary>每帧写入一个实际间隔，启动后不需要为正常帧采样扩容。</summary>
        private readonly double[] _intervals = new double[FrameCapacity];
        /// <summary>按实际动作顺序保存模型输出，用来跨版本逐项核对。</summary>
        private readonly List<string> _rules = new List<string>(24);
        /// <summary>仅在收到可验证反馈时追加，间隔已经换成毫秒。</summary>
        private readonly List<Feedback> _feedback = new List<Feedback>(32);
        /// <summary>本轮已收集的帧间隔数。</summary>
        private int _count;
        /// <summary>其中在 Unity 没有焦点时收到的帧间隔数，用于判断两轮环境是否一致。</summary>
        private int _unfocused;
        /// <summary>上一个采样位置的墙钟计数。零表示窗口外或还在等第一个完整间隔。</summary>
        private long _lastFrameAt;
        /// <summary>保存工单开始时的模型时间控制值，退出后恢复。</summary>
        private float _previousCaptureStep;
        /// <summary>窗口开始时的设备和画面信息，避免把退场后的设置记成战斗设置。</summary>
        private Dictionary<string, object> _environment;
        /// <summary>场景迭代器和其中委托的子步骤。结束时从内到外释放。</summary>
        private readonly Stack<IEnumerator> _steps = new Stack<IEnumerator>(4);
        /// <summary>本次场景名供结果核对，由动作参数枚举约束。</summary>
        private string _case;
        /// <summary>宿主确认并传入的源码分支标签，用来匹配回执。</summary>
        private string _variant;
        /// <summary>只供同进程隔离配对，按模式关闭一个可选优化；版本标签本身不控制实现。</summary>
        internal bool ReferencePath { get; private set; }
        /// <summary>只切换无尽的备用槽和共用弹道时钟，不改变行军预排。</summary>
        internal bool ReferenceFx { get; private set; }
        /// <summary>首个异常文本。空串表示当前未发现失败。</summary>
        private string _error = string.Empty;
        /// <summary>整个工单已经结束，帧计数、规则结果和反馈均停止变化。</summary>
        private bool _finished;
        /// <summary>当前是否采集稳定阶段帧间隔。</summary>
        private bool _sampling;
        /// <summary>只在明确请求时打开开销较高的绘制诊断。</summary>
        private bool _renderLayers;
        /// <summary>零为关闭，一为弹道，二为伤害数字和描边，三为弹道几何缓存，四为数字烘焙。</summary>
        private int _trialGroup;
        /// <summary>本窗口的绘制归因，结束时释放原生对象，保留数值供读取。</summary>
        private FightDrawStats _drawStats;
        /// <summary>仅远征的显式定位轮附带分段计时，常规配对继续用原采样。</summary>
        private bool _profileFrames;
        /// <summary>本次窗口的远征帧归因探针。完成后停止采集但保留回执，开新局替换。</summary>
        private CampaignFrameDiagnostics _campaignProbe;

        /// <summary>从本次操作提交到同进程反馈点的延迟样本。</summary>
        private readonly struct Feedback
        {
            /// <summary>说明哪次提交和哪类反馈对应。</summary>
            internal readonly string Label;
            /// <summary>墙钟毫秒，包含 Unity 正常调度和两端之间的等待。</summary>
            internal readonly double Milliseconds;

            /// <summary>在测试场景捕获反馈可见或已提交画面数据时写入。</summary>
            internal Feedback(string label, double milliseconds)
            {
                Label = label;
                Milliseconds = milliseconds;
            }
        }

        /// <summary>工单的受控入口，只接受指定的玩法和源码版本标签。</summary>
        [Serializable]
        private sealed class Args
        {
            /// <summary>pvp、campaign、campaign-current 或 endless。campaign-current 只观察已有的隔离交火。</summary>
            public string mode;
            /// <summary>before 或 after，与宿主核实的源码版本相匹配。</summary>
            public string variant;
            /// <summary>仅战斗的受控排障轮可固定模型时钟，常规体验对照省略。</summary>
            public bool controlledClock;
            /// <summary>远征定位慢帧时打开分段探针，缺省为常规轻量采样。</summary>
            public bool profileFrames;
            /// <summary>为真时本轮使用原有即时排名、实时占位或即时行军排位，默认保留生产路径。</summary>
            public bool referencePath;
            /// <summary>允许记录相机和动态绘制组，独立于原有帧间隔对照。</summary>
            public bool renderLayers;
            /// <summary>单次对照选择的绘制层，零只记录原始绘制。</summary>
            public int trialGroup;
            /// <summary>开启后使用原无尽效果取池及逐发 Tween，只在隔离计时中有效。</summary>
            public bool referenceFx;
        }

        /// <summary>本地 Play 启动后注册三条测试能力。开始动作另外验证隔离状态。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Register()
        {
            RevRuntimeAutomation.UnregisterAllOf(Owner);
            // 同一夹具从 GM 面板和项目自动化入口调用，启动只表示接单。
            RevGM.Register("性能/保序网格检查", "核对相邻合并、排序屏障、换页与复用", _ => RevAutomationJson.Write(FightDrawStats.CheckSegments()));
            RevGM.Register("性能/交火采样", "仅隔离局，远征从大厅，无尽从新炎环阵开始。对照层 0 原始、1 弹道、2 数字、3 缓存弹道、4 烘焙数字",
                args => RevAutomationJson.Write(StartRun(new Args
                {
                    mode = args.Bool(0, false) ? "late-fight" : "campaign", variant = "before", controlledClock = true, renderLayers = true, trialGroup = args.Int(1, 0)
                })), RevGMArg.Bool("无尽", false), RevGMArg.Int("对照层", 0));
            RevGM.Register("性能/交火结果", "读取交火采样结果", _ => RevAutomationJson.Write(_current?.State()));
            RevGM.Register("性能/交火停止", "停止计时并恢复时钟", _ =>
            {
                if (_current != null && !_current._finished)
                {
                    _current.Finish("手动停止");
                }
                return "stopped";
            });
            const string empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
            const string options = "{\"type\":\"object\",\"properties\":{\"mode\":{\"type\":\"string\",\"enum\":[\"pvp\",\"campaign\",\"campaign-current\",\"endless\",\"late-fight\"]},\"variant\":{\"type\":\"string\",\"enum\":[\"before\",\"after\"]},\"controlledClock\":{\"type\":\"boolean\"},\"profileFrames\":{\"type\":\"boolean\"},\"referencePath\":{\"type\":\"boolean\"},\"trialGroup\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":4},\"renderLayers\":{\"type\":\"boolean\"},\"referenceFx\":{\"type\":\"boolean\"}},\"required\":[\"mode\",\"variant\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("mathab.start", "启动本地隔离的玩法对照，完成后读 mathab.state", options,
                json => StartRun(JsonUtility.FromJson<Args>(json)), owner: Owner);
            RevRuntimeAutomation.Register("mathab.state", "只读当前对照是否完成、帧样本和规则、反馈摘要", empty,
                _ => _current == null ? new Dictionary<string, object> { ["finished"] = false, ["active"] = false } : _current.State(),
                readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("mathab.cancel", "结束本轮采样并恢复模型时间设置", empty, _ =>
            {
                if (_current != null && !_current._finished)
                {
                    _current.Finish("cancelled");
                }
                return new Dictionary<string, object> { ["accepted"] = true };
            }, owner: Owner);
        }

        /// <summary>隔离 Play 一次只跑一份采样。观察真实交火时拒绝调整模型时钟。</summary>
        private static object StartRun(Args args)
        {
            if (RevServices.GetRequired<StoryProgress>().IsIsolated == false || (_current != null && !_current._finished))
            {
                return new Dictionary<string, object> { ["accepted"] = false, ["reason"] = "请先启动隔离 Play，并等待上一轮完成" };
            }
            if (args.trialGroup < 0 || args.trialGroup > 4)
            {
                throw new ArgumentException("对照层取零到四");
            }
            if (args.mode == "campaign-current" && (args.controlledClock || args.referencePath))
            {
                return new Dictionary<string, object> { ["accepted"] = false, ["reason"] = "普通交火观察需要保留原模型时钟和正式路径" };
            }
            if (_current != null)
            {
                Destroy(_current.gameObject);
            }

            var root = new GameObject("RevGame 算法配对测量");
            DontDestroyOnLoad(root);
            MathAbRun run = root.AddComponent<MathAbRun>();
            run._case = args.mode;
            run._renderLayers = args.renderLayers || args.trialGroup != 0;
            run._trialGroup = args.trialGroup;
            run._variant = args.variant;
            run.ReferencePath = args.referencePath;
            run.ReferenceFx = args.mode == "endless" && args.referenceFx;
            run._profileFrames = args.mode == "campaign-current" || (args.profileFrames && args.mode == "campaign");
            run._previousCaptureStep = Time.captureDeltaTime;
            if (args.controlledClock && args.mode != "pvp")
            {
                Time.captureDeltaTime = BattleCaptureStep;
            }
            run._steps.Push(args.mode switch
            {
                "pvp" => MathAbScenarios.Pvp(run),
                "campaign" => MathAbScenarios.Campaign(run),
                "campaign-current" => MathAbScenarios.CampaignCurrent(run),
                "late-fight" => MathAbScenarios.LateFight(run),
                "endless" => MathAbScenarios.Endless(run),
                _ => throw new ArgumentOutOfRangeException(nameof(args.mode))
            });
            _current = run;
            run.StartCoroutine(run.Execute());
            return new Dictionary<string, object> { ["accepted"] = true };
        }

        /// <summary>执行一个受控场景。每次迭代异常都交回宿主，同时恢复时间设置与试验订阅。</summary>
        private IEnumerator Execute()
        {
            while (!_finished && _steps.Count > 0)
            {
                object step;
                try
                {
                    var current = _steps.Peek();
                    if (!current.MoveNext())
                    {
                        (_steps.Pop() as IDisposable)?.Dispose();
                        continue;
                    }
                    step = current.Current;
                    if (step is IEnumerator nested)
                    {
                        _steps.Push(nested);
                        continue;
                    }
                }
                catch (Exception error)
                {
                    Finish(error.ToString());
                    yield break;
                }
                yield return step;
            }
            if (_campaignProbe != null && !_finished)
            {
                // Unity 原生帧计时会滞后几帧。阶段战果已记完，窗口关闭后仅让回传数据到齐。
                for (int i = 0; i < 8 && !_finished; i++)
                {
                    yield return null;
                }
            }
            Finish(string.Empty);
        }

        /// <summary>由玩法在画面已准备好时打开窗口，排除大厅过场和加载。</summary>
        internal void BeginFrames()
        {
            if (_sampling || _finished || _count != 0)
            {
                throw new InvalidOperationException("每轮只允许一次完整的帧采样");
            }
            _environment = new Dictionary<string, object>
            {
                ["unity"] = Application.unityVersion, ["cpu"] = SystemInfo.processorType, ["gpu"] = SystemInfo.graphicsDeviceName,
                ["api"] = SystemInfo.graphicsDeviceType.ToString(), ["width"] = Screen.width, ["height"] = Screen.height,
                ["quality"] = QualitySettings.GetQualityLevel(), ["vSync"] = QualitySettings.vSyncCount,
                ["targetFrameRate"] = Application.targetFrameRate, ["captureDeltaTime"] = Time.captureDeltaTime,
                ["focused"] = Application.isFocused
            };
            _lastFrameAt = 0;
            if (_profileFrames)
            {
                _campaignProbe = new CampaignFrameDiagnostics(FindObjectOfType<BoardView>());
            }
            if (_renderLayers)
            {
                _drawStats = new FightDrawStats(_trialGroup);
            }
            _sampling = true;
        }

        /// <summary>停止记录帧间隔，规则摘要和采样结果发布在窗口外。</summary>
        internal void EndFrames()
        {
            _sampling = false;
            _drawStats?.Dispose();
        }

        /// <summary>按实际业务顺序保存一次棋谱或战斗结果。</summary>
        internal void RecordRule(string record)
        {
            _rules.Add(record);
        }

        /// <summary>从本次操作启动时的 Stopwatch 计数，量到玩法确认反馈的这个运行点。</summary>
        internal void RecordFeedback(string label, long since)
        {
            RecordFeedback(label, since, Stopwatch.GetTimestamp());
        }

        /// <summary>使用已在同进程两个观察点捕获的时间戳，记录精确的反馈区段。</summary>
        internal void RecordFeedback(string label, long since, long until)
        {
            _feedback.Add(new Feedback(label, (until - since) * MillisecondsPerTick));
        }

        /// <summary>只在窗口内测每个完整帧间隔，稳定阶段无日志、资源查询或组织输出。</summary>
        private void LateUpdate()
        {
            if (!_finished)
            {
                _campaignProbe?.SampleNative();
            }
            if (!_sampling)
            {
                return;
            }
            long now = Stopwatch.GetTimestamp();
            _campaignProbe?.ObserveLateUpdate(Time.frameCount, now);
            if (_lastFrameAt != 0)
            {
                if (_count == FrameCapacity)
                {
                    Finish("帧采样已满，无法保留整段");
                    return;
                }
                _intervals[_count++] = (now - _lastFrameAt) * MillisecondsPerTick;
                if (!Application.isFocused)
                {
                    _unfocused++;
                }
            }
            _lastFrameAt = now;
            if (_drawStats != null)
            {
                try
                {
                    _drawStats.Sample();
                }
                catch (Exception error)
                {
                    Finish(error.Message);
                }
            }
        }

        /// <summary>先停止记录，再关闭场景订阅，恢复调用前的模型时钟。可反复调用。</summary>
        private void Finish(string error)
        {
            if (_finished)
            {
                return;
            }
            _finished = true;
            _error = error;
            EndFrames();
            try
            {
                while (_steps.Count > 0)
                {
                    (_steps.Pop() as IDisposable)?.Dispose();
                }
            }
            catch (Exception cleanupError)
            {
                _error += " 清理失败：" + cleanupError;
            }
            finally
            {
                _campaignProbe?.Dispose();
                Time.captureDeltaTime = _previousCaptureStep;
            }
        }

        /// <summary>停止 Play 或销毁测试对象时也归还时间设置。</summary>
        private void OnDestroy()
        {
            Finish("工单对象已销毁");
        }

        /// <summary>工单运行时只回进度。完成后再排序或构造数据，避免取证打断采样。</summary>
        private object State()
        {
            var state = new Dictionary<string, object>
            {
                ["active"] = !_finished, ["finished"] = _finished, ["mode"] = _case, ["variant"] = _variant, ["referencePath"] = ReferencePath, ["referenceFx"] = ReferenceFx, ["error"] = _error
            };
            if (_finished)
            {
                state["frame"] = FrameSummary();
                state["drawStats"] = _drawStats?.Result();
                state["feedback"] = _feedback.ConvertAll(sample => new Dictionary<string, object>
                {
                    ["label"] = sample.Label, ["ms"] = sample.Milliseconds
                });
                state["rules"] = _rules;
                state["environment"] = _environment;
                if (_campaignProbe != null)
                {
                    state["campaignProfile"] = _campaignProbe.Retell();
                }
            }
            return state;
        }

        /// <summary>分段时长按真实间隔求和，百分位使用向上取整的名次并记录帧预算长尾。</summary>
        private object FrameSummary()
        {
            var ordered = new double[_count];
            Array.Copy(_intervals, ordered, _count);
            Array.Sort(ordered);
            double total = 0;
            int overBudget = 0, overDouble = 0;
            foreach (double ms in ordered)
            {
                total += ms;
                if (ms > FrameBudgetMs)
                {
                    overBudget++;
                }
                if (ms > 2 * FrameBudgetMs)
                {
                    overDouble++;
                }
            }
            return new Dictionary<string, object>
            {
                ["n"] = _count, ["elapsedMs"] = total, ["unfocused"] = _unfocused,
                ["meanMs"] = _count > 0 ? total / _count : 0,
                ["p95Ms"] = _count > 0 ? ordered[(int)Math.Ceiling(_count * .95) - 1] : 0,
                ["p99Ms"] = _count > 0 ? ordered[(int)Math.Ceiling(_count * .99) - 1] : 0,
                ["maxMs"] = _count > 0 ? ordered[_count - 1] : 0,
                ["over16Ms"] = overBudget, ["over33Ms"] = overDouble
            };
        }
    }
}
#endif
