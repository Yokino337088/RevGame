using System;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>把对局卡片和现有九路按钮装入手牌与围棋预制体。</summary>
    public static class MatchCardBuild
    {
        /// <summary>准备阶段面板。</summary>
        private const string Prepare = "Assets/GameRes/UI/Panel/PreparePanel.prefab";
        /// <summary>围棋面板。</summary>
        private const string Panel = "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab";
        /// <summary>共享图集的切片目录。</summary>
        private const string Art = "Assets/GameRes/Art/UI/PvpMenu/";

        /// <summary>同步导入两张底板，原预制体保持绑定，再按实际引用更新图集。</summary>
        [RevAutomationAction("game.ui.match-art", Environment = "edit", Keys = new string[0], Description = "装配手牌、邀请、终局与胜负按钮")]
        public static object Bake(RevAutomationRequest request)
        {
            Sprite invite = Import("MatchInvite");
            Sprite score = Import("MatchScore");
            using (var edit = new PrefabUtility.EditPrefabContentsScope(Prepare))
            {
                Transform root = edit.prefabContentsRoot.transform;
                Style(root, "btnRefresh", false, 31);
                Style(root, "btnReady", true, 31);
            }
            using (var edit = new PrefabUtility.EditPrefabContentsScope(Panel))
            {
                Transform root = edit.prefabContentsRoot.transform;
                var data = new SerializedObject(root.GetComponent("PvpPanel"));
                data.FindProperty("dialogCardSprite").objectReferenceValue = invite;
                data.ApplyModifiedPropertiesWithoutUndo();
                Image card = root.Find("result").GetComponent<Image>();
                card.sprite = score;
                card.type = Image.Type.Simple;
                card.color = Color.white;
                Text summary = root.Find("result/text").GetComponent<Text>();
                Fit(summary.rectTransform, .045f, .51f, .955f, .84f);
                summary.color = new Color32(255,249,223,255);
                summary.resizeTextForBestFit = true;
                summary.resizeTextMinSize = 18;
                summary.resizeTextMaxSize = 28;
                Text invitation = root.Find("invite/text").GetComponent<Text>();
                Fit(invitation.rectTransform, .247f, .48f, .753f, .646f);
                invitation.color = new Color32(18,63,61,255);
                invitation.resizeTextForBestFit = true;
                invitation.resizeTextMinSize = 20;
                invitation.resizeTextMaxSize = 36;
                Style(root, "invite/accept", true, 32);
                Style(root, "invite/decline", false, 32);
                Style(root, "defeat/closeDefeat", true, 28);
                Style(root, "result/newGame", false, 28);
                Style(root, "result/replayExit", false, 26);
                Style(root, "result/replayPrevious", true, 27);
                Style(root, "result/replayNext", true, 27);
                Fit((RectTransform)root.Find("result/replayNext"), .515f, .32f, .945f, .435f);
            }
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIBattle");
            AssetDatabase.SaveAssets();
            return Preview(request);
        }

        /// <summary>在项目内保留导入 GUID，透明边缘使用完整矩形。</summary>
        private static Sprite Import(string key)
        {
            string path = Art + key + ".png";
            File.Copy(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/10_对局交互", key + ".png"), path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
            return Load(path);
        }

        /// <summary>缺图直接指出源路径，避免静默出现白块。</summary>
        private static Sprite Load(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path);
        }

        /// <summary>保留原按钮事件，用九路图集的常态、按压和禁用切片。</summary>
        private static void Style(Transform root, string path, bool jade, int size)
        {
            Button button = root.Find(path).GetComponent<Button>();
            string prefix = Art + "GoHud/Go_Btn_";
            string face = prefix + (jade ? "jade_270" : "ivory_356");
            Image image = button.GetComponent<Image>();
            image.sprite = Load(face + ".png");
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.preserveAspect = false;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState
            {
                pressedSprite = Load(face + "_Down.png"),
                disabledSprite = Load(prefix + "muted_356.png")
            };
            Text label = button.GetComponentInChildren<Text>(true);
            Fit(label.rectTransform, .055f, .09f, .945f, .98f);
            label.color = jade ? new Color32(255,249,223,255) : new Color32(18,63,61,255);
            label.fontSize = size;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 18;
            label.resizeTextMaxSize = size;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            foreach (Shadow effect in label.GetComponents<Shadow>())
            {
                effect.enabled = false;
            }
        }

        /// <summary>按父级归一化坐标布置文字和按钮。</summary>
        private static void Fit(RectTransform rect, float x, float y, float end, float top)
        {
            rect.anchorMin = new Vector2(x,y);
            rect.anchorMax = new Vector2(end,top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>仅在离屏实例示意终局和邀请，临时画布由项目预览工具回收。</summary>
        [RevAutomationAction("game.ui.match-preview", Environment = "edit", Keys = new string[0], Description = "离屏预览邀请和终局")]
        public static object Preview(RevAutomationRequest request)
        {
            GameUiPreviewAutomation.CapturePrefab(Prepare, "Temp/MatchCards/actions.png", 1920, 1080, true, root =>
            {
                // 手牌与胜负操作只在临时画布排版，不启动对局服务。
                foreach (Transform child in root.transform)
                {
                    child.gameObject.SetActive(child.name is "btnReady" or "btnRefresh");
                }
                Fit((RectTransform)root.transform.Find("btnRefresh"), .1f, .55f, .33f, .65f);
                Button ready = root.transform.Find("btnReady").GetComponent<Button>();
                Fit((RectTransform)ready.transform, .1f, .42f, .33f, .52f);
                ready.interactable = false;
                Text hint = ready.GetComponentInChildren<Text>(true);
                hint.text = "先落一颗棋子";
                hint.color = new Color32(55,85,76,255);
                Transform panel = AssetDatabase.LoadAssetAtPath<GameObject>(Panel).transform;
                Transform home = UnityEngine.Object.Instantiate(panel.Find("result/newGame"), root.transform, false);
                home.GetComponentInChildren<Text>(true).text = "返回大厅";
                Fit((RectTransform)home, .52f, .48f, .69f, .555f);
                Transform score = UnityEngine.Object.Instantiate(panel.Find("defeat/closeDefeat"), root.transform, false);
                Fit((RectTransform)score, .71f, .48f, .88f, .555f);
            });
            return GameUiPreviewAutomation.CapturePrefab(Panel, "Temp/MatchCards/preview.png", 1920, 1080, true, root =>
            {
                foreach (Transform child in root.transform)
                {
                    child.gameObject.SetActive(child.name is "invite" or "result");
                }
                Transform invite = root.transform.Find("invite");
                invite.GetComponent<Image>().enabled = false;
                ((RectTransform)invite).anchoredPosition = new Vector2(-190, 0);
                var plate = new GameObject("card", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                plate.gameObject.layer = root.layer;
                plate.transform.SetParent(invite, false);
                plate.transform.SetAsFirstSibling();
                Fit(plate.rectTransform, .215f, .24f, .785f, .755f);
                plate.sprite = Load(Art + "MatchInvite.png");
                plate.preserveAspect = true;
                invite.Find("text").GetComponent<Text>().text = "电脑 邀请你对局\nLAN · PLAYER 01";
                Transform result = root.transform.Find("result");
                result.Find("text").GetComponent<Text>().text = "<color=#FFD586>白方胜 2.5 目</color>\n黑 32 子 + 4 空 = 36\n白 26 子 + 5 空 + 7.5\n<color=#BDEEFF>白方合计 38.5 目</color> · 中立 14";
                result.Find("replayNext").gameObject.SetActive(false);
                result.Find("replayExit").gameObject.SetActive(false);
                Fit((RectTransform)result.Find("replayPrevious"), .14f, .32f, .86f, .435f);
                Fit((RectTransform)result.Find("newGame"), .14f, .14f, .86f, .255f);
                result.Find("replayPrevious/label").GetComponent<Text>().text = "复盘棋局";
                result.Find("newGame/label").GetComponent<Text>().text = "切换对战方式";
            });
        }
    }
}
