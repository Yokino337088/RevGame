using System;
using System.IO;
using RevGame.Pvp;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>按晨光棋院审定稿装配联机子页，保留原有控件和绑定。</summary>
    public static partial class GamePvpBuild
    {
        /// <summary>仅导入两页用到的原图，按切片表左下角坐标读取四联图。</summary>
        public static string ImportNetworkArt()
        {
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/B_晨光棋院_联机与服务器"));
            ImportDaySprite("PvpLanCourt", File.ReadAllBytes(Path.Combine(folder, "局域网/01_灯桥河谷.png")), false);
            ImportRows(Path.Combine(folder, "局域网/02_搜索邀请与返回_四联.png"), 1448, 1086, 368, 139,
                ("PvpLanSearch", new RectInt(12, 799, 1424, 248)),
                ("PvpLanAllow", new RectInt(12, 542, 1424, 248)),
                ("PvpLanAllowed", new RectInt(12, 285, 1424, 248)),
                ("PvpLanBack", new RectInt(12, 28, 1424, 248)));
            ImportDaySprite("PvpLanMail", File.ReadAllBytes(Path.Combine(folder, "局域网/03_双城飞信_空列表.png")), false);
            ImportDaySprite("PvpServerSummit", File.ReadAllBytes(Path.Combine(folder, "服务器/01_星塔雪岭.png")), false);
            ImportRows(Path.Combine(folder, "服务器/02_场次连接与匹配_四联.png"), 1448, 1086, 368, 139,
                ("PvpServerMode", new RectInt(12, 802, 1424, 258)),
                ("PvpServerConnect", new RectInt(12, 545, 1424, 248)),
                ("PvpServerMatch", new RectInt(12, 286, 1424, 248)),
                ("PvpServerMatchLocked", new RectInt(12, 26, 1424, 248)));
            ImportRows(Path.Combine(folder, "共用/01_输入框与设备行_四联.png"), 1536, 1024, 278, 90,
                ("PvpNickname", new RectInt(41, 740, 1454, 202)),
                ("PvpAddress", new RectInt(41, 504, 1454, 202)),
                ("PvpPeerAvailable", new RectInt(41, 270, 1454, 202)),
                ("PvpPeerBusy", new RectInt(41, 39, 1454, 202)));
            foreach (string name in new[] { "PvpLanPanel", "PvpServerPanel" })
            {
                string path = "Assets/GameRes/UI/Panel/Pvp/Menu/" + name + ".prefab";
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    StyleNetwork(root.transform, name == "PvpLanPanel");
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                    {
                        throw new InvalidOperationException("保存失败：" + path);
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return "灯桥河谷与星塔雪岭已装配";
        }

        /// <summary>联机和设置页使用玩家对战入口所在的菜单图集。</summary>
        private static void ImportRows(string file, int width, int height, int left, int right, params (string Name, RectInt Area)[] rows)
        {
            ImportPaperRows("PvpMenu/", file, width, height, left, right, rows);
        }

        /// <summary>每张横钮图解码一次，超长横钮仅裁掉中间留白，释放所有临时纹理。</summary>
        private static void ImportPaperRows(string directory, string file, int width, int height, int left, int right, params (string Name, RectInt Area)[] rows)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!source.LoadImage(File.ReadAllBytes(file)) || source.width != width || source.height != height)
                {
                    throw new InvalidDataException(file);
                }
                foreach (var row in rows)
                {
                    RectInt rect = row.Area;
                    // 给 2048 图集留出边距，保持两端图标和九宫格边框的原始像素。
                    int widthOut = rect.width > 2040 ? 1536 : rect.width;
                    var slice = new Texture2D(widthOut, rect.height, TextureFormat.RGBA32, false);
                    try
                    {
                        int split = widthOut / 2;
                        slice.SetPixels(0, 0, split, rect.height, source.GetPixels(rect.x, rect.y, split, rect.height));
                        slice.SetPixels(split, 0, widthOut - split, rect.height,
                            source.GetPixels(rect.xMax - (widthOut - split), rect.y, widthOut - split, rect.height));
                        slice.Apply();
                        ImportPaperSprite(directory + row.Name, slice.EncodeToPNG(), new Vector4(left, 0, right, 0));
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

        /// <summary>缺图时中止制作，防止空引用进入正式菜单。</summary>
        private static Sprite NetArt(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(DayArt + name + ".png") ?? throw new InvalidOperationException(name);
        }

        /// <summary>指定画稿内的文字区域，给较长的网络提示预留换行空间。</summary>
        private static Text NetText(Transform root, string path, int x, int y, int width, int height, int size, Color color)
        {
            Text text = root.Find(path).GetComponent<Text>();
            PlaceDay(text.rectTransform, x, y, width, height);
            text.color = color;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 18;
            text.resizeTextMaxSize = text.fontSize = size;
            return text;
        }

        /// <summary>用原图边距等比保留图标和铆钉，中间留给输入内容或按钮文案。</summary>
        private static void NetBar(Transform root, string node, string sprite, int left, int y, int w, int h, int size, Color color)
        {
            Image image = root.Find(node).GetComponent<Image>();
            PlaceDay(image.rectTransform, left + w * .5f, y, w, h);
            image.sprite = NetArt(sprite);
            image.type = Image.Type.Sliced;
            image.preserveAspect = false;
            image.pixelsPerUnitMultiplier = image.sprite.rect.height / h;
            bool input = image.GetComponent<InputField>() != null;
            Text text = image.transform.Find(input ? "text" : "label").GetComponent<Text>();
            float l = (input ? 1.53f : 1.48f) * h;
            float r = (input ? .35f : .56f) * h;
            PlaceDay(text.rectTransform, (w + l - r) / 2, h / 2f, w - l - r, h * .8f, w, h);
            text.color = color;
            text.resizeTextForBestFit = !input;
            text.resizeTextMinSize = 20;
            text.resizeTextMaxSize = text.fontSize = size;
        }

        /// <summary>共用满屏底图和标题纹样，输入与实际连接流程保持各自所有权。</summary>
        private static void StyleNetwork(Transform root, bool lan)
        {
            Color ink = new Color32(20, 43, 54, 255);
            Color accent = lan ? new Color32(13, 57, 55, 255) : new Color32(19, 47, 76, 255);
            Color bright = new Color32(255, 247, 218, 255);
            Image scene = root.Find("screenBackground").GetComponent<Image>();
            scene.material = null;
            scene.type = Image.Type.Simple;
            scene.sprite = NetArt(lan ? "PvpLanCourt" : "PvpServerSummit");
            var old = root.Find("background").GetComponent<Image>();
            old.enabled = lan;
            old.sprite = lan ? NetArt("PvpLanMail") : null;
            old.raycastTarget = false;
            NetText(root, "heading", 960, 119, 900, 115, lan ? 63 : 59, accent).text = lan ? "局域网联机" : "连接自定义服务器";
            if (root.Find("networkTrim") == null)
            {
                var trim = Rect("networkTrim", root, 0, 0, 1, 1);
                foreach (int sign in new[] { -1, 1 })
                {
                    int span = lan ? 193 : 279;
                    DayTrim(trim, sign, "rule", span + 89, 132, 2, 0, 123);
                    DayTrim(trim, sign, "tip", span + 163, 8, 8, 45, 123);
                    DayTrim(trim, sign, "gem", span, 15, 15, 45, 123);
                    DayTrim(trim, sign, "divider", lan ? 249 : 219, lan ? 456 : 396, 2, 0, lan ? 504 : 650);
                }
                DayTrim(trim, 1, "center", 0, 10, 10, 45, lan ? 504 : 650);
            }
            NetBar(root, "back", "PvpLanBack", lan ? 402 : 382, lan ? 949 : 937, lan ? 276 : 269, lan ? 87 : 93, 32, ink);
            if (lan)
            {
                PlaceDay(old.rectTransform, 960, 709, 864, 432);
                NetBar(root, "nickname", "PvpNickname", 402, 263, 602, 107, 35, ink);
                NetBar(root, "search", "PvpLanSearch", 1030, 263, 484, 107, 34, bright);
                NetBar(root, "presence", "PvpLanAllow", 402, 407, 501, 95, 30, accent);
                NetText(root, "state", 1224, 405, 610, 140, 27, ink);
                ConfigurePeers(root, ink, accent);
                return;
            }
            NetText(root, "nameLabel", 526, 255, 280, 80, 35, ink);
            NetText(root, "endpointLabel", 526, 396, 280, 80, 35, ink);
            NetBar(root, "nickname", "PvpNickname", 682, 258, 821, 102, 34, ink);
            NetBar(root, "endpoint", "PvpAddress", 682, 399, 821, 102, 32, ink);
            NetBar(root, "mode", "PvpServerMode", 530, 546, 860, 105, 34, accent);
            NetText(root, "state", 960, 714, 1050, 76, 35, accent);
            NetText(root, "duration", 960, 785, 1050, 65, 27, new Color32(102, 65, 38, 255));
            NetBar(root, "connect", "PvpServerConnect", 679, 937, 398, 93, 32, bright);
            NetBar(root, "match", "PvpServerMatchLocked", 1104, 937, 432, 93, 33, ink);
            using var server = new SerializedObject(root.GetComponent<PvpServerPanel>());
            server.FindProperty("matchReady").objectReferenceValue = NetArt("PvpServerMatch");
            server.FindProperty("matchLocked").objectReferenceValue = NetArt("PvpServerMatchLocked");
            server.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>沿用虚拟列表模板，给设备名和操作留出互不遮挡的区域。</summary>
        private static void ConfigurePeers(Transform root, Color ink, Color accent)
        {
            PlaceDay((RectTransform)root.Find("scroll"), 959, 697, 1112, 320);
            var item = (RectTransform)root.Find("scroll/viewport/content/item");
            item.sizeDelta = new Vector2(0, 141);
            var image = item.GetComponent<Image>();
            image.sprite = NetArt("PvpPeerAvailable");
            image.pixelsPerUnitMultiplier = 202f / 141f;
            if (item.Find("action") == null)
            {
                var action = UnityEngine.Object.Instantiate(item.Find("name").GetComponent<Text>(), item, false);
                action.name = "action";
                action.text = "点击邀请";
            }
            foreach (Text text in item.GetComponentsInChildren<Text>(true))
            {
                bool status = text.name == "action";
                bool info = text.name == "detail";
                text.alignment = status ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 17;
                text.resizeTextMaxSize = text.fontSize = info ? 25 : 32;
                text.color = info ? ink : accent;
                text.supportRichText = false;
                text.verticalOverflow = VerticalWrapMode.Truncate;
                PlaceDay(text.rectTransform, status ? 946 : 514, status ? 70 : info ? 98 : 42,
                    status ? 230 : 606, info ? 62 : 54, 1112, 141);
            }
            using var panel = new SerializedObject(root.GetComponent<PvpLanPanel>());
            panel.FindProperty("presenceOn").objectReferenceValue = NetArt("PvpLanAllowed");
            panel.FindProperty("presenceOff").objectReferenceValue = NetArt("PvpLanAllow");
            panel.FindProperty("peerReady").objectReferenceValue = image.sprite;
            panel.FindProperty("peerBusy").objectReferenceValue = NetArt("PvpPeerBusy");
            panel.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
