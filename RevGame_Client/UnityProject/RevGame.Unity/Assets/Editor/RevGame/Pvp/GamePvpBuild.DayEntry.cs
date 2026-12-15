using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>晨光棋院只更新玩家对战首页，保留八个既有按钮及各自的事件路径。</summary>
    public static partial class GamePvpBuild
    {
        /// <summary>正式菜单美术目录，已有横牌在原路径更新，单独新增入口底图和返回键。</summary>
        private const string DayArt = "Assets/GameRes/Art/UI/PvpMenu/";
        /// <summary>按从上到下、从左到右的顺序列出按钮名，分别对应两张四联图。</summary>
        private static readonly string[] DayButtons = { "server", "lan", "computer", "local", "back", "tutorialReplay", "agentSettings", "duelReplays" };
        /// <summary>入口独立返回键避免影响其他三个菜单的旧按钮边距。</summary>
        private static readonly string[] DaySprites = { "PvpServerButton", "PvpLanButton", "PvpComputerButton", "PvpLocalButton",
            "PvpDayBack", "PvpGoTutorialButton", "PvpAgentButton", "PvpDuelReplayButton" };

        /// <summary>从审定原图无损取出各行。切片坐标来自顶边，第一张星塔额外保留塔尖光芒。</summary>
        public static string ImportDayEntry()
        {
            const string path = "Assets/GameRes/UI/Panel/Pvp/Menu/PvpEntryPanel.prefab";
            if (UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
            {
                throw new InvalidOperationException("请先关闭正在编辑的玩家对战入口");
            }
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/B_晨光棋院"));
            ImportDaySprite("PvpDayPlate", File.ReadAllBytes(Path.Combine(folder, "01_晴昼羊皮卷.png")), false);
            SliceButtons(Path.Combine(folder, "02_横版模式牌_四联.png"), 0, 1536, 1024, new[] { 9, 274, 517, 760 }, 238);
            SliceButtons(Path.Combine(folder, "03_功能横钮_四联.png"), 4, 1159, 1358, new[] { 64, 387, 711, 1036 }, 280);
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                StyleDayEntry(root.transform);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("玩家对战入口保存失败");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            return "晨光棋院底图及八个横版入口已装配";
        }

        /// <summary>校验原图尺寸后按行切分，临时纹理均在编辑器内释放。</summary>
        private static void SliceButtons(string file, int start, int width, int height, int[] rows, int rowHeight)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!source.LoadImage(File.ReadAllBytes(file)) || source.width != width || source.height != height)
                {
                    throw new InvalidDataException("原图尺寸不符合切片表：" + file);
                }
                Color32[] pixels = source.GetPixels32();
                for (int i = 0; i < rows.Length; i++)
                {
                    int h = start + i == 0 ? 261 : rowHeight;
                    var slice = new Texture2D(width, h, TextureFormat.RGBA32, false);
                    try
                    {
                        var data = new Color32[width * h];
                        Array.Copy(pixels, (height - rows[i] - h) * width, data, 0, data.Length);
                        slice.SetPixels32(data);
                        slice.Apply();
                        ImportDaySprite(DaySprites[start + i], slice.EncodeToPNG(), start == 4);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(slice);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        /// <summary>保留原 GUID。横牌整图取样，功能钮只沿横向伸缩中间的空纸面。</summary>
        private static void ImportDaySprite(string name, byte[] bytes, bool footer)
        {
            ImportPaperSprite("PvpMenu/" + name, bytes, footer ? new Vector4(386, 0, 166, 0) : Vector4.zero);
        }

        /// <summary>对战与无尽共用晨光棋院的单图导入设置。按各自图集目录写入，保留 GUID 并限制导入长边。</summary>
        internal static void ImportPaperSprite(string relativeName, byte[] bytes, Vector4 border, int sizeLimit = 0)
        {
            string path = "Assets/GameRes/Art/UI/" + relativeName + ".png";
            File.WriteAllBytes(path, bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            if (sizeLimit > 0)
            {
                importer.maxTextureSize = sizeLimit;
            }
            importer.SaveAndReimport();
            SetBorder(relativeName, border, true);
        }

        /// <summary>按 1920×1080 设计稿居中排版。底图铺屏，交互节点始终留在安全设计框。</summary>
        private static void StyleDayEntry(Transform root)
        {
            var scene = root.Find("screenBackground").GetComponent<Image>();
            scene.material = null;
            scene.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(DayArt + "PvpDayPlate.png");
            scene.type = Image.Type.Simple;
            // 旧底板只用作首次询问的模板，普通菜单不叠第二层纸。
            root.Find("background").GetComponent<Image>().enabled = false;
            var heading = root.Find("heading").GetComponent<Text>();
            heading.fontSize = 66;
            heading.color = new Color32(16, 53, 55, 255);
            PlaceDay(heading.rectTransform, 960, 87, 800, 100);
            var subtitle = root.Find("subtitle").GetComponent<Text>();
            subtitle.fontSize = 27;
            subtitle.color = new Color32(98, 64, 36, 255);
            PlaceDay(subtitle.rectTransform, 960, 153, 900, 54);
            if (root.Find("titleTrim") == null)
            {
                Transform trim = Rect("titleTrim", root, 0, 0, 1, 1);
                foreach (int sign in new[] { -1, 1 })
                {
                    DayTrim(trim, sign, "rule", 264, 160, 2, 0);
                    DayTrim(trim, sign, "gem", 166, 15, 15, 45);
                    DayTrim(trim, sign, "tip", 348, 8, 8, 45);
                }
            }
            float[] centers = { 454, 740, 1058, 1410 };
            float[] widths = { 244, 288, 308, 356 };
            for (int i = 0; i < DayButtons.Length; i++)
            {
                Image image = root.Find(DayButtons[i]).GetComponent<Image>();
                image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(DayArt + DaySprites[i] + ".png");
                image.preserveAspect = false;
                Text label = image.transform.Find("label").GetComponent<Text>();
                label.color = new Color32(20, 43, 54, 255);
                label.supportRichText = true;
                label.resizeTextForBestFit = false;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                if (i < 4)
                {
                    image.type = Image.Type.Simple;
                    float h = image.sprite.rect.height * 1078f / image.sprite.rect.width;
                    PlaceDay(image.rectTransform, 960, 280 + i * 175 - (i == 0 ? 8 : 0), 1078, h);
                    label.fontSize = i == 0 ? 39 : 38;
                    label.lineSpacing = .94f;
                    PlaceDay(label.rectTransform, 539, h * .5f + (i == 0 ? 8 : 0), 528, 120, 1078, h);
                }
                else
                {
                    int j = i - 4;
                    image.type = Image.Type.Sliced;
                    image.pixelsPerUnitMultiplier = 280f / 86f;
                    PlaceDay(image.rectTransform, centers[j], 982, widths[j], 86);
                    label.fontSize = 28;
                    PlaceDay(label.rectTransform, widths[j] * .5f + 28, 43, widths[j] - 112, 70, widths[j], 86);
                }
            }
        }

        /// <summary>标题两侧的金线和菱形只作为装饰，不参与按钮射线。</summary>
        private static void DayTrim(Transform parent, int sign, string name, float distance, float width, float height, float angle, float y = 90)
        {
            var rect = Rect(name + sign, parent, 0, 0, 1, 1);
            PlaceDay(rect, 960 + sign * distance, y, width, height);
            rect.localRotation = Quaternion.Euler(0, 0, angle);
            var ink = rect.gameObject.AddComponent<Image>();
            ink.color = new Color32(147, 96, 35, 255);
            ink.raycastTarget = false;
        }

        /// <summary>把左上起算的画稿像素位置换成父节点锚点，重做时不累积偏移。</summary>
        private static void PlaceDay(RectTransform rect, float x, float y, float width, float height, float parentWidth = 1920, float parentHeight = 1080)
        {
            rect.anchorMin = new Vector2((x - width / 2) / parentWidth, 1 - (y + height / 2) / parentHeight);
            rect.anchorMax = new Vector2((x + width / 2) / parentWidth, 1 - (y - height / 2) / parentHeight);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
