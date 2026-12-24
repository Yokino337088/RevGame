using System;
using System.IO;
using RevGame.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Ink = RevGame.UI.SettingsInk.Style;
using Object = UnityEngine.Object;

namespace RevGame.Editor
{
    /// <summary>从正式控件的顶点生成透明 PNG。只在编辑器运行，运行时直接使用 Sprite Atlas V2 的切片。</summary>
    internal static class JadeSpriteBuild
    {
        /// <summary>与大厅其他按钮一起由 UIMenus 收集，使用全局唯一的切片名。</summary>
        private const string Folder = "Assets/GameRes/Art/UI/Jade";

        /// <summary>相同网格只生成一次。独立预览场景退出时回收临时对象和网格。</summary>
        internal static void Generate()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/Art/UI", "Jade");
            }
            var scene = EditorSceneManager.NewPreviewScene();
            var mesh = new Mesh();
            try
            {
                var root = new GameObject("SpriteSource", typeof(RectTransform));
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
                var ink = root.AddComponent<SettingsInk>();
                var window = (RectTransform)new GameObject("Window", typeof(RectTransform)).transform;
                window.SetParent(root.transform, false);
                foreach (Ink style in Enum.GetValues(typeof(Ink)))
                {
                    if (style >= Ink.DownloadEndless)
                    {
                        continue;
                    }
                    Render(ink, window, mesh, style, false);
                    if (style is Ink.Track or Ink.Switch or Ink.Choice or Ink.Dialog or Ink.Crest)
                    {
                        Render(ink, window, mesh, style, true);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>设计尺寸和可伸缩区域。通用伸缩底板以半尺寸入图集，小图标保留完整采样。</summary>
        private static void Render(SettingsInk ink, RectTransform window, Mesh mesh, Ink style, bool selected)
        {
            (int w, int h, int slice) = style switch
            {
                Ink.Landscape => (1160, 816, 0),
                Ink.Track => (80, 46, 14),
                Ink.Knob => (46, 46, 0),
                Ink.Badge => (94, 42, 23),
                Ink.Close => (70, 70, 0),
                Ink.Paper => (112, 88, 27),
                Ink.Choice or Ink.Gold => (140, 64, 27),
                Ink.Switch => (90, 46, 0),
                Ink.Rule => (1040, 18, 0),
                Ink.Campaign or Ink.Hourglass or Ink.Match or Ink.Exit or Ink.Source => (518, 98, 0),
                Ink.Album => (324, 78, 0),
                Ink.Cottage or Ink.Opening or Ink.Tutorial => (236, 78, 0),
                Ink.Crest => (720, 480, -1),
                Ink.Gear => (86, 86, 0),
                Ink.Recommended or Ink.Ready or Ink.Cleared or Ink.Locked => (418, 228, 0),
                Ink.Note => (810, 94, 0),
                Ink.Back => (308, 76, 0),
                Ink.EntryFrame => (880, 548, 0),
                Ink.Dialog => selected ? (1140, 514, 0) : (760, 400, 0),
                _ => (84, 84, -1)
            };
            ink.rectTransform.sizeDelta = new Vector2(w, h);
            window.sizeDelta = style == Ink.EntryFrame ? new Vector2(856, 188) : new Vector2(405.46f, 138.624f);
            window.anchoredPosition = new Vector2(0, style == Ink.EntryFrame ? 168 : 38.532f);
            ink.Configure(style, selected);
            ink.GenerateSource(mesh, window);
            int pad = slice < 0 ? 0 : 20;
            int down = style == Ink.Dialog && !selected ? 2 : 1;
            int width = (w + pad) / down;
            int height = (h + pad) / down;
            int samples = width > 500 ? 2 : 3;
            var pixels = Raster(mesh, width * samples, height * samples, (float)samples / down);
            string path = PathFor(style, selected);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                var output = new Color32[width * height];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Color sum = Color.clear;
                        for (int dy = 0; dy < samples; dy++)
                        {
                            for (int dx = 0; dx < samples; dx++)
                            {
                                sum += pixels[(y * samples + dy) * width * samples + x * samples + dx];
                            }
                        }
                        // 先平均预乘颜色再还原透明度，避免半透明边缘出现黑线。
                        if (sum.a > 0)
                        {
                            float alpha = sum.a / (samples * samples);
                            sum /= sum.a;
                            sum.a = alpha;
                            output[y * width + x] = sum;
                        }
                    }
                }
                texture.SetPixels32(output);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            // 源图保持无损，按平台压缩只交给最终的 Sprite Atlas V2。
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.alphaIsTransparency = true;
            importer.spriteBorder = Vector4.one * (slice > 0 ? slice + 10 : 0);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        /// <summary>按三角形顺序插值顶点颜色并叠加透明层，不依赖编辑器显卡的伽马或抗锯齿设置。</summary>
        private static Color[] Raster(Mesh mesh, int width, int height, float scale)
        {
            var positions = mesh.vertices;
            var colors = mesh.colors;
            int[] triangles = mesh.triangles;
            var pixels = new Color[width * height];
            Vector2 center = new Vector2(width, height) * .5f;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                Vector2 origin = center + (Vector2)positions[a] * scale;
                Vector2 u = (positions[b] - positions[a]) * scale;
                Vector2 v = (positions[c] - positions[a]) * scale;
                float d = u.x * v.y - u.y * v.x;
                if (Mathf.Abs(d) < .0001f)
                {
                    continue;
                }
                Vector2 low = Vector2.Max(Vector2.zero, origin + Vector2.Min(Vector2.zero, Vector2.Min(u, v)));
                Vector2 high = Vector2.Min(center * 2, origin + Vector2.Max(Vector2.zero, Vector2.Max(u, v)));
                for (int y = (int)low.y; y < high.y; y++)
                {
                    for (int x = (int)low.x; x < high.x; x++)
                    {
                        // 避开恰好落在共享边上的重复采样，防止两片半透明山脊叠出竖线。
                        float px = x + .5013f - origin.x, py = y + .5027f - origin.y;
                        float s = (px * v.y - py * v.x) / d, t = (py * u.x - px * u.y) / d;
                        if (s < 0 || t < 0 || s + t > 1)
                        {
                            continue;
                        }
                        Color src = colors[a] * (1 - s - t) + colors[b] * s + colors[c] * t;
                        int index = y * width + x;
                        float alpha = src.a;
                        src.a = 1;
                        pixels[index] = src * alpha + pixels[index] * (1 - alpha);
                    }
                }
            }
            return pixels;
        }

        /// <summary>导入已确认的下载图标，保留其余设置控件与菜单图集。</summary>
        public static void DownloadArt()
        {
            string source = Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/03_PNG素材/资源下载");
            foreach (Ink style in Enum.GetValues(typeof(Ink)))
            {
                if (style < Ink.DownloadEndless)
                {
                    continue;
                }
                string path = PathFor(style, false);
                File.Copy(Path.Combine(source, style + ".png"), path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            const string prefab = "Assets/GameRes/UI/Panel/Settings/AudioSettingsPanel.prefab";
            using (var scope = new PrefabUtility.EditPrefabContentsScope(prefab))
            {
                Assign(scope.prefabContentsRoot);
            }

        }

        /// <summary>按用途分配图片，保留动态状态的切换图，避免每个面板都直接持有全套切片。</summary>
        internal static void Assign(GameObject root)
        {
            var palette = root.GetComponent<JadePalette>() ?? root.AddComponent<JadePalette>();
            var pictures = new Sprite[Enum.GetValues(typeof(Ink)).Length * 2];
            foreach (Ink style in Enum.GetValues(typeof(Ink)))
            {
                bool include = root.name switch
                {
                    "HomePanel" => style >= Ink.Campaign && style <= Ink.Tutorial,
                    "LevelSelectPanel" => style is Ink.Back or Ink.Note or Ink.Gear or Ink.Crest || style >= Ink.Recommended && style <= Ink.Locked,
                    "AudioSettingsPanel" => style <= Ink.Rule || style >= Ink.DownloadEndless,
                    "GameMessageBoxPanel" => style is Ink.EntryFrame or Ink.Choice or Ink.Close or Ink.Dialog,
                    _ => false
                };
                if (!include)
                {
                    continue;
                }
                for (int i = 0; i <= 1; i++)
                {
                    if (style == Ink.Crest && (i == 1) != (root.name == "LevelSelectPanel"))
                    {
                        continue;
                    }
                    if (i == 1 && style is not (Ink.Track or Ink.Switch or Ink.Choice or Ink.Dialog or Ink.Crest))
                    {
                        continue;
                    }
                    var path = PathFor(style, i == 1);
                    pictures[(int)style * 2 + i] = AssetDatabase.LoadAssetAtPath<Sprite>(path) ??
                        throw new InvalidOperationException("未导入矢量切片 " + path);
                }
            }
            palette.BindPictures(pictures);
        }

        /// <summary>图集切片使用独立前缀，不与旧 UI 同名。</summary>
        private static string PathFor(Ink style, bool selected)
        {
            return Folder + "/Jade_" + style + (selected ? "_On" : "") + ".png";
        }
    }
}
