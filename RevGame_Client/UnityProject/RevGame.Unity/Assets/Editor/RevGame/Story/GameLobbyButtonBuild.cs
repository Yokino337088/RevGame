using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>装配大厅入口的图集切片和文字，保留现有预制体布局与按钮回调。</summary>
    internal static class GameLobbyButtonBuild
    {
        /// <summary>无尽入口首次生成和修改已有预制体时使用的同一文案。</summary>
        internal const string EndlessTitle = "无尽模式";

        /// <summary>保留邀请卡的文字颜色。</summary>
        private static readonly Color32 Ink = new Color32(20, 41, 48, 255);

        /// <summary>重建入口也使用矢量控件，防止旧插画重新进入包。</summary>
        internal static void Apply(Button button)
        {
            if (button.name == "btnEndless")
            {
                button.transform.Find("label").GetComponent<Text>().text = EndlessTitle;
            }
            RevGame.UI.SettingsInk.BakeEntry(button);
        }

        /// <summary>只覆盖四个原预制体，保留 GUID 和层级绑定。每份内容保存后立即卸载。</summary>
        public static string BakePanels()
        {
            JadeSpriteBuild.Generate();
            foreach (string name in new[] { "HomePanel", "LevelSelectPanel", "Settings/AudioSettingsPanel", "GameMessageBoxPanel" })
            {
                string path = "Assets/GameRes/UI/Panel/" + name + ".prefab";
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    RevGame.UI.SettingsInk.BakePanel(root);
                    JadeSpriteBuild.Assign(root);
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                    {
                        throw new InvalidOperationException("矢量预制体保存失败 " + path);
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return "已烘焙并绑定四个面板的菜单图集切片";
        }

        /// <summary>在编辑态重装现有大厅的五个入口，只在全部装配成功后保存并卸载预制体内容。</summary>
        public static string ApplyToHome()
        {
            const string path = "Assets/GameRes/UI/Panel/HomePanel.prefab";
            GameObject home = PrefabUtility.LoadPrefabContents(path);
            try
            {
                foreach (string name in new[] { "btnPlay", "btnEndless", "btnPvP", "btnQuit", "btnProjectOpenSource" })
                {
                    Button button = home.transform.Find(name)?.GetComponent<Button>();
                    if (button == null)
                    {
                        throw new InvalidOperationException("大厅预制体缺少入口：" + name);
                    }
                    Apply(button);
                }
                ConfigureLanInvitation(home.transform);
                if (PrefabUtility.SaveAsPrefabAsset(home, path) == null)
                {
                    throw new InvalidOperationException("大厅浅色入口装配保存失败");
                }
                return "已装配大厅五个入口";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(home);
            }
        }

        /// <summary>在大厅安全框左侧补齐一个默认隐藏的邀请卡，已有节点直接复用。</summary>
        internal static void ConfigureLanInvitation(Transform root)
        {
            if (root.Find("lanInvite") != null)
            {
                return;
            }
            GameObject invitation = GameAssetBuilder.Rect("lanInvite", root, new Vector2(540, 216), new Vector2(312, 156));
            GameAssetBuilder.Anchor((RectTransform)invitation.transform, new Vector2(0, .5f));
            GameCombatUiBuild.ApplyArt(invitation.AddComponent<Image>(), "BattleHud/BattleInfoPlate", true);
            Text title = GameAssetBuilder.Label("title", invitation.transform, "棋友邀请你下棋",
                new Vector2(474, 78), new Vector2(0, 42), 32);
            title.color = Ink;
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 21;
            title.resizeTextMaxSize = 32;
            StyleInvitationButton(GameAssetBuilder.MakeButton("accept", invitation.transform, "接受", new Vector2(201, 66), new Vector2(-113, -44)));
            StyleInvitationButton(GameAssetBuilder.MakeButton("decline", invitation.transform, "暂不接受", new Vector2(201, 66), new Vector2(113, -44)));
            invitation.SetActive(false);
        }

        /// <summary>邀请的两个操作复用对局轻量按钮图，避免引入另一个大厅依赖包。</summary>
        private static void StyleInvitationButton(Button button)
        {
            GameCombatUiBuild.ApplyArt(button.GetComponent<Image>(), "PvpMenu/PvpMatchButton", true);
            button.transform.Find("label").GetComponent<Text>().color = Ink;
        }
    }
}
