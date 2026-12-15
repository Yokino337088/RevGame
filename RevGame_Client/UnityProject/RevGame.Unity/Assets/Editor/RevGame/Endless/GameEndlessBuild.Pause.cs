using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>无尽暂停页的无字画稿导入和布局配方，复用无尽 HUD 已加载的菜单图集。</summary>
    public static partial class GameEndlessBuild
    {
        /// <summary>所有暂停插画只在无尽菜单目录登记一份。</summary>
        private const string RestArt = "EndlessMenu/EndlessRest";

        /// <summary>只更新暂停分支，不重建无尽场景和其它 HUD 控件。</summary>
        public static void ImportPauseArt()
        {
            const string path = "Assets/GameRes/UI/Panel/Endless/EndlessHudPanel.prefab";
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
            {
                throw new InvalidOperationException("请在编辑态关闭无尽 HUD 的 Prefab Stage 后重制暂停菜单。");
            }
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/B_晨光棋院_决斗回放"));
            GamePvpBuild.ImportPaperSprite(RestArt + "Garden", File.ReadAllBytes(Path.Combine(folder, "05_云庭沙漏_无尽暂停.png")), Vector4.zero, 2048);
            ImportPauseSheet(Path.Combine(folder, "06_无尽暂停_操作三联.png"), 1672, 941,
                ("Resume", new RectInt(14, 82, 1644, 246), 1024),
                ("Save", new RectInt(14, 354, 1644, 246), 1024),
                ("Finish", new RectInt(14, 630, 1644, 246), 1024));
            // 右上角的罗盘是备选插画，不在面板使用，不进正式资源包。
            ImportPauseSheet(Path.Combine(folder, "07_无尽暂停_珐琅控件.png"), 1774, 887,
                ("Close", new RectInt(230, 52, 436, 436), 256),
                ("On", new RectInt(106, 564, 664, 300), 256),
                ("Off", new RectInt(998, 564, 664, 300), 256));

            GameObject hud = PrefabUtility.LoadPrefabContents(path);
            try
            {
                ConfigurePauseMenu(hud.transform);
                if (PrefabUtility.SaveAsPrefabAsset(hud, path) == null)
                {
                    throw new InvalidOperationException("未能保存无尽暂停菜单。");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(hud);
            }
        }

        /// <summary>坐标按画稿左上角记录，读取像素时才换到 Unity 左下角原点。画稿尺寸变化时拒绝错切。</summary>
        private static void ImportPauseSheet(string path, int width, int height, params (string Name, RectInt Rect, int Limit)[] rows)
        {
            var sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!sheet.LoadImage(File.ReadAllBytes(path)) || sheet.width != width || sheet.height != height)
                {
                    throw new InvalidDataException(path);
                }
                foreach (var row in rows)
                {
                    RectInt area = row.Rect;
                    var slice = new Texture2D(area.width, area.height, TextureFormat.RGBA32, false);
                    try
                    {
                        slice.SetPixels(sheet.GetPixels(area.x, height - area.yMax, area.width, area.height));
                        slice.Apply();
                        GamePvpBuild.ImportPaperSprite(RestArt + row.Name, slice.EncodeToPNG(), Vector4.zero, row.Limit);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(slice);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        /// <summary>重复制作时复用同名节点及本地文件 ID，所有位置都相对 HUD 的安全设计框。</summary>
        private static GameObject PauseNode(Transform parent, string name, float left, float bottom, float right, float top)
        {
            Transform existing = parent.Find(name);
            if (existing == null)
            {
                return Rect(name, parent, left, bottom, right, top);
            }
            SetEntryRect(existing, left, bottom, right, top);
            return existing.gameObject;
        }

        /// <summary>贴图使用完整矩形，按钮透明边缘也保留矩形热区，图标不参与射线。</summary>
        private static Image PauseImage(GameObject node, string sprite, bool input)
        {
            if (!node.TryGetComponent(out Image image))
            {
                image = node.AddComponent<Image>();
            }
            GameCombatUiBuild.ApplyArt(image, RestArt + sprite, input);
            return image;
        }

        /// <summary>沿用项目字体。祝福较多或存档失败时允许换行和缩字，文字不盖住图章。</summary>
        private static Text PauseLabel(GameObject node, string text, int size, Color color)
        {
            if (!node.TryGetComponent(out Text label))
            {
                label = node.AddComponent<Text>();
            }
            label.font = GameAssetBuilder.Font();
            label.text = text;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = size;
            label.color = color;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 22;
            label.resizeTextMaxSize = size;
            label.raycastTarget = false;
            return label;
        }

        /// <summary>由父按钮接收点击，绑定路径与原弹层一致。</summary>
        private static void PauseButton(GameObject node, Graphic graphic)
        {
            if (!node.TryGetComponent(out Button button))
            {
                button = node.AddComponent<Button>();
            }
            button.targetGraphic = graphic;
        }

        /// <summary>固定的三项操作从上到下排列。两侧预留图标空间，七字重试文案也能居中。</summary>
        private static void PauseAction(Transform menu, int index, string sprite, string caption, Color color)
        {
            float top = .706f - .17f * index;
            GameObject node = PauseNode(menu, "choice" + index, .24f, top - .139f, .76f, top);
            PauseButton(node, PauseImage(node, sprite, true));
            PauseLabel(PauseNode(node.transform, "label", .226f, .105f, .774f, .895f), caption, 45, color);
        }

        /// <summary>暂停底板与 HUD 一同等比缩放。开关的文字覆盖整块点击区，滑块由暂停状态驱动。</summary>
        private static void ConfigurePauseMenu(Transform root)
        {
            Transform menu = PauseNode(root, "pauseMenu", .09f, .09f, .91f, .91f).transform;
            PauseImage(menu.gameObject, "Garden", true);
            Color ink = new Color32(17, 54, 66, 255);
            PauseLabel(PauseNode(menu, "heading", .33f, .82f, .67f, .924f), "已暂停", 65, ink);
            PauseLabel(PauseNode(menu, "title", .232f, .716f, .768f, .818f), "还没有祝福", 35, ink);
            PauseAction(menu, 0, "Resume", "继续战斗", new Color32(255, 249, 216, 255));
            PauseAction(menu, 1, "Save", "保存并退出", ink);
            PauseAction(menu, 2, "Finish", "结束本局", new Color32(125, 37, 34, 255));

            GameObject toggle = PauseNode(menu, "reroll", .402f, .055f, .598f, .169f);
            Text label = PauseLabel(PauseNode(toggle.transform, "label", 0, 0, 1, 1), "屏幕抖动", 36, ink);
            label.alignment = TextAnchor.MiddleLeft;
            label.raycastTarget = true;
            PauseButton(toggle, label);
            GameObject on = PauseNode(toggle.transform, "on", .56f, .195f, 1, .805f);
            GameObject off = PauseNode(toggle.transform, "off", .56f, .195f, 1, .805f);
            PauseImage(on, "On", false).preserveAspect = true;
            PauseImage(off, "Off", false).preserveAspect = true;
            on.SetActive(false);
            off.SetActive(true);

            GameObject close = PauseNode(menu, "modalClose", .886f, .866f, .946f, .972f);
            Image cross = PauseImage(close, "Close", true);
            cross.preserveAspect = true;
            PauseButton(close, cross);
            menu.gameObject.SetActive(false);
        }
    }
}
