using System;
using RevGame.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>制作唯一的通用弹窗预制体，并在原有 HUD 中应用这次的经验条图。</summary>
    internal static class GameMessageBoxBuild
    {
        /// <summary>通用窗体使用的正式逻辑路径。</summary>
        private const string PrefabPath = "Assets/GameRes/UI/Panel/GameMessageBoxPanel.prefab";

        /// <summary>从在线编辑器保存通用窗体，替换无尽经验条，并清除围棋对局内已迁移的确认节点。</summary>
        public static string Configure()
        {
            BuildPanel();
            UpdatePrefab("Endless/EndlessHudPanel", GameEndlessBuild.ConfigureExperienceBar);
            UpdatePrefab("Pvp/PvpPanel", root =>
            {
                // 联机邀请、结算和教学仍属于原业务。这里仅收掉迁移后的旧确认框。
                Transform legacy = root.Find("confirm");
                if (legacy != null)
                {
                    UnityEngine.Object.DestroyImmediate(legacy.gameObject);
                }
            });
            return "已保存通用弹窗、无尽经验条和更新后的围棋对局面板";
        }

        /// <summary>装配固定位置和同一套文字、按钮。开窗文案和动作由请求交付。</summary>
        private static void BuildPanel()
        {
            var root = new GameObject("GameMessageBoxPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(GameMessageBoxPanel));
            try
            {
                Font font = GameAssetBuilder.Font();
                var veil = Node("veil", root.transform, Vector2.zero, Vector2.one).gameObject.AddComponent<Image>();
                veil.color = new Color32(18, 26, 28, 108);
                // 显示压暗层，框外点击由框架全屏遮罩统一拦截。
                veil.raycastTarget = false;

                RectTransform card = Node("card", root.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f));
                card.sizeDelta = new Vector2(1090f, 482f);
                var plate = card.gameObject.AddComponent<Image>();
                GameCombatUiBuild.ApplyArt(plate, "MessageBox/MessageBoxPlate", false);
                if (plate.sprite.border == Vector4.zero)
                {
                    throw new InvalidOperationException("通用弹窗底板缺少保护圆角与叶饰的九宫格边界");
                }
                // 保留圆角、铜边和叶饰的形状，调用方可独立调整窗体宽高。
                plate.type = Image.Type.Sliced;
                plate.pixelsPerUnitMultiplier = 1.7f;

                Node("portrait", card, new Vector2(.04f, .07f), new Vector2(.34f, .93f));
                AddText("title", card, font, 46, 33, new Vector2(.12f, .70f), new Vector2(.88f, .89f));
                AddText("message", card, font, 32, 22, new Vector2(.12f, .32f), new Vector2(.88f, .70f));
                AddButton("cancel", card, font, -190f, new Color32(222, 213, 193, 255));
                AddButton("confirm", card, font, 190f, Color.white);
                SettingsInk.BakePanel(root);
                JadeSpriteBuild.Assign(root);
                Save(root, PrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>使用同一个正式按钮 Sprite；较淡的一侧承载取消，亮色侧承载确认。</summary>
        private static void AddButton(string name, Transform parent, Font font, float offset, Color color)
        {
            var anchor = new Vector2(.5f, .225f);
            RectTransform rect = Node(name, parent, anchor, anchor);
            rect.anchoredPosition = new Vector2(offset, 0f);
            rect.sizeDelta = new Vector2(314f, 80f);
            var image = rect.gameObject.AddComponent<Image>();
            GameCombatUiBuild.ApplyArt(image, "UI_Tavern_btnClose", true);
            image.type = Image.Type.Sliced;
            image.color = color;
            rect.gameObject.AddComponent<Button>().targetGraphic = image;
            AddText("label", rect, font, 32, 22, new Vector2(.07f, .05f), new Vector2(.93f, .95f));
        }

        /// <summary>统一黑体深墨文字、自动换行和字号下限，标签本身不拦截按钮输入。</summary>
        private static void AddText(string name, Transform parent, Font font, int size, int minSize, Vector2 min, Vector2 max)
        {
            var label = Node(name, parent, min, max).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.color = GameCombatUiBuild.Ink;
            label.alignment = TextAnchor.MiddleCenter;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = minSize;
            label.resizeTextMaxSize = size;
            label.supportRichText = false;
            label.raycastTarget = false;
        }

        /// <summary>用预制体设计坐标创建节点；最终适配交给运行时框架。</summary>
        private static RectTransform Node(string name, Transform parent, Vector2 min, Vector2 max)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        /// <summary>只打开目标预制体内容，在保存成功或失败后都退出临时编辑场景。</summary>
        private static void UpdatePrefab(string name, Action<Transform> apply)
        {
            string path = "Assets/GameRes/UI/Panel/" + name + ".prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                apply(root.transform);
                Save(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>由 Unity 写入预制体，保留已经入库的预制体身份。</summary>
        private static void Save(GameObject root, string path)
        {
            if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
            {
                throw new InvalidOperationException("无法保存界面预制体：" + path);
            }
        }
    }
}
