using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>装配对局按钮、战况牌和无尽菜单，供原配方和局部更新共用。</summary>
    internal static class GameCombatUiBuild
    {
        /// <summary>正式 UI 插画的根目录，图集与包由项目分包规则管理。</summary>
        private const string Art = "Assets/GameRes/Art/UI/";
        /// <summary>浅色文字区使用的深墨色。</summary>
        internal static readonly Color32 Ink = new Color32(0x14, 0x29, 0x30, 255);

        /// <summary>局部更新现有界面，沿用各节点的名字、业务绑定和预制体 GUID。</summary>
        public static string Configure()
        {
            Update("Pvp/PvpPanel", GamePvpBuild.ConfigureMatchButtons);
            ConfigureBattleInfo();
            Update("Endless/EndlessEntryPanel", GameEndlessBuild.ConfigureEntryArt);
            Update("Endless/EndlessHudPanel", GameEndlessBuild.ConfigureModalArt);
            AssetDatabase.SaveAssets();
            return "已装配对局按钮、战况信息牌与无尽菜单";
        }

        /// <summary>只更新普通战斗 HUD，避免联动重制大厅和无尽界面。</summary>
        public static void ConfigureBattleInfo()
        {
            Update("BattleHudPanel", StyleBattleInfo);
        }

        /// <summary>复用深色提示框的九宫格边缘，属性、敌我人数和主将血量统一使用不透明白字。</summary>
        internal static void StyleBattleInfo(Transform root)
        {
            Image plate = root.Find("infoPlate").GetComponent<Image>();
            ApplyArt(plate, "BattleHud/JadeHudPlate", false);
            plate.type = Image.Type.Sliced;
            root.Find("countText").GetComponent<Text>().color = Color.white;
            root.Find("bossText").GetComponent<Text>().color = Color.white;
        }

        /// <summary>用整图显示准备好的圆角透明 Sprite，去掉旧材质和颜色覆盖，按用途设置点击。</summary>
        internal static void ApplyArt(Image image, string name, bool raycast)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png");
            if (image == null || sprite == null)
            {
                throw new InvalidOperationException("缺少战斗 UI 图层或素材：" + name);
            }
            image.sprite = sprite;
            image.overrideSprite = null;
            image.material = null;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = raycast;
        }

        /// <summary>局部更新战斗和教学控件，按节点换图，避免牵连共用旧图的卡牌及其他模式。</summary>
        public static void ConfigureHudArt()
        {
            const string dark = "BattleHud/JadeHudPlate";
            const string paper = "BattleHud/JadeHudPaper";
            const string track = "BattleHud/JadeHudTrack";
            const string fill = "BattleHud/JadeHudFill";
            const string button = "Jade/Jade_Choice";
            // 底板四角保留叶饰，条槽只保护两端，允许窄血条纵向压缩。
            ImportHudSprite(dark, new Vector4(39, 39, 39, 39));
            ImportHudSprite(paper, new Vector4(39, 39, 39, 39));
            ImportHudSprite(track, new Vector4(21, 0, 21, 0));
            ImportHudSprite(fill, new Vector4(21, 0, 21, 0));
            ImportHudSprite("BattleHud/JadeHudCheck", Vector4.zero);
            Update("Endless/EndlessHudPanel", root =>
            {
                BindHud(root, paper, "top");
                BindHud(root, dark, "boss", "banner", "tip", "boon", "level");
                BindHud(root, track, "top/heartTrack", "boss/bossTrack");
                BindHud(root, fill, "top/heartTrack/heartFill", "boss/bossTrack/bossFill");
                BindHud(root, button, "start");
                root.Find("start/label").GetComponent<Text>().color = Ink;
                BindHud(root, "Jade/Jade_Close", "modal/modalClose");
            });
            Update("BattleHudPanel", root =>
            {
                BindHud(root, dark, "infoPlate", "assistPlate", "scoreFrame", "notice");
                BindHud(root, paper, "phaseIcon");
                BindHud(root, track, "progressBar", "bossFrame");
                BindHud(root, fill, "progressFill", "bossBar");
                BindHud(root, button, "btnRemovePiece");
            });
            Update("PreparePanel", root =>
            {
                BindHud(root, button, "btnEye", "btnSkip");
                BindHud(root, dark, "hintPlate");
            });
            Update("SettlePanel", root =>
            {
                BindHud(root, button, "btnContinue");
                BindHud(root, "Jade/Jade_Dialog", "background");
            });
            Update("RewardPanel", root => BindHud(root, "Jade/Jade_Dialog", "background"));
            Update("Story/TutorialPanel", root => BindHud(root, paper, "Hint"));
            Update("Victory/BossIntroPanel", root => BindHud(root, dark, "banner"));
            Update("Victory/BossVictoryPanel", root => BindHud(root, dark, "banner"));
            Update("Notice/BattleEventNotice", root =>
            {
                BindHud(root, dark, "");
                BindHud(root, "BattleHud/JadeHudCheck", "icon");
            }, "Item");
        }

        /// <summary>只配置本批新增的独立控件，整矩形网格保留透明边距和九宫格切片。</summary>
        private static void ImportHudSprite(string name, Vector4 border)
        {
            var importer = AssetImporter.GetAtPath(Art + name + ".png") as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("缺少战斗控件源图 " + name);
            }
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        /// <summary>仅切换图和适配方式。保留原材质、射线设置、血量染色和横向填充进度。</summary>
        private static void BindHud(Transform root, string name, params string[] paths)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png");
            if (sprite == null)
            {
                throw new InvalidOperationException("找不到战斗控件素材 " + name);
            }
            foreach (string path in paths)
            {
                Transform node = path.Length == 0 ? root : root.Find(path);
                if (node == null || !node.TryGetComponent(out Image image))
                {
                    throw new InvalidOperationException("找不到战斗控件 " + root.name + "/" + path);
                }
                image.sprite = sprite;
                if (image.type != Image.Type.Filled)
                {
                    image.type = sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
                }
            }
        }

        /// <summary>打开一个预制体副本并装配。装配成功后保存，再归还临时预览场景。</summary>
        private static void Update(string name, Action<Transform> apply, string folder = "Panel")
        {
            string path = "Assets/GameRes/UI/" + folder + "/" + name + ".prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                apply(root.transform);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("战斗 UI 保存失败：" + path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
