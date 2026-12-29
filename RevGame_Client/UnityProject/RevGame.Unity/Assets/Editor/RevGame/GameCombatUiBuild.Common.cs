using System;
using System.IO;
using RevGame.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>通用青白控件和暖褐提示的装配配方。仅修改指定节点，保持玩法绑定与卡牌材质。</summary>
    internal static partial class GameCombatUiBuild
    {
        /// <summary>从审核目录导入可伸缩控件，固定文件名避免误收录待选卡牌。</summary>
        public static void ImportCommonControls()
        {
            const string source = "../../../美术/6.3astra生成素材/矢量作图/16_通用控件与性能面板/03_PNG素材";
            foreach (string key in new[] { "Panel", "Primary", "Secondary", "Bubble", "Toast", "Status" })
            {
                string path = Art + "InkCommon" + key + ".png";
                File.Copy(Path.Combine(Application.dataPath, source, key + ".png"), path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                int edge = key == "Panel" ? 32 : key == "Primary" || key == "Secondary" ? 17 : 24;
                ConfigureSprite(path, Vector4.one * edge);
            }
            ConfigureCommonControls();
        }

        /// <summary>按原控件命中设置换图。九宫格保持窄按钮和折叠监控面板的边角形状。</summary>
        private static void Skin(Transform root, string node, string key)
        {
            Image image = root.Find(node).GetComponent<Image>();
            ApplyPlainPlate(image, "InkCommon" + key);
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f;
            image.fillCenter = true;
        }

        /// <summary>浅色底图使用深青字，取消原来配合白字的暗色描边。</summary>
        private static void DarkText(Transform root, string node)
        {
            Text text = root.Find(node).GetComponent<Text>();
            text.color = new Color32(21, 65, 58, 255);
            if (text.TryGetComponent<Outline>(out var outline))
            {
                outline.enabled = false;
            }
        }

        /// <summary>只移除本轮选中的面板流光，保留按钮状态、图集刷新、卡面和交互动画。</summary>
        private static void ClearPanelGlow(Transform root, params string[] nodes)
        {
            foreach (string node in nodes)
            {
                var image = root.Find(node).GetComponent<Image>();
                image.material = null;
                if (image.TryGetComponent<ArcaneImageCoordinates>(out var coordinates))
                {
                    UnityEngine.Object.DestroyImmediate(coordinates);
                }
            }
        }

        /// <summary>结算返回和回放键共用决斗深色金边底板，标题统一采用浅色。</summary>
        internal static void StyleResultBack(Transform result)
        {
            var image = result.Find("Back").GetComponent<Image>();
            ApplyPlainPlate(image, "PvpDuelHud/Controls/DuelHudIvory");
            image.type = Image.Type.Sliced;
            result.Find("Back/label").GetComponent<Text>().color = new Color32(255, 249, 223, 255);
        }

        /// <summary>仅替换回忆和小屋气泡，邀请框沿用大厅自己的资源。</summary>
        private static void StyleLobby(Transform root)
        {
            foreach (string path in new[] { "MemorySpeech", "CottageStoryTip" })
            {
                Skin(root, path + "/Background", "Bubble");
                DarkText(root, path + "/Line");
                DarkText(root, path + "/Speaker");
            }
        }

        /// <summary>监控面板保持原来的展开和折叠尺寸，摘要与详情只改变字色。</summary>
        private static void StyleMonitor(Transform root)
        {
            Skin(root, "card", "Panel");
            Skin(root, "card/btnFold", "Primary");
            Skin(root, "card/btnClose", "Secondary");
            DarkText(root, "card/summary");
            DarkText(root, "card/details");
            DarkText(root, "card/btnClose/caption");
        }

        /// <summary>原勾号还会从事件数组传给通知模板，只替换旧勾号，保留以后新增的专属事件图标。</summary>
        private static void ConfigureChecks()
        {
            Sprite check = AssetDatabase.LoadAssetAtPath<Sprite>(Art + "BattleHud/JadeHudCheck.png")
                ?? throw new InvalidOperationException("缺少战斗确认勾");
            Update("BattleHudPanel", root =>
            {
                var data = new SerializedObject(root.GetComponent<BattleHudPanel>());
                var icons = data.FindProperty("eventIcons");
                for (int i = 0; i < icons.arraySize; i++)
                {
                    var icon = icons.GetArrayElementAtIndex(i);
                    if (icon.objectReferenceValue != null && icon.objectReferenceValue.name == "UI_Setting_Checkmark")
                    {
                        icon.objectReferenceValue = check;
                    }
                }
                data.ApplyModifiedPropertiesWithoutUndo();
            });
            Update("RewardPanel", root =>
            {
                var data = new SerializedObject(root.GetComponent<RewardPanel>());
                data.FindProperty("claimedIcon").objectReferenceValue = check;
                data.ApplyModifiedPropertiesWithoutUndo();
                ClearPanelGlow(root, "background");
            });
        }

        /// <summary>只处理大厅、教学、对局与监控。世界空间对白只改鸦鸦，帮手不显示台词。</summary>
        private static void ConfigureCommonControls()
        {
            Update("HomePanel", StyleLobby);
            Update("Diagnostics/PerformanceMonitorPanel", StyleMonitor);
            Update("Story/TutorialPanel", root => Skin(root, "Hint", "Toast"));
            UpdateAtPath("Assets/GameRes/Characters/Yaya/Reaction/YayaReaction.prefab",
                root => Skin(root, "Speech/Background", "Toast"));
            Update("Pvp/PvpPanel", root =>
            {
                Skin(root, "boardToast", "Toast");
                Skin(root, "yayaBubble", "Bubble");
                DarkText(root, "yayaBubble/text");
            });
            Update("Pvp/Menu/PvpNoticePanel", root => Skin(root, "banner", "Status"));
            Update("Pvp/DuelHud/DuelHudPanel", root => StyleResultBack(root.Find("Result")));
            ConfigureChecks();
            Update("PreparePanel", root => ClearPanelGlow(root, "btnEye", "btnSkip", "btnRefresh", "btnReady"));
            Update("SettlePanel", root => ClearPanelGlow(root, "background", "btnContinue"));
            Update("Endless/EndlessHudPanel", root => ClearPanelGlow(root, "start"));
        }
    }
}
