// ============================================================
// RevTaRender.cs —— 离屏绘制与 PNG 烘焙
//
// 【为什么】画面可由 Shader 和材质资产重现，无需开场景、挂相机或改原材质。
// 【共用】窗口预览、自动化预览、烘焙和 GPU 采样使用同一套绘制输入。
// ============================================================
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Revolution.Editor
{
    /// <summary>绘制一个固定视口中的 UV 平面。实例只拥有自己的材质副本、网格、命令和渲染目标。</summary>
    internal sealed class RevTaRender : IDisposable
    {
        /// <summary>限制失控的画布分配，按有效像素计数。</summary>
        internal const int MaxPixels = 16 * 1024 * 1024;

        /// <summary>单张图像轴长的上限，仍需符合当前 GPU 的纹理尺寸支持。</summary>
        internal const int MaxAxis = 8192;

        /// <summary>共享预览和写入步骤的设置，其生命周期由本次操作拥有。</summary>
        private readonly RevTaRenderInput _input;

        /// <summary>只在临时副本上设置输入纹理和时间，销毁时不接触正式资产。</summary>
        private Material _material;

        /// <summary>全屏平面，带 UV、法线、切线和白色顶点色。</summary>
        private Mesh _quad;

        /// <summary>整个操作重复使用同一块颜色与深度目标。</summary>
        private RenderTexture _target;

        /// <summary>重复记录 DrawMesh，计时时可在绘制范围两端加 GPU 采样标记。</summary>
        private CommandBuffer _command;

        /// <summary>使用指定项目资产或窗口已选对象创建独立渲染靶。构造失败时也回收已分配对象。</summary>
        internal RevTaRender(RevTaRenderInput input, Object source = null)
        {
            _input = input;
            RequireGraphics();
            ValidateSize(input.width, input.height);
            RequireFinite(input.time, "time");
            try
            {
                _material = OpenMaterial(source != null ? source : LoadSource(input.source));
                if (!_material.shader.isSupported || ShaderUtil.ShaderHasError(_material.shader))
                {
                    throw new InvalidOperationException("当前图形 API 无法使用此 Shader，请检查 Shader 编译消息：" + _material.shader.name);
                }
                if (input.pass < 0 || input.pass >= _material.passCount)
                {
                    throw new ArgumentException("pass 超出当前材质的 Pass 范围。先检查材质或 Shader 的 Pass 列表。");
                }
                if (!string.IsNullOrWhiteSpace(input.inputTexture))
                {
                    int property = RequireProperty(_material.shader, input.textureProperty);
                    if (_material.shader.GetPropertyType(property) != ShaderPropertyType.Texture ||
                        _material.shader.GetPropertyTextureDimension(property) != TextureDimension.Tex2D)
                    {
                        throw new ArgumentException("textureProperty 需要指向 2D 贴图属性。");
                    }
                    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(input.inputTexture);
                    if (texture == null)
                    {
                        throw new ArgumentException("找不到 Texture2D：" + input.inputTexture);
                    }
                    _material.SetTexture(input.textureProperty, texture);
                }
                if (!string.IsNullOrWhiteSpace(input.timeProperty))
                {
                    int property = RequireProperty(_material.shader, input.timeProperty);
                    ShaderPropertyType kind = _material.shader.GetPropertyType(property);
                    if (kind != ShaderPropertyType.Float && kind != ShaderPropertyType.Range)
                    {
                        throw new ArgumentException("timeProperty 需要指向 Shader 暴露的 Float 或 Range。");
                    }
                }

                // 清空颜色与深度后，每次都以同样的相机变换绘制，避免继承场景相机的方向或视口。
                _quad = CreateQuad();
                var color = input.linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
                _target = new RenderTexture(input.width, input.height, 24, RenderTextureFormat.ARGB32, color)
                {
                    name = "Revolution TA Offscreen", hideFlags = HideFlags.HideAndDontSave,
                    useMipMap = false, autoGenerateMips = false, antiAliasing = 1, wrapMode = TextureWrapMode.Clamp
                };
                if (!_target.Create())
                {
                    throw new InvalidOperationException("GPU 未能创建离屏渲染目标。");
                }
                _command = new CommandBuffer { name = "Revolution TA Offscreen" };
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>取渲染目标的原生纹理。仅 D3D11 计时入口会在创建时查询，并使用相同图形设备。</summary>
        internal IntPtr NativeTexture() => _target.GetNativeTexturePtr();

        /// <summary>向独立目标提交实际绘制。GPU 查询只围住指定次数的 DrawMesh，清屏和 CPU 读回在范围之外。</summary>
        internal void Draw(float time, int draws = 1, IntPtr gpuEvent = default, int ticket = 0)
        {
            RenderTexture previous = RenderTexture.active;
            bool previousSrgb = GL.sRGBWrite;
            try
            {
                if (!string.IsNullOrWhiteSpace(_input.timeProperty))
                {
                    _material.SetFloat(_input.timeProperty, time);
                }

                GL.sRGBWrite = _target.sRGB;
                _command.Clear();
                _command.SetRenderTarget(_target);
                _command.SetViewport(new Rect(0, 0, _input.width, _input.height));
                _command.ClearRenderTarget(true, true, Color.clear);
                _command.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                if (gpuEvent != IntPtr.Zero)
                {
                    _command.IssuePluginEvent(gpuEvent, RevTaGpuNative.BeginId(ticket));
                }
                for (int index = 0; index < draws; index++)
                {
                    _command.DrawMesh(_quad, Matrix4x4.identity, _material, 0, _input.pass);
                }
                if (gpuEvent != IntPtr.Zero)
                {
                    _command.IssuePluginEvent(gpuEvent, RevTaGpuNative.EndId(ticket));
                }
                Graphics.ExecuteCommandBuffer(_command);
            }
            finally
            {
                RenderTexture.active = previous;
                GL.sRGBWrite = previousSrgb;
            }
        }

        /// <summary>读回整个颜色目标，传回纹理由调用者销毁。apply 用于需要再次上屏的预览。</summary>
        internal Texture2D Read(bool apply)
        {
            RenderTexture previous = RenderTexture.active;
            var pixels = new Texture2D(_input.width, _input.height, TextureFormat.RGBA32, false, _input.linear)
            {
                hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp
            };
            try
            {
                RenderTexture.active = _target;
                pixels.ReadPixels(new Rect(0, 0, _input.width, _input.height), 0, 0, false);
                if (apply)
                {
                    pixels.Apply(false);
                }
                return pixels;
            }
            catch
            {
                Object.DestroyImmediate(pixels);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        /// <summary>载入工程内的可编译 Shader 或材质，包内只读资产也可采样。</summary>
        internal static Object LoadSource(string path)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                (!path.StartsWith("Assets/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal)))
            {
                throw new ArgumentException("source 为 Assets 或 Packages 下的 Shader 或材质路径。");
            }
            Object asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset is Shader || asset is Material)
            {
                return asset;
            }
            // Shader Graph 的 Shader 在不同导入器版本可能位于子资产。
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader != null)
            {
                return shader;
            }
            throw new ArgumentException("找不到可用的 Shader 或材质：" + path);
        }

        /// <summary>建立可修改的材质副本，调用者负责销毁。Shader 输入采用它的默认属性。</summary>
        internal static Material OpenMaterial(Object source)
        {
            Material material;
            if (source is Material saved && saved.shader != null)
            {
                material = new Material(saved);
            }
            else if (source is Shader shader)
            {
                material = new Material(shader);
            }
            else
            {
                throw new ArgumentException("请选择带有 Shader 的材质，或直接选一个 Shader。");
            }
            material.hideFlags = HideFlags.HideAndDontSave;
            return material;
        }

        /// <summary>确认本次编辑器实际拥有图形设备；无 GPU 执行环境时提前结束。</summary>
        internal static void RequireGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                throw new InvalidOperationException("编辑器没有图形设备。请移除 -nographics，或连接已启用图形的 Unity。");
            }
        }

        /// <summary>按工具总像素和当前设备纹理宽高两重限制预检申请。</summary>
        internal static void ValidateSize(int width, int height)
        {
            int limit = Math.Min(MaxAxis, SystemInfo.maxTextureSize);
            if (width < 1 || height < 1 || width > limit || height > limit || (long)width * height > MaxPixels)
            {
                throw new ArgumentException($"尺寸需要在 1..{limit} 以内，总像素上限为 {MaxPixels:N0}。");
            }
        }

        /// <summary>拒绝着色器和采样计划无法可靠处理的无限值。</summary>
        internal static void RequireFinite(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new ArgumentException(name + " 必须为有限数值。");
            }
        }

        /// <summary>查显式声明的 Shader 属性。提前拦住打错的名字，避免生成看似成功的静止图集。</summary>
        private static int RequireProperty(Shader shader, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || shader.FindPropertyIndex(name) < 0)
            {
                throw new ArgumentException("Shader 没有声明此属性：" + name);
            }
            return shader.FindPropertyIndex(name);
        }

        /// <summary>生成完整 UV 对应的正面平面，顶点色与切线可供 Sprite 和常见纹理 Shader 使用。</summary>
        private static Mesh CreateQuad()
        {
            return new Mesh
            {
                name = "Revolution TA Quad",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { new Vector3(-1, -1, .5f), new Vector3(-1, 1, .5f), new Vector3(1, -1, .5f), new Vector3(1, 1, .5f) },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.one },
                normals = Enumerable.Repeat(Vector3.back, 4).ToArray(),
                tangents = Enumerable.Repeat(new Vector4(1, 0, 0, 1), 4).ToArray(),
                colors = Enumerable.Repeat(Color.white, 4).ToArray(),
                triangles = new[] { 0, 1, 2, 2, 1, 3 }
            };
        }

        /// <summary>释放全部私有 GPU / Unity 对象；构造未完成时允许部分成员为空。</summary>
        public void Dispose()
        {
            _command?.Release();
            if (_target != null)
            {
                _target.Release();
                Object.DestroyImmediate(_target);
            }
            Object.DestroyImmediate(_quad);
            Object.DestroyImmediate(_material);
        }

        /// <summary>把一帧或整个循环写为 PNG。由窗口提供的取消检查只发生在落盘以前。</summary>
        internal static RevTaBakeResult Bake(RevTaBakeInput input, Object source = null, Func<int, int, bool> cancel = null)
        {
            RequireGraphics();
            ValidateSize(input.width, input.height);
            if (input.frames < 1 || input.frames > 64 || input.columns < 1 || input.columns > 64 || input.padding < 0 || input.padding > 16)
            {
                throw new ArgumentException("frames、columns 可取 1..64，padding 可取 0..16。");
            }

            // 图集采样不包含最后一个循环终点。让 Shader 自己定义时间曲线及首尾能否接上。
            bool animated = input.frames > 1;
            int columns = animated ? Math.Min(input.columns, input.frames) : 1;
            int rows = (input.frames + columns - 1) / columns;
            int padding = animated ? input.padding : 0;
            int stride = input.width + 2 * padding;
            int rowHeight = input.height + 2 * padding;
            int width = stride * columns;
            int height = rowHeight * rows;
            ValidateSize(width, height);
            if (animated)
            {
                RequireFinite(input.duration, "duration");
                RequireFinite(input.time + input.duration, "time + duration");
                if (string.IsNullOrWhiteSpace(input.timeProperty) || input.duration <= 0)
                {
                    throw new ArgumentException("动画图集需要可控的 timeProperty 和大于零的 duration。");
                }
            }

            string output = OutputPath(input);
            float step = animated ? input.duration / input.frames : 0f;
            byte[] png;
            using (var surface = new RevTaRender(input, source))
            {
                // 每次只读回当前帧。图集原点和 Unity UV 一致，从左下角开始排格子。
                Color32[] atlas = animated ? new Color32[width * height] : null;
                png = null;
                for (int index = 0; index < input.frames; index++)
                {
                    if (cancel?.Invoke(index, input.frames) == true)
                    {
                        throw new OperationCanceledException("已取消烘焙。");
                    }
                    surface.Draw(input.time + step * index);
                    Texture2D frame = surface.Read(false);
                    try
                    {
                        if (animated)
                        {
                            int x = index % columns * stride;
                            int y = index / columns * rowHeight;
                            Pack(atlas, width, frame.GetPixels32(), input.width, input.height, x, y, padding);
                        }
                        else
                        {
                            png = frame.EncodeToPNG();
                        }
                    }
                    finally
                    {
                        Object.DestroyImmediate(frame);
                    }
                }
                if (animated)
                {
                    var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, input.linear);
                    try
                    {
                        texture.SetPixels32(atlas);
                        png = texture.EncodeToPNG();
                    }
                    finally
                    {
                        Object.DestroyImmediate(texture);
                    }
                }
            }

            if (png == null || png.Length == 0)
            {
                throw new InvalidOperationException("PNG 编码没有输出。");
            }
            WritePng(input, output, png, width, height);
            return new RevTaBakeResult
            {
                output = input.output, fileBytes = png.Length, width = width, height = height, frameWidth = input.width, frameHeight = input.height,
                frames = input.frames, columns = columns, rows = rows, padding = padding, startTime = input.time, frameStep = step, srgb = !input.linear
            };
        }

        /// <summary>拷贝当前帧像素，格子四边和角落重复最近的有效像素。</summary>
        private static void Pack(Color32[] atlas, int stride, Color32[] frame, int width, int height, int x, int y, int padding)
        {
            for (int row = -padding; row < height + padding; row++)
            {
                int source = Mathf.Clamp(row, 0, height - 1) * width;
                int target = (y + row + padding) * stride + x;
                Array.Copy(frame, source, atlas, target + padding, width);
                for (int column = 0; column < padding; column++)
                {
                    atlas[target + column] = frame[source];
                    atlas[target + padding + width + column] = frame[source + width - 1];
                }
            }
        }

        /// <summary>只接受 Assets 下的普通 PNG 路径。目录联接或同名输入贴图不能作为写入目标。</summary>
        private static string OutputPath(RevTaBakeInput input)
        {
            string output = input.output;
            if (string.IsNullOrWhiteSpace(output) || !output.StartsWith("Assets/", StringComparison.Ordinal) || output.Contains("\\") ||
                !output.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                output.Split('/').Any(part => part.Length == 0 || part == "." || part == ".." || part.EndsWith(" ") ||
                    part.EndsWith(".") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            {
                throw new ArgumentException("output 需要是 Assets 下的 PNG 路径，例如 Assets/Bakes/Effect.png。");
            }
            string full = Path.GetFullPath(output);
            string directory = Path.GetFullPath(Application.dataPath);
            foreach (string part in output.Split('/').Skip(1))
            {
                if ((File.Exists(directory) || Directory.Exists(directory)) && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException("输出路径经过目录联接：" + directory);
                }
                directory = Path.Combine(directory, part);
            }
            if ((File.Exists(full) && (!input.overwrite || (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)) || Directory.Exists(full))
            {
                throw new InvalidOperationException("输出已存在或不是普通文件：" + output + "。可另选路径，或显式允许覆盖。");
            }
            if (string.Equals(output, input.inputTexture, StringComparison.OrdinalIgnoreCase) ||
                File.Exists(full + ".meta") && (File.GetAttributes(full + ".meta") & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("输出不能覆盖正在采样的输入贴图或链接元数据。");
            }
            return full;
        }

        /// <summary>成功编码后原子写出 PNG，再按图集的像素和通道契约导入。覆盖保留 Meta 和平台覆盖项。</summary>
        private static void WritePng(RevTaBakeInput input, string output, byte[] png, int width, int height)
        {
            // 在 Library 暂存，Unity 不会把中间文件看成新素材。文件全部编码后才提交目标路径。
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string staging = Path.GetFullPath("Library/RevTa-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(staging, png);
                if (File.Exists(output) && input.overwrite)
                {
                    File.Replace(staging, output, null);
                }
                else
                {
                    File.Move(staging, output);
                }
            }
            finally
            {
                File.Delete(staging);
            }

            AssetDatabase.ImportAsset(input.output, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            if (!(AssetImporter.GetAtPath(input.output) is TextureImporter importer))
            {
                throw new InvalidOperationException("PNG 已保存，Unity 尚未能导入此纹理：" + input.output);
            }
            int size = Math.Max(32, Mathf.NextPowerOfTwo(Math.Max(width, height)));
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !input.linear;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = size;
            importer.SaveAndReimport();
        }
    }
}
