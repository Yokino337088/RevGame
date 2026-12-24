using System;
using Revolution.Editor;

namespace RevGame.Editor
{
    /// <summary>编辑器自动化桥接层，调用既定的战斗 UI 资产装配入口。</summary>
    public static class GameCombatUiAutomation
    {
        /// <summary>重建设置面板引用后更新菜单图集。</summary>
        [RevAutomationAction("game.download-art", Environment = "edit", Keys = new string[0], Description = "更新资源下载图标")]
        public static object DownloadArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.JadeSpriteBuild, Assembly-CSharp-Editor", true)
                .GetMethod("DownloadArt").Invoke(null, null);
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIMenus");
            UnityEditor.AssetDatabase.SaveAssets();
            return new Result { text = "资源下载图标已就绪" };
        }

        /// <summary>按真实使用关系更新通用图集，避免旧控件仍占用包体。</summary>
        [RevAutomationAction("game.combat.common-art", Environment = "edit", Keys = new string[0], Description = "装配青白通用控件与无流光提示底板")]
        public static object CommonArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true)
                .GetMethod("ImportCommonControls").Invoke(null, null);
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIMenus");
            UnityEditor.AssetDatabase.SaveAssets();
            return new Result { text = "通用控件和战斗底板已更新" };
        }

        /// <summary>按远征面板清单装配半透明底板，保留其他玩法的同名控件。</summary>
        [RevAutomationAction("game.combat.campaign-plates", Environment = "edit", Keys = new string[0], Description = "装配远征暖褐半透明底板")]
        public static object CampaignPlates(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true)
                .GetMethod("ConfigureCampaignPlates").Invoke(null, null);
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIBattle");
            UnityEditor.AssetDatabase.SaveAssets();
            return new Result { text = "已更新远征战斗、备战、首领和事件底板" };
        }

        /// <summary>仅换绑战斗、教学和结算的控件，保持选阵背景和各类卡牌的现有引用。</summary>
        [RevAutomationAction("game.combat.hud-art", Environment = "edit", Keys = new string[0], Description = "装配战斗矢量控件")]
        public static object ConfigureHudArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true)
                .GetMethod("ConfigureHudArt").Invoke(null, null);
            return new Result { text = "已更新战斗、教学和结算控件" };
        }

        /// <summary>仅重制战况牌并从保存后的预制体渲染三行属性样例，不修改对局数据。</summary>
        [RevAutomationAction("game.combat.info-art", Environment = "edit", Keys = new string[0], Description = "更新章节战况牌并预览深底白字")]
        public static object ConfigureInfo(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true)
                .GetMethod("ConfigureBattleInfo").Invoke(null, null);
            return GameUiPreviewAutomation.CapturePrefab("Assets/GameRes/UI/Panel/BattleHudPanel.prefab",
                "Temp/BattleInfo/plate.png", 540, 300, true, hud =>
                {
                    var plate = (UnityEngine.RectTransform)hud.transform.Find("infoPlate");
                    var label = hud.transform.Find("countText").GetComponent<UnityEngine.UI.Text>();
                    foreach (UnityEngine.Transform child in hud.transform)
                    {
                        child.gameObject.SetActive(child == plate || child == label.transform);
                    }
                    plate.anchorMin = plate.anchorMax = UnityEngine.Vector2.one * .5f;
                    plate.anchoredPosition = UnityEngine.Vector2.zero;
                    // 预览实例保留原父子关系，把运行时信息牌内的锚点换算成同级坐标。
                    label.rectTransform.anchorMin = label.rectTransform.anchorMax = plate.anchorMin;
                    label.rectTransform.sizeDelta = UnityEngine.Vector2.Scale(plate.rect.size, new UnityEngine.Vector2(.74f, .5f));
                    label.rectTransform.anchoredPosition = new UnityEngine.Vector2(0f, plate.rect.height * .11f);
                    label.alignment = UnityEngine.TextAnchor.MiddleCenter;
                    label.resizeTextForBestFit = true;
                    label.resizeTextMinSize = 16;
                    label.resizeTextMaxSize = 32;
                    label.text = "攻击力 +35%\n攻速 +0%\n防御力 +0%";
                });
        }

        /// <summary>通过编辑态工具应用插画，向调用者返回实际保存结果。</summary>
        [RevAutomationAction("game.combat.ui-art", Environment = "edit", Keys = new string[0], Description = "装配对局按钮、战况牌和无尽菜单")]
        public static object Configure(RevAutomationRequest request)
        {
            Type type = Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true);
            try
            {
                return new Result { text = (string)type.GetMethod("Configure").Invoke(null, null) };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error.InnerException ?? error);
            }
        }

        /// <summary>一次制作结果，按 Unity 可序列化字段返回给编辑器工具。</summary>
        [Serializable]
        private sealed class Result
        {
            /// <summary>实际装配的范围。</summary>
            public string text;
        }
    }
}
