using System.IO;
using RevGame.Pvp;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    public static partial class GamePvpBuild
    {
        /// <summary>重制 Agent 设置面板与对局入口，保留现有 Prefab GUID 和绑定。</summary>
        public static object BuildAgentAssets()
        {
            _font = GameAssetBuilder.Font();
            ConfigureMenuSlices();
            BuildAgentMenu();
            // 只在旧 Prefab 缺入口时追加节点，保留现有对局控件配置。
            string path = "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab";
            GameObject panel = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform controls = panel.transform.Find("controls");
                if (controls.Find("agent") == null)
                {
                    Button("agent", controls, "Agent托管", .025f, .32f, .20f, .40f, 24, "PvpMenu/PvpMatchButton");
                    Button("agentSettings", controls, "Agent设置", .025f, .22f, .20f, .30f, 24, "PvpMenu/PvpMatchButton");
                }
                PrefabUtility.SaveAsPrefabAsset(panel, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(panel);
            }
            string entryPath = "Assets/GameRes/UI/Panel/Pvp/Menu/PvpEntryPanel.prefab";
            GameObject entry = PrefabUtility.LoadPrefabContents(entryPath);
            try
            {
                // 兼容较旧入口资产。新菜单配方已在安全框内生成同名按钮。
                if (entry.transform.Find("agentSettings") == null)
                {
                    Button("agentSettings", entry.transform, "Agent设置", .594f, .0864f, .7914f, .171f, 25,
                        "PvpMenu/PvpAgentButton", .12f);
                }
                PrefabUtility.SaveAsPrefabAsset(entry, entryPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(entry);
            }
            AssetDatabase.SaveAssets();
            return new { success = true, text = "Agent设置与托管入口已制作" };
        }

        /// <summary>按原图左下角坐标切出两组控件，返回键复用联机菜单。</summary>
        public static void ImportAgentArt()
        {
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/B_晨光棋院_Agent设置/原图"));
            ImportDaySprite("PvpAgentLibrary", File.ReadAllBytes(Path.Combine(folder, "01_鲸海藏书阁.png")), false);
            ImportRows(Path.Combine(folder, "02_密钥与模型_二联.png"), 2172, 724, 406, 121,
                ("PvpAgentKey", new RectInt(28, 366, 2116, 286)),
                ("PvpAgentModel", new RectInt(28, 58, 2116, 286)));
            ImportRows(Path.Combine(folder, "03_授权与清除_二联.png"), 2098, 749, 459, 191,
                ("PvpAgentEnable", new RectInt(16, 380, 2066, 344)),
                ("PvpAgentDisable", new RectInt(16, 26, 2066, 344)));
            _font = GameAssetBuilder.Font();
            BuildAgentMenu();
        }

        /// <summary>保留原有字段名和输入上限，模型标题与实际请求标识分开。</summary>
        private static void BuildAgentMenu()
        {
            Menu("PvpAgentSettingsPanel", typeof(PvpAgentSettingsPanel), root =>
            {
                // 留出三行告知文案的高度，适配加密保存和明文存储两种运行时提示。
                Label("heading", root, "DeepSeek Agent 设置", .16f, .835f, .84f, .94f, 40, true);
                Label("disclosure", root, "启用后人机对手、落子建议和自动胜率分析\n可调用 DeepSeek 并消耗 API 额度。Key 在本机加密保存。", .15f, .665f, .85f, .825f, 32, true);
                Label("keyLabel", root, "API Key（本机加密保存）", .17f, .607f, .83f, .665f, 26, true);
                Input("key", root, "", .17f, .50f, .83f, .60f, 512);
                Label("modelLabel", root, "DeepSeek V4.1 Flash", .23f, .42f, .83f, .49f, 25, true);
                Input("model", root, "deepseek-flash", .24f, .31f, .83f, .41f, 128);
                Label("state", root, "填写API Key与模型", .16f, .18f, .82f, .29f, 27, true);
                // 最终位置在返回键生成后统一设置。
                MenuButton("enable", root, "保存并授权云端调用", .29f, .06f, .53f, .16f, 27);
                MenuButton("disable", root, "关闭云端并清除Key", .56f, .06f, .80f, .16f, 27);
            });
        }

        /// <summary>按鲸海藏书阁的设计尺寸排版，输入框自带钥匙和鲸鱼，正文避开图标。</summary>
        private static void StyleAgent(Transform root)
        {
            Color ink = new Color32(20, 43, 54, 255);
            Color navy = new Color32(19, 47, 76, 255);
            Image scene = root.Find("screenBackground").GetComponent<Image>();
            scene.material = null;
            scene.sprite = NetArt("PvpAgentLibrary");
            Image plate = root.Find("background").GetComponent<Image>();
            plate.enabled = false;
            plate.sprite = null;
            NetText(root, "heading", 960, 119, 850, 108, 58, navy);
            NetText(root, "disclosure", 960, 236, 1040, 122, 30, ink);
            NetText(root, "keyLabel", 960, 354, 900, 65, 32, navy);
            NetBar(root, "key", "PvpAgentKey", 452, 447, 1016, 114, 34, ink);
            NetText(root, "modelLabel", 960, 570, 900, 65, 31, navy);
            NetBar(root, "model", "PvpAgentModel", 452, 663, 1016, 114, 36, ink);
            NetText(root, "state", 960, 833, 1060, 112, 33, new Color32(13, 73, 68, 255));
            NetBar(root, "back", "PvpLanBack", 338, 950, 267, 96, 32, ink);
            NetBar(root, "enable", "PvpAgentEnable", 627, 950, 456, 96, 31, new Color32(255, 247, 218, 255));
            NetBar(root, "disable", "PvpAgentDisable", 1105, 950, 456, 96, 31, new Color32(113, 38, 30, 255));
            var trim = Rect("agentTrim", root, 0, 0, 1, 1);
            foreach (int sign in new[] { -1, 1 })
            {
                DayTrim(trim, sign, "rule", 424, 132, 2, 0, 123);
                DayTrim(trim, sign, "tip", 498, 8, 8, 45, 123);
                DayTrim(trim, sign, "gem", 335, 15, 15, 45, 123);
                DayTrim(trim, sign, "divider", 230, 419, 2, 0, 773);
            }
            DayTrim(trim, 1, "center", 0, 10, 10, 45, 773);
        }
    }
}
