using System;
using System.IO;
using System.Collections.Generic;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>只迁移无尽选阵外围和独立暂停页，原有三张木牌和动态背景保持原引用。</summary>
    public static class EndlessWheatBuild
    {
        /// <summary>两页共享的烘焙图目录。</summary>
        private const string Folder = "Assets/GameRes/Art/UI/EndlessMenu/Wheat";
        /// <summary>原始面板目录。</summary>
        private const string Panels = "Assets/GameRes/UI/Panel/Endless/";
        /// <summary>本次制作的切片数量。</summary>
        [Serializable] private sealed class Result
        {
            /// <summary>实际保存的源图数。</summary>
            public int count;
        }

        /// <summary>按源图名导入，复用原面板 GUID，保存完两页后按真实引用重建图集。</summary>
        [RevAutomationAction("game.endless.wheat-art", Environment = "edit", Keys = new string[0], Description = "装配金色麦田暂停页和无尽圣坛外围控件")]
        public static object Bake(RevAutomationRequest request)
        {
            string source = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/无尽模式/03_PNG素材"));
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/Art/UI/EndlessMenu", "Wheat");
            }
            var sprites = new Dictionary<string, Sprite>();
            foreach (string file in Directory.GetFiles(source, "*.png", SearchOption.AllDirectories))
            {
                string key = Path.GetFileNameWithoutExtension(file);
                string path = Folder + "/Wheat_" + key + ".png";
                if (File.Exists(path) && System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), File.ReadAllBytes(file)))
                {
                    var existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    if (existing != null)
                    {
                        sprites.Add(key, existing);
                        continue;
                    }
                }
                File.Copy(file, path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = 2048;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = importer.isReadable = false;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                sprites.Add(key, AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path));
            }
            foreach (string name in new[] { "EndlessEntryPanel", "EndlessHudPanel" })
            {
                string path = Panels + name + ".prefab";
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    bool entry = name == "EndlessEntryPanel";
                    var page = new Page(entry ? root.transform : root.transform.Find("pauseMenu"), sprites);
                    if (entry)
                    {
                        page.Entry();
                    }
                    else
                    {
                        page.Pause();
                    }
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                    {
                        throw new InvalidOperationException(path);
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            GameSpriteAtlasBuild.ConfigureEndlessMenuAtlas();
            return new Result { count = sprites.Count };
        }

        /// <summary>仅预览控件间距，不初始化战斗或写入存档。</summary>
        [RevAutomationAction("game.endless.wheat-preview", Environment = "edit", Keys = new string[0], Description = "选阵外围布局预览")]
        public static object Preview(RevAutomationRequest request)
        {
            return GameUiPreviewAutomation.CapturePrefab(Panels + "EndlessEntryPanel.prefab", "Temp/EndlessPause/entry.png", 1920, 1080, true, entry =>
            {
                var root = entry.transform;
                root.Find("best").GetComponent<Text>().text = "最高战绩    18733";
                root.Find("formationPreview").GetComponent<Text>().text = "重弩 1★ ×2 · 弓箭手 1★ ×2 · 盾战 1★ ×2 · 剑士 1★ ×2";
                root.Find("handRow").GetComponent<Text>().text = "重弩 1★ · 盾战 1★ · 弓箭手 1★";
                root.Find("tipRow").GetComponent<Text>().text = "弩雨适合打直线来敌。盾战、剑士守外侧，让重弩朝向来路；先补漏怪的一侧。";
                root.Find("resume").gameObject.SetActive(true);
            });
        }

        /// <summary>按画稿中心坐标放置，按钮子节点跟随按钮本身。</summary>
        private sealed class Page
        {
            /// <summary>当前页面。</summary>
            private readonly Transform root;
            /// <summary>共享切片。</summary>
            private readonly Dictionary<string, Sprite> art;
            /// <summary>原预制体中文字库。</summary>
            private readonly Font font;
            /// <summary>说明文字墨色。</summary>
            private static readonly Color Ink = new Color32(18,63,61,255);
            /// <summary>深色操作按钮上的浅字。</summary>
            private static readonly Color Cream = new Color32(255,249,223,255);

            /// <summary>从两页共有的标题节点读取字体。</summary>
            internal Page(Transform parent, Dictionary<string, Sprite> images)
            {
                root = parent;
                art = images;
                font = parent.Find("title").GetComponent<Text>().font;
            }

            /// <summary>已有交互节点不改名、不换对象。</summary>
            private static RectTransform Place(Transform parent, string name, float x, float y, float w, float h)
            {
                var rect = parent.Find(name) as RectTransform;
                if (rect == null)
                {
                    rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
                    rect.SetParent(parent, false);
                }
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
                rect.sizeDelta = new Vector2(w,h);
                rect.anchoredPosition = new Vector2(x,-y);
                return rect;
            }

            /// <summary>使用源图比例，禁用旧拉伸材质和装饰射线。</summary>
            private Image ImageAt(string name, string key, int x, int y, float scale = 1, Transform parent = null)
            {
                Sprite sprite = art[key];
                if (parent == null)
                {
                    parent = root;
                    x -= 960;
                    y -= 540;
                }
                var rect = Place(parent,name,x,y,sprite.rect.width * scale,sprite.rect.height * scale);
                var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
                image.sprite = sprite;
                image.material = null;
                image.type = Image.Type.Simple;
                image.color = Color.white;
                image.preserveAspect = true;
                image.raycastTarget = false;
                return image;
            }

            /// <summary>按压只交换同尺寸切片，原事件仍由按钮接收。</summary>
            private Transform Action(string name, string key, int x, int y, float scale = 1)
            {
                var image = ImageAt(name,key,x,y,scale);
                image.raycastTarget = true;
                var button = image.GetComponent<Button>();
                button.targetGraphic = image;
                button.transition = Selectable.Transition.SpriteSwap;
                button.spriteState = new SpriteState { pressedSprite = art[key == "Nav_Close" ? "Nav_ClosePressed" : key + "_Pressed"] };
                return image.transform;
            }

            /// <summary>变化中的回合和阵容使用真实文字，长内容在本行内缩小。</summary>
            private Text Label(string name, int x, int y, int w, int h, int size, Color color, string value = null, Transform parent = null)
            {
                var rect = Place(parent ?? root,name,x,y,w,h);
                var text = rect.GetComponent<Text>() ?? rect.gameObject.AddComponent<Text>();
                text.font = font;
                text.color = color;
                text.alignment = TextAnchor.MiddleCenter;
                text.resizeTextMinSize = 16;
                text.fontSize = text.resizeTextMaxSize = size;
                text.resizeTextForBestFit = true;
                text.fontStyle = FontStyle.Normal;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Truncate;
                text.raycastTarget = false;
                if (value != null)
                {
                    text.text = value;
                }
                foreach (var shadow in rect.GetComponents<Shadow>())
                {
                    shadow.enabled = false;
                }
                return text;
            }

            /// <summary>仅布局木牌上下的区域，给原卡片抬升和投影留出空间。</summary>
            internal void Entry()
            {
                root.Find("title").GetComponent<Text>().enabled = false;
                ImageAt("wheatHeading","Heading_Entry",960,89);
                Action("close","Nav_Close",1840,75);
                var plaque = ImageAt("scorePlate","Entry_Best",960,190);
                Label("best",30,-350,320,53,28,Cream);
                plaque.transform.SetAsFirstSibling();
                plaque.transform.SetSiblingIndex(root.Find("templeArt").GetSiblingIndex());
                ImageAt("trophy","Icon_Trophy",817,189,.78f);
                var summary = ImageAt("summaryPlate","Entry_Summary",960,737);
                summary.transform.SetAsFirstSibling();
                summary.transform.SetSiblingIndex(root.Find("templeArt").GetSiblingIndex());
                string[] icons = { "Lineup", "Hand", "Tips" };
                string[] labels = { "开局棋子", "起手手牌", "首波打法" };
                string[] rows = { "formationPreview", "handRow", "tipRow" };
                for (int i=0; i<3; i++)
                {
                    int y = 679 + 54*i;
                    ImageAt("rowIcon"+i,"Icon_"+icons[i],407,y,.74f);
                    Label("rowLabel"+i,-458,y-540,142,50,28,Ink,labels[i]);
                    Label(rows[i],115,y-540,910,50,27,Ink).alignment = TextAnchor.MiddleLeft;
                }
                var start = Action("start","Entry_Start",762,937);
                ImageAt("play","Icon_Play",-141,-4,.87f,start);
                Label("label",0,-4,230,78,44,Cream,"开始",start);
                var resume = Action("resume","Entry_Resume",1206,937);
                ImageAt("continueIcon","Icon_Resume",-125,-4,.77f,resume);
                ImageAt("recordsIcon","Icon_Records",-125,-4,.77f,resume).gameObject.SetActive(false);
                Label("label",26,-4,240,74,34,Ink,"继续上局",resume);
            }

            /// <summary>仅装配暂停分支，升级和结算继续使用各自的原弹层。</summary>
            internal void Pause()
            {
                Place(root.parent,root.name,0,0,1920,1080);
                root.GetComponent<Image>().sprite = art["Pause_Wheat"];
                root.GetComponent<Image>().type = Image.Type.Simple;
                root.Find("heading").GetComponent<Text>().enabled = false;
                ImageAt("border","Pause_Border",960,540);
                ImageAt("wheatHeading","Heading_Pause",960,121,1.13f);
                ImageAt("summaryPlate","Pause_Summary",960,230).transform.SetAsFirstSibling();
                // 两端星标之间留出呼吸空间，长祝福可以在中间分成两行。
                Label("title",0,-310,462,68,32,Ink);
                string[] keys = { "Continue","Save","Finish" };
                for (int i=0;i<3;i++)
                {
                    var button = Action("choice"+i,"Pause_"+keys[i],960,376+166*i);
                    ImageAt("symbol","Icon_"+keys[i],-366,-5,1,button);
                    Label("label",0,-6,540,94,46,i==0 ? Cream : i==1 ? Ink : new Color32(145,60,48,255),null,button);
                }
                ImageAt("divider","Decor_Divider",960,832);
                var toggle = ImageAt("reroll","Pause_SwitchRail",960,938);
                toggle.raycastTarget = true;
                toggle.GetComponent<Button>().targetGraphic = toggle;
                ImageAt("shake","Icon_Shake",-151,-4,.75f,toggle.transform);
                Label("label",-25,-4,191,74,33,Ink,"屏幕抖动",toggle.transform);
                ImageAt("on","Switch_On",130,-4,1,toggle.transform).gameObject.SetActive(false);
                ImageAt("off","Switch_Off",130,-4,1,toggle.transform).gameObject.SetActive(true);
                Action("modalClose","Nav_Close",1816,100,.93f);
            }
        }
    }
}
