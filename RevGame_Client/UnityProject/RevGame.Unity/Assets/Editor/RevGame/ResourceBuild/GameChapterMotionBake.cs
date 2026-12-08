using System;
using System.Diagnostics;
using System.IO;
using RevGame.View;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RevGame.Editor
{
    /// <summary>在编辑态执行正式章节 Shader，生成可重复制作的动效图集，并提供同目标、同几何的对照测量。</summary>
    public static class GameChapterMotionBake
    {
        /// <summary>原图和派生数据图都由已有章节资源目录管理。</summary>
        private const string ArtRoot = "Assets/GameRes/ChapterBackground/";
        /// <summary>每章独立材质是烘焙实际使用的参数源。</summary>
        private const string MaterialRoot = "Assets/GameRes/Material/Background/";
        /// <summary>章节序号转资产名。第一章的源图和世界渲染使用同一个图集内标识。</summary>
        private static readonly string[] ArtNames =
        {
            ChapterBackgroundMotionBake.TutorialArtwork, "Chapter02_Village", "Chapter03_Lake",
            "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Temple"
        };

        /// <summary>一次生成的每章编码情况，颜色差越界按通道累计。</summary>
        [Serializable]
        private sealed class BakeReceipt
        {
            /// <summary>原画对应的章节。</summary>
            public int chapter;
            /// <summary>包含边缘保护的完整图集宽，单位像素。</summary>
            public int width;
            /// <summary>包含边缘保护的完整图集高，单位像素。</summary>
            public int height;
            /// <summary>实际导入路径，用于后续查包归属。</summary>
            public string path;
            /// <summary>编码前超出可储存范围的有符号色差通道数，直接采数据的章为零。</summary>
            public int clippedChannels;
        }

        /// <summary>同一 GPU 上对当前章直接测得的片元工作对照和画面误差。</summary>
        [Serializable]
        private sealed class MeasureReceipt
        {
            /// <summary>被测材质的章节。</summary>
            public int chapter;
            /// <summary>完整计时批的绘制次数，末尾另做一次相同的 1 像素同步读取。</summary>
            public int draws;
            /// <summary>计时批画布与真实低端机保持相同的像素数。</summary>
            public string size;
            /// <summary>当前本机 GPU，给读者区分安卓设备。</summary>
            public string gpu;
            /// <summary>采样时启用的实际图形 API。</summary>
            public string api;
            /// <summary>实时 Shader 批次耗时的中位数，单位毫秒，含同一次读回与提交。</summary>
            public double realtimeMs;
            /// <summary>预烘 Shader 批次耗时的中位数，缺少图集时为 -1。</summary>
            public double bakedMs;
            /// <summary>三组同相位中最大的画面差 P95，单位为 8 位屏幕颜色级。</summary>
            public int rgbP95;
            /// <summary>循环交界前后同一指标，单位为 8 位屏幕颜色级。</summary>
            public int loopP95;
        }

        /// <summary>把生成结果包在具名对象内，交给项目的 Unity JSON 回执。</summary>
        [Serializable]
        private sealed class BakeReport
        {
            /// <summary>本次实际写盘并绑定的章。</summary>
            public BakeReceipt[] chapters;
        }

        /// <summary>保存同一次测量的章回执，避免读者把其它设备的数据混入对照。</summary>
        [Serializable]
        private sealed class MeasureReport
        {
            /// <summary>本次按顺序测过的章。</summary>
            public MeasureReceipt[] chapters;
        }

        /// <summary>RevCLI 的工具参数。0 选择该动作支持的全部章节。</summary>
        [Serializable]
        private sealed class Options
        {
            /// <summary>目标章编号。0 是六章，1～6 是指定章。</summary>
            public int chapter;
            /// <summary>为已烘图刷新平台导入规格。保留源 PNG 和对应材质的烘焙时钟。</summary>
            public bool reimportOnly;
        }

        /// <summary>执行显式生成工单。每章完整编码后再导入和绑定，不保存场景或修改原画。</summary>
        [RevAutomationAction("game.background-bake.generate", Environment = "edit", Keys = new[] { "chapter", "reimportOnly" },
            Description = "从真实 Shader 生成章节动效图集。chapter=0 生成六章，reimportOnly 只更新已有图集导入规格")]
        public static object Generate(RevAutomationRequest request)
        {
            Options options = JsonUtility.FromJson<Options>(request.payloadJson) ?? new Options();
            int chapter = options.chapter;
            if (chapter < 0 || chapter > 6)
            {
                throw new ArgumentOutOfRangeException(nameof(chapter));
            }
            int first = chapter == 0 ? 1 : chapter;
            int last = chapter == 0 ? 6 : chapter;
            var receipts = new BakeReceipt[last - first + 1];
            for (int current = first; current <= last; current++)
            {
                receipts[current - first] = options.reimportOnly ? ReimportExisting(current) : Bake(current);
            }
            AssetDatabase.SaveAssets();
            return new BakeReport { chapters = receipts };
        }

        /// <summary>依次测同一章的实时结果和图集结果。旧材质缺图集时只测实时路径。</summary>
        [RevAutomationAction("game.background-bake.measure", Environment = "edit", Keys = new[] { "chapter" },
            Description = "对照高像素 Shader 批次时间与循环画面误差。chapter=0 测六章")]
        public static object Measure(RevAutomationRequest request)
        {
            int chapter = JsonUtility.FromJson<Options>(request.payloadJson)?.chapter ?? 0;
            if (chapter < 0 || chapter > 6)
            {
                throw new ArgumentOutOfRangeException(nameof(chapter));
            }
            int first = chapter == 0 ? 1 : chapter;
            int last = chapter == 0 ? 6 : chapter;
            var receipts = new MeasureReceipt[last - first + 1];
            for (int current = first; current <= last; current++)
            {
                receipts[current - first] = MeasureChapter(current);
            }
            return new MeasureReport { chapters = receipts };
        }

        /// <summary>在独立线性画布采波面、环境数据或颜色差，再写入带边缘保护的图集。</summary>
        private static BakeReceipt Bake(int chapter)
        {
            Material source = LoadMaterial(chapter, out Texture2D art);
            int width = ChapterBackgroundMotionBake.FrameWidth;
            int height = ChapterBackgroundMotionBake.FrameHeight;
            int padding = ChapterBackgroundMotionBake.Padding;
            int columns = ChapterBackgroundMotionBake.Columns;
            int rows = ChapterBackgroundMotionBake.Rows;
            int tileWidth = width + padding * 2;
            int tileHeight = height + padding * 2;
            int atlasWidth = tileWidth * columns;
            int atlasHeight = tileHeight * rows;
            var atlasPixels = new Color32[atlasWidth * atlasHeight];
            var data = new Color32[width * height];
            int clipped = 0;
            bool bakeFields = !ChapterBackgroundMotionBake.UsesSignedColorDelta(chapter);
            using (var preview = new BackgroundPreview(width, height, 1, 1))
            {
                MaterialPropertyBlock input = PreviewProperties(source, art, chapter, false);
                input.SetFloat("_Strength", 0f);
                Color[] neutral = preview.Render(source, input);
                if (neutral[height / 2 * width + width / 2].a < .99f)
                {
                    throw new InvalidOperationException("离屏渲染没有写入背景中心：" + ArtNames[chapter - 1]);
                }
                input.SetFloat("_Strength", 1f);
                // 林间和村落采 RGB 光场，湖泊和冰雪采独立数据。沼泽、神殿以原画为基准编码色差。
                Color[] reference = bakeFields ? null : neutral;
                for (int index = 0; index < columns * rows; index++)
                {
                    float offset = ChapterBackgroundMotionBake.LoopSeconds * index / (columns * rows);
                    float time = ChapterBackgroundMotionBake.SourceStart + offset;
                    Color[] motion = CaptureMotion(preview, source, input, time, reference);
                    // 最后四分之一段在离线时平滑接回前一轮起点，运行时每帧始终只取两次小图。
                    float loop = ChapterBackgroundMotionBake.LoopSeconds;
                    float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(loop * .75f, loop, offset));
                    if (blend > 0f)
                    {
                        Color[] approachingStart = CaptureMotion(preview, source, input, time - loop, reference);
                        for (int i = 0; i < motion.Length; i++)
                        {
                            motion[i] = Color.Lerp(motion[i], approachingStart[i], blend);
                        }
                    }
                    for (int i = 0; i < data.Length; i++)
                    {
                        Color value = motion[i];
                        data[i] = bakeFields ? (Color32)value : new Color32(EncodeChannel(value.r, ref clipped),
                            EncodeChannel(value.g, ref clipped), EncodeChannel(value.b, ref clipped), 255);
                    }
                    int x0 = index % columns * tileWidth;
                    int y0 = index / columns * tileHeight;
                    for (int y = 0; y < tileHeight; y++)
                    {
                        for (int x = 0; x < tileWidth; x++)
                        {
                            int sx = Mathf.Clamp(x - padding, 0, width - 1);
                            int sy = Mathf.Clamp(y - padding, 0, height - 1);
                            atlasPixels[(y0 + y) * atlasWidth + x0 + x] = data[sy * width + sx];
                        }
                    }
                }
            }
            string path = AtlasPath(chapter);
            ImportAndBind(path, atlasWidth, atlasHeight, atlasPixels, source, art, chapter);
            return new BakeReceipt { chapter = chapter, width = atlasWidth, height = atlasHeight, path = path, clippedChannels = clipped };
        }

        /// <summary>同章始终写回原图集地址，既有材质和包名可继续引用。</summary>
        private static string AtlasPath(int chapter)
        {
            return ArtRoot + ArtNames[chapter - 1] + ChapterBackgroundMotionBake.Suffix + ".png";
        }

        /// <summary>只重新导入已有且实际绑定的图集，适用于平台规格变化。原动画和材质时钟继续使用已生成的数据。</summary>
        private static BakeReceipt ReimportExisting(int chapter)
        {
            Material source = LoadMaterial(chapter, out Texture2D art);
            string path = AtlasPath(chapter);
            if (!source.HasProperty("_MotionBake") || AssetDatabase.GetAssetPath(source.GetTexture("_MotionBake")) != path)
            {
                throw new InvalidOperationException("请先生成并绑定章节动效图：" + path);
            }
            Texture2D motion = ConfigureImporter(path, ChapterBundle(source, art, path), chapter);
            return new BakeReceipt { chapter = chapter, width = motion.width, height = motion.height, path = path };
        }

        /// <summary>从实际 Shader 取一帧可存储的动效数据。没有原画参考时用模式 2 输出标准化数据。</summary>
        private static Color[] CaptureMotion(BackgroundPreview preview, Material source, MaterialPropertyBlock input,
            float time, Color[] reference)
        {
            input.SetFloat("_PreviewTime", time);
            input.SetFloat("_MotionBakeEnabled", reference == null ? 2f : 0f);
            Color[] motion = preview.Render(source, input);
            if (reference == null)
            {
                return motion;
            }
            for (int i = 0; i < motion.Length; i++)
            {
                motion[i] -= reference[i];
            }
            return motion;
        }

        /// <summary>按 Shader 使用的规则把线性颜色差编码成字节，128 代表完全不改变原画。</summary>
        private static byte EncodeChannel(float value, ref int clipped)
        {
            int encoded = Mathf.RoundToInt(value * 254f) + 128;
            if (encoded < 0 || encoded > 255)
            {
                clipped++;
            }
            return (byte)Mathf.Clamp(encoded, 0, 255);
        }

        /// <summary>复用正式原画和材质。元素缺失时停止制作，避免提交空白动效。</summary>
        private static Material LoadMaterial(int chapter, out Texture2D art)
        {
            string name = ArtNames[chapter - 1];
            string materialName = chapter == 1 ? "ArcaneScene" : name + "_Material";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(MaterialRoot + materialName + ".mat");
            art = AssetDatabase.LoadAssetAtPath<Texture2D>(ArtRoot + name + ".png");
            if (source == null || source.shader == null || ShaderUtil.ShaderHasError(source.shader) || art == null)
            {
                throw new InvalidOperationException("章节原画或 Shader 无法烘焙：" + name);
            }
            return source;
        }

        /// <summary>给烘焙与离屏对照提供同坐标的原画。入场、棋盘保护预算及沼泽轮廓位移由实时表现另行处理。</summary>
        private static MaterialPropertyBlock PreviewProperties(Material source, Texture2D art, int chapter, bool vertexFlow)
        {
            var properties = new MaterialPropertyBlock();
            properties.SetTexture("_ChapterTex", art);
            properties.SetFloat("_PreviewTime", ChapterBackgroundMotionBake.SourceStart);
            if (source.HasProperty("_MotionBakeEnabled"))
            {
                properties.SetFloat("_MotionBakeEnabled", 0f);
            }
            if (chapter == 1)
            {
                properties.SetVector("_ArtUvRect", new Vector4(0, 0, 1, 1));
                return properties;
            }
            properties.SetFloat("_Aspect", (float)art.width / art.height);
            properties.SetFloat("_BoardProtection", 0f);
            properties.SetFloat("_Transition", 1f);
            if (chapter == 4)
            {
                properties.SetFloat("_SwampVertexFlow", vertexFlow ? 1f : 0f);
                // 色差会叠回对应位置的高清原画。烘焙时关闭两种 UV 位移，只保存气泡、毒雾和泥水的明暗变化。
                properties.SetFloat("_FlowDistance", 0f);
                properties.SetFloat("_Distortion", 0f);
            }
            return properties;
        }

        /// <summary>核对原画与材质真实包名，派生图沿这份归属，避免图集跨章重复加载。</summary>
        private static string ChapterBundle(Material source, Texture2D art, string path)
        {
            string artPath = AssetDatabase.GetAssetPath(art);
            string bundle = AssetImporter.GetAtPath(artPath)?.assetBundleName;
            if (string.IsNullOrEmpty(bundle) || AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source))?.assetBundleName != bundle)
            {
                throw new InvalidOperationException("烘焙前请核对原画和材质归在同一章包：" + path);
            }
            return bundle;
        }

        /// <summary>在资产监视范围之外暂存完整 PNG，替换后再导入和绑定，保持原路径与 GUID。</summary>
        private static void ImportAndBind(string path, int width, int height, Color32[] pixels, Material source, Texture2D art, int chapter)
        {
            string bundle = ChapterBundle(source, art, path);
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null && !(existing is Texture2D))
            {
                throw new InvalidOperationException("烘焙目标已被其它资源使用：" + path);
            }
            var png = new Texture2D(width, height, chapter == 3 ? TextureFormat.RGBA32 : TextureFormat.RGB24, false, true);
            string destination = Path.GetFullPath(path);
            // Temp 与 Assets 同属原工程。把临时文件留在 Temp，避免 AssetDatabase 扫到替换过程的半成品。
            string tempDirectory = Path.GetFullPath("Temp");
            Directory.CreateDirectory(tempDirectory);
            string pending = Path.Combine(tempDirectory, "RevGameChapterMotion-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                png.SetPixels32(pixels);
                png.Apply(false, false);
                // 完整编码后再替换。原路径和 .meta 始终由 Unity 按既有资源身份识别。
                File.WriteAllBytes(pending, png.EncodeToPNG());
                if (File.Exists(destination))
                {
                    File.Replace(pending, destination, null);
                }
                else
                {
                    File.Move(pending, destination);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(png);
                if (File.Exists(pending))
                {
                    File.Delete(pending);
                }
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Texture2D motion = ConfigureImporter(path, bundle, chapter);
            source.SetTexture("_MotionBake", motion);
            source.SetFloat("_MotionBakeSpeed", source.GetFloat("_Speed"));
            EditorUtility.SetDirty(source);
        }

        /// <summary>导入线性动效纹理。网页色差保留每通道精度，并按比例缩图限制常驻字节。</summary>
        private static Texture2D ConfigureImporter(string path, string bundle, int chapter)
        {
            bool useAlphaChannel = chapter == 3;
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.alphaSource = useAlphaChannel ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false;
            importer.isReadable = false;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 0;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.assetBundleName = bundle;
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android", overridden = true, maxTextureSize = 2048,
                format = useAlphaChannel ? TextureImporterFormat.ETC2_RGBA8 : TextureImporterFormat.ETC2_RGB4,
                compressionQuality = 100
            });
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Standalone", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.BC7,
                compressionQuality = 100
            });
            if (ChapterBackgroundMotionBake.UsesSignedColorDelta(chapter))
            {
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
                {
                    name = "WebGL", overridden = true, maxTextureSize = ChapterBackgroundMotionBake.WebDeltaWidth,
                    format = TextureImporterFormat.RGBA32, resizeAlgorithm = TextureResizeAlgorithm.Bilinear
                });
            }
            importer.SaveAndReimport();
            Texture2D motion = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!ChapterBackgroundMotionBake.IsAtlasLayout(motion))
            {
                throw new InvalidOperationException("导入的动效图集尺寸异常：" + path);
            }
            return motion;
        }

        /// <summary>测暖机后的同尺寸批次。第四章两条路都提交同一网格，隔离片元计算的变化。</summary>
        private static MeasureReceipt MeasureChapter(int chapter)
        {
            const int draws = 32;
            Material source = LoadMaterial(chapter, out Texture2D art);
            bool swamp = chapter == 4;
            var input = PreviewProperties(source, art, chapter, swamp);
            bool hasBake = source.HasProperty("_MotionBake") && source.GetTexture("_MotionBake") is Texture2D motion && motion.width > 2;
            var result = new MeasureReceipt
            {
                chapter = chapter, draws = draws, size = "1280x800", gpu = SystemInfo.graphicsDeviceName,
                api = SystemInfo.graphicsDeviceType.ToString(), bakedMs = -1, rgbP95 = -1, loopP95 = -1
            };
            using (var preview = new BackgroundPreview(1280, 800, swamp ? 32 : 1, swamp ? 24 : 1))
            {
                preview.Time(source, input, draws);
                if (hasBake)
                {
                    input.SetFloat("_MotionBakeEnabled", 1f);
                    preview.Time(source, input, draws);
                }
                var realtime = new double[7];
                var baked = new double[7];
                for (int i = 0; i < realtime.Length; i++)
                {
                    // 交替顺序，避免固定先测的一路受热机或 GPU 升频影响。
                    if (hasBake && (i & 1) != 0)
                    {
                        input.SetFloat("_MotionBakeEnabled", 1f);
                        baked[i] = preview.Time(source, input, draws);
                        input.SetFloat("_MotionBakeEnabled", 0f);
                        realtime[i] = preview.Time(source, input, draws);
                    }
                    else
                    {
                        if (hasBake)
                        {
                            input.SetFloat("_MotionBakeEnabled", 0f);
                        }
                        realtime[i] = preview.Time(source, input, draws);
                        if (hasBake)
                        {
                            input.SetFloat("_MotionBakeEnabled", 1f);
                            baked[i] = preview.Time(source, input, draws);
                        }
                    }
                }
                Array.Sort(realtime);
                Array.Sort(baked);
                result.realtimeMs = Math.Round(realtime[3], 3);
                if (hasBake)
                {
                    result.bakedMs = Math.Round(baked[3], 3);
                }
            }
            if (hasBake)
            {
                using (var preview = new BackgroundPreview(640, 360, swamp ? 32 : 1, swamp ? 24 : 1))
                {
                    foreach (float time in new[] { 8.625f, 10.375f, 12.125f })
                    {
                        input.SetFloat("_PreviewTime", time);
                        input.SetFloat("_MotionBakeEnabled", 0f);
                        Color[] original = preview.Render(source, input);
                        input.SetFloat("_MotionBakeEnabled", 1f);
                        result.rgbP95 = Mathf.Max(result.rgbP95, ColorDifferenceP95(original, preview.Render(source, input)));
                    }
                    float loopEdge = ChapterBackgroundMotionBake.SourceStart + ChapterBackgroundMotionBake.LoopSeconds;
                    input.SetFloat("_PreviewTime", loopEdge - .01f);
                    Color[] farewell = preview.Render(source, input);
                    input.SetFloat("_PreviewTime", loopEdge + .01f);
                    result.loopP95 = ColorDifferenceP95(farewell, preview.Render(source, input));
                }
            }
            return result;
        }

        /// <summary>按屏幕颜色级统计每像素三个通道中的最大绝对差，再取第 95 百分位。</summary>
        private static int ColorDifferenceP95(Color[] a, Color[] b)
        {
            var levels = new int[256];
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            for (int i = 0; i < a.Length; i++)
            {
                Color first = linear ? a[i].gamma : a[i];
                Color second = linear ? b[i].gamma : b[i];
                float delta = Mathf.Max(Mathf.Max(Mathf.Abs(first.r - second.r), Mathf.Abs(first.g - second.g)), Mathf.Abs(first.b - second.b));
                levels[Mathf.Clamp(Mathf.RoundToInt(delta * 255f), 0, 255)]++;
            }
            int threshold = Mathf.CeilToInt(a.Length * .95f);
            for (int i = 0; i < levels.Length; i++)
            {
                threshold -= levels[i];
                if (threshold <= 0)
                {
                    return i;
                }
            }
            return 255;
        }

        /// <summary>独立的编辑态渲染靶。自行拥有网格、命令和读回缓冲，退出时全部销毁。</summary>
        private sealed class BackgroundPreview : IDisposable
        {
            /// <summary>归此靶所有的线性半精度结果，保留编码前小颜色差。</summary>
            private readonly RenderTexture _target;
            /// <summary>生成画面时的完整读回，计时只同步读左下一个像素。</summary>
            private readonly Texture2D _frame;
            /// <summary>测量时使用的单像素读回，阻塞直至本批绘制完成。</summary>
            private readonly Texture2D _sync;
            /// <summary>固定全屏几何，第四章测量与世界网格使用相同细分。</summary>
            private readonly Mesh _quad;
            /// <summary>每轮重用的离屏渲染命令，不读写场景相机。</summary>
            private readonly CommandBuffer _command = new CommandBuffer { name = "RevGame Chapter Motion Bake" };

            /// <summary>创建固定尺寸靶和有效 UV，参数 cols、rows 表示网格分段。</summary>
            public BackgroundPreview(int width, int height, int cols, int rows)
            {
                _target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                _target.Create();
                _frame = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true);
                _sync = new Texture2D(1, 1, TextureFormat.RGBAHalf, false, true);
                _quad = CreateQuad(cols, rows);
            }

            /// <summary>提交一张颜色画面并读回全部线性像素，供离线差值与画面检查使用。</summary>
            public Color[] Render(Material material, MaterialPropertyBlock input)
            {
                Submit(material, input, 1, _frame);
                return _frame.GetPixels();
            }

            /// <summary>计量相同数量的提交和一次读回。回执是批次墙钟时间，不能当作单帧 GPU 时间。</summary>
            public double Time(Material material, MaterialPropertyBlock input, int draws)
            {
                var timer = Stopwatch.StartNew();
                Submit(material, input, draws, _sync);
                return timer.Elapsed.TotalMilliseconds;
            }

            /// <summary>用裁剪空间四角和明确的 UV 复现世界采样。录制后还原当前活动渲染目标。</summary>
            private void Submit(Material material, MaterialPropertyBlock input, int draws, Texture2D readback)
            {
                RenderTexture old = RenderTexture.active;
                bool oldSrgb = GL.sRGBWrite;
                try
                {
                    GL.sRGBWrite = false;
                    _command.Clear();
                    _command.SetRenderTarget(_target);
                    _command.SetViewport(new Rect(0, 0, _target.width, _target.height));
                    _command.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                    _command.ClearRenderTarget(false, true, Color.clear);
                    for (int i = 0; i < draws; i++)
                    {
                        _command.DrawMesh(_quad, Matrix4x4.identity, material, 0, 0, input);
                    }
                    Graphics.ExecuteCommandBuffer(_command);
                    RenderTexture.active = _target;
                    readback.ReadPixels(new Rect(0, 0, readback.width, readback.height), 0, 0, false);
                }
                finally
                {
                    GL.sRGBWrite = oldSrgb;
                    RenderTexture.active = old;
                }
            }

            /// <summary>创建有白色顶点、完整采样范围的测试平面，顶点绕序与世界 Sprite 网格一致。</summary>
            private static Mesh CreateQuad(int cols, int rows)
            {
                int stride = cols + 1;
                var vertices = new Vector3[stride * (rows + 1)];
                var colors = new Color[vertices.Length];
                var uv = new Vector2[vertices.Length];
                var indices = new int[cols * rows * 6];
                int index = 0;
                for (int row = 0; row <= rows; row++)
                {
                    for (int col = 0; col <= cols; col++)
                    {
                        int i = row * stride + col;
                        uv[i] = new Vector2((float)col / cols, (float)row / rows);
                        vertices[i] = new Vector3(uv[i].x * 2f - 1f, uv[i].y * 2f - 1f, .5f);
                        colors[i] = Color.white;
                        if (row < rows && col < cols)
                        {
                            indices[index++] = i;
                            indices[index++] = i + stride;
                            indices[index++] = i + 1;
                            indices[index++] = i + 1;
                            indices[index++] = i + stride;
                            indices[index++] = i + stride + 1;
                        }
                    }
                }
                return new Mesh { vertices = vertices, colors = colors, uv = uv, triangles = indices };
            }

            /// <summary>回收比较用的网格与图形资源，不影响项目中的任何正式材质实例。</summary>
            public void Dispose()
            {
                _command.Release();
                _target.Release();
                UnityEngine.Object.DestroyImmediate(_target);
                UnityEngine.Object.DestroyImmediate(_sync);
                UnityEngine.Object.DestroyImmediate(_frame);
                UnityEngine.Object.DestroyImmediate(_quad);
            }
        }
    }
}
