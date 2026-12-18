using System;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>在原有远征与剧情预制体上替换显示层，保留全屏输入面、立绘和剧情节点。</summary>
    public static class JourneyUiBuild
    {
        /// <summary>与现有返回、设置素材共享 UIMenus 图集。</summary>
        private const string Folder = "Assets/GameRes/Art/UI/Journey";
        /// <summary>剧情面板路径。</summary>
        private const string Story = "Assets/GameRes/UI/Panel/Story/StoryPanel.prefab";
        /// <summary>战斗面板路径。</summary>
        private const string Hud = "Assets/GameRes/UI/Panel/BattleHudPanel.prefab";
        /// <summary>正文深墨色。</summary>
        private static readonly Color Ink = new Color32(22,66,60,255);

        /// <summary>从美术目录同步切片，重新收集引用，移除已经没有消费者的旧图。</summary>
        [RevAutomationAction("game.journey.art", Environment = "edit", Keys = new string[0], Description = "装配远征顶栏与剧情对白切片")]
        public static object Bake(RevAutomationRequest request)
        {
            string source = Path.GetFullPath(Path.Combine(Application.dataPath,"../../../美术/6.3astra生成素材/矢量作图/09_远征与剧情/PNG"));
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/Art/UI","Journey");
            }
            foreach (string file in Directory.GetFiles(source,"*.png"))
            {
                string path = Folder + "/" + Path.GetFileName(file);
                File.Copy(file,path,true);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = importer.isReadable = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.alphaIsTransparency = true;
                // 九宫格保住正文底边的山景、分隔线和右上角棋子。
                importer.spriteBorder = path.EndsWith("JourneyCard.png",StringComparison.Ordinal)
                    ? new Vector4(220,100,310,104) : Vector4.zero;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
            }
            foreach (string path in new[] { Hud, Story })
            {
                var panel = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    if (path == Hud)
                    {
                        var home = Picture(panel.transform,"btnHome","JourneyBack",true);
                        home.rectTransform.sizeDelta = new Vector2(288,82);
                        var text = home.GetComponentInChildren<Text>(true);
                        Position(text.rectTransform,.28f,.10f,.94f,.97f);
                        Style(text,31,Ink,TextAnchor.MiddleCenter);
                        var gear = Picture(panel.transform,"btnSettings","Jade_Gear",true);
                        gear.rectTransform.sizeDelta = new Vector2(106,106);
                    }
                    else
                    {
                        Dialogue(panel.transform.Find("storyView"));
                    }
                    if (PrefabUtility.SaveAsPrefabAsset(panel,path) == null)
                    {
                        throw new InvalidOperationException(path);
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(panel);
                }
            }
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIMenus");
            return new Result { updated = 2 };
        }

        /// <summary>报告已保存的预制体数量。</summary>
        [Serializable] private sealed class Result
        {
            /// <summary>仅在两个页面都保存后返回。</summary>
            public int updated;
        }

        /// <summary>旧按钮仍用自己的 Button 和事件，只移除原材质及旧图。</summary>
        private static Image Picture(Transform parent,string name,string key,bool input=false)
        {
            var node = parent.Find(name);
            if (node == null)
            {
                node = new GameObject(name,typeof(RectTransform)).transform;
                node.SetParent(parent,false);
            }
            var image = node.GetComponent<Image>() ?? node.gameObject.AddComponent<Image>();
            var folder = key=="Jade_Gear" ? "Assets/GameRes/Art/UI/Jade" : Folder;
            image.overrideSprite = null;
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(folder+"/"+key+".png") ?? throw new InvalidOperationException(key);
            image.type = key=="JourneyCard" ? Image.Type.Sliced : Image.Type.Simple;
            image.material = null;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = input;
            return image;
        }

        /// <summary>新锚点覆盖原图留白，跟随安全设计框缩放。</summary>
        private static void Position(RectTransform rect,float left,float bottom,float right,float top)
        {
            rect.anchorMin = new Vector2(left,bottom);
            rect.anchorMax = new Vector2(right,top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>正文缩字由 StoryView 自己在整句测量后处理。</summary>
        private static void Style(Text text,int size,Color color,TextAnchor alignment)
        {
            text.color=color;
            text.alignment=alignment;
            text.fontSize=text.resizeTextMaxSize=size;
            text.resizeTextMinSize=18;
            text.resizeTextForBestFit=text.name!="dialogue";
            text.raycastTarget=false;
            foreach(var shadow in text.GetComponents<Shadow>())
            {
                shadow.enabled=false;
            }
        }

        /// <summary>章名和署名分别占一行，页脚留出进度及下一句箭头的空间。</summary>
        public static void Dialogue(Transform view)
        {
            var card=Picture(view,"DialogueCard","JourneyCard").rectTransform;
            Position(card,.46f,.08f,.965f,.55f);
            var skip=Picture(view,"btnSkip","JourneySkip",true);
            var skipLabel=skip.GetComponentInChildren<Text>(true);
            Position(skipLabel.rectTransform,.29f,.09f,.94f,.98f);
            Style(skipLabel,29,Color.white,TextAnchor.MiddleCenter);
            var name=Picture(card,"namePlate","JourneyName");
            name.transform.SetAsFirstSibling();
            Position(name.rectTransform,.063f,.695f,.36f,.833f);
            var book=Picture(card,"chapterIcon","JourneyBook");
            Position(book.rectTransform,.064f,.86f,.12f,.95f);
            book.preserveAspect=true;
            var arrow=Picture(card,"advance","JourneyAdvance");
            Position(arrow.rectTransform,.858f,.045f,.932f,.14f);
            arrow.preserveAspect=true;
            var title=card.Find("title").GetComponent<Text>();
            Position(title.rectTransform,.136f,.85f,.835f,.96f);
            Style(title,30,Ink,TextAnchor.MiddleLeft);
            var speaker=card.Find("speaker").GetComponent<Text>();
            Position(speaker.rectTransform,.106f,.706f,.317f,.838f);
            Style(speaker,30,Color.white,TextAnchor.MiddleCenter);
            var body=card.Find("dialogue").GetComponent<Text>();
            Position(body.rectTransform,.073f,.19f,.928f,.665f);
            Style(body,33,Ink,TextAnchor.UpperLeft);
            var count=card.Find("counter").GetComponent<Text>();
            Position(count.rectTransform,.073f,.04f,.84f,.145f);
            Style(count,23,new Color32(54,104,89,255),TextAnchor.MiddleLeft);
        }
    }
}
