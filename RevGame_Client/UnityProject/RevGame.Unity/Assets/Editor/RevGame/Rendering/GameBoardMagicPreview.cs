using System;
using System.IO;
using RevGame.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RevGame.Editor
{
    /// <summary>在独立预览场景绘制真实棋格，检查六章材质的GPU画面；不切换或保存用户正在编辑的场景。</summary>
    public static class GameBoardMagicPreview
    {
        private static readonly string[] Names = { "Chapter01_Tutorial", "Chapter02_Village", "Chapter03_Lake", "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Temple" };
        // 针对本轮新增的材质调节项逐个比较GPU输出；使用克隆材质，不改用户保存的参数。
        private static readonly string[][] IntensityControls =
        {
            new[] { "_NebulaStrength", "_StarStrength", "_RimStrength" },
            new[] { "_SunlightStrength", "_DappleStrength", "_FireflyStrength", "_RimStrength" },
            new[] { "_SoftLight", "_SoftShade", "_RimStrength" },
            new[] { "_MudStrength", "_MudContrast", "_EddyStrength", "_BubbleStrength", "_RimStrength" },
            new[] { "_CrystalStrength", "_GlintStrength", "_CrackStrength", "_FrostStrength", "_SnowStrength", "_ColdShade", "_IceContrast", "_RimStrength" },
            new[] { "_RayStrength", "_HaloStrength", "_DiamondStrength", "_ShaftStrength", "_LightContrast", "_RimStrength", "_RimPulse" }
        };
        private const int Size = 960;

        /// <summary>每格 96 像素，整盘 RGBA32 约 2.85 MiB。只给当前章保留一张图。</summary>
        private const int Resolution = 864;

        /// <summary>在编辑态按实际战斗变体烘焙，临时渲染资源由本次请求持有。</summary>
        public static string Bake()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("只允许编辑态重烘棋盘");
            }
            bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
            bool srgb = GL.sRGBWrite;
            RenderTexture previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(Resolution, Resolution, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, true);
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                foreach (string name in Names)
                {
                    BakeChapter(name, target, pixels);
                }
                AssetDatabase.SaveAssets();
                GL.sRGBWrite = srgb;
                return CaptureBoard(true);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncCompilation;
                GL.sRGBWrite = srgb;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
            }
        }

        /// <summary>第四章只保留实战底层。编辑器的完整特效仍供调参预览。</summary>
        private static void UseBattlePattern(Material material, string name)
        {
            if (name == "Chapter04_Swamp")
            {
                material.EnableKeyword("REVGAME_SWAMP_BOARD_BASE");
            }
        }

        /// <summary>一次读回一组线性光照，保持行序与世界坐标从下到上一致。</summary>
        private static Color32[] Sample(Material material, RenderTexture target, Texture2D pixels, float seconds)
        {
            material.SetFloat("_PreviewTime", seconds);
            GL.sRGBWrite = false;
            Graphics.Blit(Texture2D.whiteTexture, target, material, 0);
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, Resolution, Resolution), 0, 0);
            return pixels.GetPixels32();
        }

        /// <summary>两次采样合并成一张独立 Sprite。透明通道存数据，禁止透明扩边和有损压缩。</summary>
        private static void BakeChapter(string name, RenderTexture target, Texture2D pixels)
        {
            string prefix = "Assets/GameRes/Material/Board/" + name;
            var asset = AssetDatabase.LoadAssetAtPath<Material>(prefix + "_Surface.mat");
            var source = new Material(asset);
            string path = prefix + "_Frames.png";
            try
            {
                UseBattlePattern(source, name);
                source.EnableKeyword("REVGAME_BOARD_BAKE");
                Color32[] first = Sample(source, target, pixels, 0);
                Color32[] last = Sample(source, target, pixels, 4);
                if (ShaderUtil.ShaderHasError(source.shader) || Difference(first, last) < .00001)
                {
                    throw new InvalidOperationException("烘焙失败或没有动态差异：" + name);
                }
                for (int i = 0; i < first.Length; i++)
                {
                    first[i].b = last[i].r;
                    first[i].a = last[i].g;
                }
                pixels.SetPixels32(first);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.sRGBTexture = false;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
            importer.assetBundleName = "background_" + name.ToLowerInvariant();
            importer.SaveAndReimport();
            var frame = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (frame == null || frame.texture.width != Resolution || frame.texture.height != Resolution)
            {
                throw new InvalidOperationException("检查棋盘光照图尺寸：" + path);
            }
            // Sprite.texture 可能是编辑器的临时打包页，必须绑定源文件的持久化 Texture2D。
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null || !EditorUtility.IsPersistent(texture))
            {
                throw new InvalidOperationException("格面贴图缺少持久化引用：" + path);
            }
            asset.SetTexture("_BoardFrames", texture);
            EditorUtility.SetDirty(asset);
        }

        /// <summary>普通预览保留原始调参路径。</summary>
        public static string Capture()
        {
            return CaptureBoard(false);
        }

        /// <summary>同相机、相同格面、同一落点帧比较两条路径。只在重烘时额外测量。</summary>
        private static string CaptureBoard(bool compare)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("棋盘离屏预览只能在编辑态运行");
            }
            const string folder = "Temp/BoardMagicPreview";
            Directory.CreateDirectory(folder);
            Scene scene = EditorSceneManager.NewPreviewScene();
            RenderTexture target = null;
            Texture2D readback = null;
            Material surface = null;
            Material placement = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameRes/Board/Tile/BoardCell.prefab");
                Material placementAsset = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameRes/Material/Board/PlacementMagic.mat");

                if (prefab == null || placementAsset == null)
                {
                    throw new InvalidOperationException("棋格预制体或落点材质缺失");
                }
                placement = new Material(placementAsset) { hideFlags = HideFlags.HideAndDontSave };
                var cells = new SpriteRenderer[81];
                for (int y = 0; y < 9; y++)
                {
                    for (int x = 0; x < 9; x++)
                    {
                        // 真实预制体保留九宫格网格和Sprite UV；只对本次预览的实例替换材质。
                        GameObject cell = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                        cell.transform.position = new Vector3((x - 4) * Consts.CellSize, (y - 4) * Consts.CellSize, 0);
                        cells[y * 9 + x] = cell.GetComponent<SpriteRenderer>();
                        SpriteRenderer marker = cell.transform.Find("可落点").GetComponent<SpriteRenderer>();
                        marker.sharedMaterial = placement;
                        marker.enabled = (x == 1 && y == 2) || (x == 3 && y == 4) || (x == 5 && y == 6) || (x == 7 && y == 3);
                    }
                }
                var cameraObject = new GameObject("棋盘离屏验收相机", typeof(Camera));
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                Camera camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 5.42f;
                camera.transform.position = new Vector3(0, 0, -10);
                camera.nearClipPlane = .1f;
                camera.farClipPlane = 30f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.06f, .09f, .13f, 1);
                camera.scene = scene;
                target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32);
                target.Create();
                camera.targetTexture = target;
                readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
                var results = new string[Names.Length];
                int controlCount = 0;
                for (int chapter = 0; chapter < Names.Length; chapter++)
                {
                    string name = Names[chapter];
                    Material asset = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameRes/Material/Board/" + name + "_Surface.mat");

                    if (asset == null || asset.shader == null || !asset.shader.isSupported || ShaderUtil.ShaderHasError(asset.shader))
                    {
                        throw new InvalidOperationException("章节材质或Shader不可用：" + name);
                    }
                    surface = new Material(asset) { hideFlags = HideFlags.HideAndDontSave };
                    foreach (SpriteRenderer cell in cells)
                    {
                        cell.sharedMaterial = surface;
                    }
                    Color32[] first = Render(camera, target, readback, surface, placement, 0, folder + "/" + name + "_t0.png");
                    Color32[] second = Render(camera, target, readback, surface, placement, 4, folder + "/" + name + "_t4.png");
                    double change = Difference(first, second);

                    if (change < .0005)
                    {
                        throw new InvalidOperationException("四秒前后几乎无像素变化：" + name + " / " + change.ToString("F5"));
                    }
                    results[chapter] = name + "=" + change.ToString("F4");

                    if (chapter < IntensityControls.Length)
                    {
                        foreach (string property in IntensityControls[chapter])
                        {
                            if (!surface.HasProperty(property))
                            {
                                throw new InvalidOperationException("材质缺少调节项：" + name + "/" + property);
                            }
                            float original = surface.GetFloat(property);
                            surface.SetFloat(property, 0f);
                            Color32[] disabled = Render(camera, target, readback, surface, placement, 0, null);
                            surface.SetFloat(property, 1f);
                            Color32[] enabled = Render(camera, target, readback, surface, placement, 0, null);

                            if (Difference(disabled, enabled) < .00003)
                            {
                                throw new InvalidOperationException("材质调节没有改变GPU输出：" + name + "/" + property);
                            }
                            surface.SetFloat(property, original);
                            controlCount++;
                        }
                    }

                    if (compare)
                    {
                        UseBattlePattern(surface, name);
                        string prefix = folder + "/" + name;
                        var before = Render(camera, target, readback, surface, placement, 0, prefix + "_source.png");
                        var end = Render(camera, target, readback, surface, placement, 4, null);
                        surface.EnableKeyword("REVGAME_BOARD_LITE");
                        var after = Render(camera, target, readback, surface, placement, 0, prefix + "_lite.png");
                        var last = Render(camera, target, readback, surface, placement, 4, prefix + "_lite4.png");
                        Render(camera, target, readback, surface, placement, 2, prefix + "_mid.png");
                        double error = Math.Max(Difference(before, after), Difference(end, last));
                        if (error > .012 || Difference(after, last) < .0003)
                        {
                            throw new InvalidOperationException("格面端点或动态不符：" + name + " / " + error + " / " + Difference(after, last));
                        }
                        results[chapter] = name + " 端点误差=" + error.ToString("F5") +
                            " 动态=" + Difference(after, last).ToString("F5") + " " + CompareCost(camera, target, readback, surface);
                    }
                    Object.DestroyImmediate(surface);
                    surface = null;
                }
                return "真实格子离屏预览：" + folder + "；六章" + controlCount + "项材质强度调节均改变GPU输出；格面数据 " + string.Join(", ", results);
            }
            finally
            {
                RenderTexture.active = previous;

                if (surface != null)
                {
                    Object.DestroyImmediate(surface);
                }
                if (placement != null)
                {
                    Object.DestroyImmediate(placement);
                }
                if (readback != null)
                {
                    Object.DestroyImmediate(readback);
                }
                if (target != null)
                {
                    target.Release();
                    Object.DestroyImmediate(target);
                }
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
        /// <summary>交替顺序预热再测中位数。包含相机提交与读回等待，仅用于同机相对比较。</summary>
        private static string CompareCost(Camera camera, RenderTexture target, Texture2D pixels, Material surface)
        {
            var old = new double[9];
            var lite = new double[9];
            for (int pair = -1; pair < old.Length; pair++)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    bool baked = ((pair + pass) & 1) == 0;
                    if (baked)
                    {
                        surface.EnableKeyword("REVGAME_BOARD_LITE");
                    }
                    else
                    {
                        surface.DisableKeyword("REVGAME_BOARD_LITE");
                    }
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    for (int frame = 0; frame < 8; frame++)
                    {
                        camera.Render();
                    }
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    timer.Stop();
                    if (pair >= 0)
                    {
                        (baked ? lite : old)[pair] = timer.Elapsed.TotalMilliseconds / 8;
                    }
                }
            }
            Array.Sort(old);
            Array.Sort(lite);
            return "离屏中位毫秒 " + old[4].ToString("F3") + " -> " + lite[4].ToString("F3");
        }

        /// <summary>固定落点时钟，读取同一相机的完整画面。</summary>
        private static Color32[] Render(Camera camera, RenderTexture target, Texture2D readback, Material surface, Material placement, float seconds, string path)
        {
            surface.SetFloat("_PreviewTime", seconds);
            // 落点保持同一帧，时间差异只来自章节格面，不能靠落点自身的旋转冒充格面动态。
            placement.SetFloat("_PreviewTime", 0f);
            camera.Render();
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            readback.Apply();
            Color32[] pixels = readback.GetPixels32();

            if (path != null)
            {
                File.WriteAllBytes(path, readback.EncodeToPNG());
            }
            return pixels;
        }
        private static double Difference(Color32[] first, Color32[] second)
        {
            double sum = 0;
            int count = 0;
            for (int i = 0; i < first.Length; i += 8)
            {
                sum += Math.Abs(first[i].r - second[i].r) + Math.Abs(first[i].g - second[i].g) + Math.Abs(first[i].b - second[i].b);
                count++;
            }
            return sum / (count * 3d * 255d);
        }
    }
}
