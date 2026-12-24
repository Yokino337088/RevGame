using System;
using System.IO;
using System.Collections.Generic;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>九路围棋的局内控件制作配方。只修改原面板，不修改棋盘、立绘和场景。</summary>
    public static class GoHudBuild
    {
        /// <summary>沿用原有对局预制体的路径和 GUID。</summary>
        private const string Panel = "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab";
        /// <summary>专属图形归入 PvpMenu，跨玩法按钮保留在 UIBattle。</summary>
        private const string Folder = "Assets/GameRes/Art/UI/PvpMenu/GoHud";
        /// <summary>暗色文字。</summary>
        private static readonly Color Ink = new Color32(18,63,61,255);
        /// <summary>深色底上的文字。</summary>
        private static readonly Color Cream = new Color32(255,249,223,255);

        /// <summary>从源稿导入透明切片，胜率底轨沿用原有 PvpAgent 租约。</summary>
        [RevAutomationAction("game.pvp.go-hud-art", Environment = "edit", Keys = new string[0], Description = "重装九路围棋对局控件与图集")]
        public static object Bake(RevAutomationRequest request)
        {
            var source = Path.GetFullPath(Path.Combine(Application.dataPath,"../../../美术/6.3astra生成素材/矢量作图/08_九路围棋局内/03_PNG素材"));
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/Art/UI/PvpMenu","GoHud");
            }
            var sprites = new Dictionary<string,Sprite>();
            foreach (string file in Directory.GetFiles(source,"*.png",SearchOption.AllDirectories))
            {
                string key = Path.GetFileNameWithoutExtension(file);
                if (key == "Trim_Turn" || key == "Icon_Stop" || key.StartsWith("Btn_jade_356",StringComparison.Ordinal))
                {
                    continue;
                }
                string path = key == "Rate_Track" ? "Assets/GameRes/Art/UI/Pvp/PvpWinRateTrack.png" : Folder + "/Go_" + key + ".png";
                File.Copy(file,path,true);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spriteBorder = Vector4.zero;
                importer.mipmapEnabled = importer.isReadable = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                sprites.Add(key,AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path));
            }
            var root = PrefabUtility.LoadPrefabContents(Panel);
            try
            {
                new Layout(root.transform,sprites).Build();
                if (PrefabUtility.SaveAsPrefabAsset(root,Panel)==null)
                {
                    throw new InvalidOperationException(Panel);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            GameSpriteAtlasBuild.ConfigureAgentAtlases();
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIMenus");
            return new Result { count = sprites.Count };
        }

        /// <summary>制作回执。</summary>
        [Serializable] private sealed class Result
        {
            /// <summary>引用的切片数。</summary>
            public int count;
        }

        /// <summary>静态预览实际预制体，仅在临时画布上显示示例数字。</summary>
        [RevAutomationAction("game.pvp.go-hud-preview", Environment = "edit", Keys = new string[0], Description = "绘制九路对局信息和按钮")]
        public static object Preview(RevAutomationRequest request)
        {
            return GameUiPreviewAutomation.CapturePrefab(Panel,"Temp/GoHud/main.png",1920,1080,true,root =>
            {
                foreach (Transform child in root.transform)
                {
                    child.gameObject.SetActive(child.name is "top" or "controls" or "winRate");
                }
                foreach (Transform child in root.transform.Find("controls"))
                {
                    child.gameObject.SetActive(child.name is "back" or "agentSettings" or "hint" or "pass" or "resign" or "toggleHints" or "rail");
                }
            });
        }

        /// <summary>各分组使用设计框中心坐标，装饰不截获点击。</summary>
        private sealed class Layout
        {
            /// <summary>面板根节点。</summary>
            private readonly Transform root;
            /// <summary>本轮切片。</summary>
            private readonly Dictionary<string,Sprite> art;
            /// <summary>沿用对局原字库。</summary>
            private readonly Font font;
            /// <summary>仅在制作期间持有预制体内容。</summary>
            internal Layout(Transform panel,Dictionary<string,Sprite> sprites)
            {
                root=panel;
                art=sprites;
                font=root.Find("top/title").GetComponent<Text>().font;
            }

            /// <summary>固定设计像素，不依赖上一次排版的锚点。</summary>
            private static RectTransform Node(Transform parent,string name,float x,float y,float w,float h)
            {
                var rect=parent.Find(name) as RectTransform;
                if (rect==null)
                {
                    rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
                    rect.SetParent(parent,false);
                }
                rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one*.5f;
                rect.sizeDelta=new Vector2(w,h);
                rect.anchoredPosition=new Vector2(x,-y);
                return rect;
            }

            /// <summary>以切图原始比例替换旧 Image，原按钮保留完整热区。</summary>
            private Image Pic(Transform parent,string name,string key,float x,float y,float scale=1)
            {
                var sprite=art[key];
                var rect=Node(parent,name,x,y,sprite.rect.width*scale,sprite.rect.height*scale);
                var img=rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
                img.overrideSprite=null;
                img.sprite=sprite;
                img.type=Image.Type.Simple;
                img.color=Color.white;
                img.material=null;
                img.raycastTarget=img.GetComponent<Button>()!=null;
                return img;
            }

            /// <summary>运行时文字仍独立更新，保留较长昵称与读秒的缩字空间。</summary>
            private void Label(Transform parent,string name,string value,float x,float y,int w,int size,Color color)
            {
                var rect=Node(parent,name,x,y,w,52);
                var text=rect.GetComponent<Text>() ?? rect.gameObject.AddComponent<Text>();
                text.font=font;
                text.alignment=TextAnchor.MiddleCenter;
                text.resizeTextForBestFit=true;
                text.fontSize=text.resizeTextMaxSize=size;
                text.resizeTextMinSize=15;
                text.color=color;
                text.fontStyle=FontStyle.Normal;
                text.raycastTarget=false;
                text.supportRichText=false;
                text.text=value;
                foreach(var effect in text.GetComponents<Shadow>())
                {
                    effect.enabled=false;
                }
            }

            /// <summary>同一座位保留轮次、空闲、低时限底图，由快照决定可见性。</summary>
            private void Seat(Transform top,bool black)
            {
                var seat=Node(top,black?"leftSeat":"rightSeat",black?-534:534,-2,409,114);
                foreach(string state in new[]{"Turn","Idle","Low"})
                {
                    Pic(seat,state,"Seat_"+state,0,0).gameObject.SetActive(black ? state=="Turn" : state=="Idle");
                }
                Pic(seat,"stone",black?"Stone_Black":"Stone_White",-147,0,.94f);
                foreach(string icon in new[]{"Clock","Captures","ClockLight","CapturesLight","ClockLow"})
                {
                    bool time=icon.StartsWith("Clock",StringComparison.Ordinal);
                    Pic(seat,icon,"Icon_"+icon,time?-66:84,24,time ? .65f : .57f).gameObject.SetActive(black?icon.EndsWith("Light",StringComparison.Ordinal):icon=="Clock"||icon=="Captures");
                }
                Color c=black?Cream:Ink;
                Label(seat,"player",black?"你":"棋盘助手",11,-23,195,32,c);
                Label(seat,"color",black?"黑方":"白方",141,-23,95,25,c);
                Label(seat,"time",black?"09:49":"10:00",6,24,103,29,c);
                Label(seat,"take","提子 0",153,24,103,24,c);
            }

            /// <summary>主操作、按下、禁用与备用图标都由同一按钮持有。</summary>
            private void Action(string name,string title,int x,int y,string type,string icon,string alt=null)
            {
                var face=Pic(root.Find("controls"),name,"Btn_"+type,x-960,y-540);
                var button=face.GetComponent<Button>();
                button.targetGraphic=face;
                button.transition=Selectable.Transition.SpriteSwap;
                string width=type.Substring(type.Length-3);
                art.TryGetValue("Btn_muted_"+width,out Sprite muted);
                button.spriteState=new SpriteState{pressedSprite=art["Btn_"+type+"_Down"],disabledSprite=muted};
                int w=int.Parse(width);
                Pic(face.transform,"glyph","Icon_"+icon,54-w/2,-4,.77f);
                if (alt!=null)
                {
                    Pic(face.transform,"alternate","Icon_"+alt,54-w/2,-4,.77f).gameObject.SetActive(false);
                }
                Label(face.transform,"label",title,24,-4,w-84,31,name=="hint"?Cream:name=="resign"?new Color32(164,62,50,255):Ink);
            }

            /// <summary>顶部和底部仍由安全区系统分别管理。胜率分界交给原有补间动画。</summary>
            internal void Build()
            {
                var top=Pic(root,"top","Header_Tray",0,-460).transform;
                Pic(top,"trim","Trim_Title",0,-29);
                Label(top,"title","九路围棋 · 本地人机",0,-29,405,34,Ink);
                Label(top,"turn","黑方落子 · 第 1 手 · 落子 0/68 · 第 13 手扩张",0,25,620,25,Ink);
                Seat(top,true);
                Seat(top,false);
                foreach(string name in new[]{"black","white"})
                {
                    Label(top,name,"",name=="black"?-534:534,0,380,31,Ink);
                    top.Find(name).GetComponent<Text>().enabled=false;
                    Node(top,name,name=="black"?-534:534,0,380,100);
                }
                Pic(root.Find("controls"),"rail","Action_Rail",13,477).transform.SetAsFirstSibling();
                Action("back","返回大厅",160,1019,"ivory_272","Back");
                Action("agentSettings","Agent 设置",211,793,"ivory_356","Agent");
                Action("agent","Agent托管",211,686,"ivory_356","Agent","Auto");
                Action("reconnect","重连对局",211,550,"ivory_356","Reconnect");
                Action("toggleHints","隐藏辅助",1705,1019,"ivory_326","Hide","Show");
                Action("pass","停一手",699,1019,"ivory_246","Pass");
                Action("resign","认输",960,1019,"red_246","Flag");
                Action("hint","落子建议",1233,1019,"jade_270","Hint","Wait");
                var rate=Pic(root,"winRate","Rate_Frame",0,402).transform;
                rate.SetSiblingIndex(root.Find("invite").GetSiblingIndex());
                Pic(rate,"left","Rate_KeyB",-480,0);
                Pic(rate,"right","Rate_KeyW",377,0);
                Label(rate,"blackPercent","黑 40%",-400,0,118,26,Cream);
                Label(rate,"whitePercent","白 60%",456,0,118,26,Cream);
                var bar=Node(rate,"bar",0,0,648,22);
                Pic(bar,"whiteFill","Rate_Track",0,0);
                var mask=Node(bar,"blackMask",0,0,0,0);
                mask.anchorMin=Vector2.zero;
                mask.anchorMax=new Vector2(.4f,1);
                if (!mask.GetComponent<RectMask2D>())
                {
                    mask.gameObject.AddComponent<RectMask2D>();
                }
                var dark=Pic(mask,"blackFill","Rate_Dark",0,0).rectTransform;
                dark.anchorMin=Vector2.zero;
                dark.anchorMax=new Vector2(2.5f,1);
                dark.sizeDelta=Vector2.zero;
                Pic(bar,"mid","Rate_Mid",0,0);
                Pic(bar,"cursor","Rate_Cursor",-65,0,.86f);
                rate.gameObject.SetActive(false);
            }
        }
    }
}
