using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>在原书册上更新装帧，沿用开合控制器、正文配置、拖拽和按钮事件。</summary>
    public static class AbbeyBookBuild
    {
        /// <summary>正视全幅纹理直接给翻页材质，不能进入旋转图集。</summary>
        private const string Book = "Assets/GameRes/UI/Panel/YayaMemories/Book/";
        /// <summary>两本书共用的控件图集目录。</summary>
        private const string Shared = "Assets/GameRes/Art/UI/YayaMemories/";
        /// <summary>开源专用纹章只在项目页加载。</summary>
        private const string Project = "Assets/GameRes/Art/UI/ProjectOpenSource/";
        /// <summary>以画面中心缩放，宽高各乘根号 1.1。</summary>
        private const float Scale = 1.04881f;
        /// <summary>奶白纸面上的墨色正文。</summary>
        private static readonly Color Ink = new Color32(24,79,77,255);

        /// <summary>导入定稿的无字底图与控件，再按各自页面结构装配。</summary>
        public static void Bake()
        {
            Import("01_书本/MemoryFront", Book + "BookCover.png", false);
            Import("01_书本/MemoryPaper", Book + "OpenBook.png", false);
            Import("01_书本/ProjectFront", Book + "ProjectFront.png", false);
            Import("01_书本/ProjectPaper", Book + "ProjectPaper.png", false);
            Import("01_书本/ReadingRoom", Book + "ReadingRoom.png", false);
            foreach (string key in new[] { "BookHeading","Next","Previous","Close","BookNotice","Icon_close","Icon_prev","Icon_next","Icon_copy","Icon_team","Icon_link","Primary","Secondary","PageCurl" })
            {
                Import((key == "PageCurl" ? "04_翻页效果/" : "02_控件/") + key, Shared + "Abbey" + key + ".png", true);
            }
            foreach (string key in new[] { "ProjectSignature","Rule","Medallion_team","Medallion_repo","Quill" })
            {
                Import("03_纹章与花饰/" + key, Project + "Abbey" + key + ".png", true);
            }
            Import("03_纹章与花饰/LockedLandscape", Shared + "AbbeyLockedLandscape.png", true);
            Save(false);
            Save(true);
        }

        /// <summary>保留原 GUID，透明控件用完整矩形，纸张保持非二次幂尺寸。</summary>
        private static void Import(string key, string path, bool sprite)
        {
            File.Copy(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/18_晨露书阁/03_PNG素材", key + ".png"), path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = sprite ? TextureImporterType.Sprite : TextureImporterType.Default;
            importer.mipmapEnabled = importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = sprite;
            importer.alphaSource = sprite ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.maxTextureSize = 2048;
            if (sprite)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
            }
            importer.SaveAndReimport();
        }

        /// <summary>按稿件左上原点定位，不改变父级安全画幅。</summary>
        private static void Place(Transform node, float x, float y, float w, float h)
        {
            var rect = (RectTransform)node;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.sizeDelta = new Vector2(w,h) * Scale;
            rect.anchoredPosition = new Vector2((x-960)*Scale, 6-(y-534)*Scale);
        }

        /// <summary>更新标题和正文样式，保留原本的文本组件绑定。</summary>
        private static Text Label(Transform root, string name, float x, float y, float w, float h, int size, bool light = false)
        {
            Text t = root.Find(name).GetComponent<Text>();
            Place(t.transform,x,y,w,h);
            t.fontSize = size;
            t.color = light ? new Color32(255,253,240,255) : Ink;
            t.alignment = TextAnchor.MiddleCenter;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 16;
            t.resizeTextMaxSize = size;
            foreach (var shadow in t.GetComponents<Shadow>())
            {
                shadow.enabled = false;
            }
            return t;
        }

        /// <summary>新增装饰不参与射线；原有交互节点继续使用其命中设置。</summary>
        private static Image Pic(Transform parent, string name, string key, float x, float y, float w, float h, bool project = false)
        {
            Transform node = parent.Find(name);
            if (node == null)
            {
                node = new GameObject(name,typeof(RectTransform),typeof(Image)).transform;
                node.SetParent(parent,false);
                node.gameObject.layer = parent.gameObject.layer;
                node.GetComponent<Image>().raycastTarget = false;
            }
            Place(node,x,y,w,h);
            Image image = node.GetComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>((project ? Project : Shared) + "Abbey" + key + ".png") ?? throw new InvalidOperationException(key);
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.material = null;
            return image;
        }

        /// <summary>图标和文字保持在按钮本地坐标内，挑战按钮也能复用。</summary>
        private static void Action(Transform root, string name, string key, string icon, float x, float y, float w, float h, bool light)
        {
            Image face = Pic(root,name,key,x,y,w,h);
            Text text = face.GetComponentInChildren<Text>(true);
            text.color = light ? Color.white : Ink;
            text.fontSize = h > 70 ? 30 : 26;
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(.57f,.54f);
            text.rectTransform.sizeDelta = new Vector2(w*.78f,h*.85f);
            text.rectTransform.anchoredPosition = Vector2.zero;
            Image glyph = Pic(face.transform,"AbbeyGlyph","Icon_"+icon,960,540,48,48);
            glyph.rectTransform.anchorMin = glyph.rectTransform.anchorMax = new Vector2(.17f,.54f);
            glyph.rectTransform.anchoredPosition = Vector2.zero;
            glyph.color = text.color;
        }

        /// <summary>只更新书本预制体，避免重制大厅和玩家已读状态。</summary>
        private static void Save(bool memory)
        {
            string path = "Assets/GameRes/UI/Panel/" + (memory ? "YayaMemories/YayaMemoryBookPanel" : "ProjectOpenSource/ProjectOpenSourcePanel") + ".prefab";
            GameObject obj = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform root = obj.transform;
                var back = root.Find("Backdrop").GetComponent<RawImage>();
                back.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Book+"ReadingRoom.png");
                back.color = Color.white;
                root.Find("Paper").GetComponent<RawImage>().texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Book+(memory?"OpenBook":"ProjectPaper")+".png");
                root.Find("Cover").GetComponent<RawImage>().texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Book+(memory?"BookCover":"ProjectFront")+".png");
                Label(root,memory?"CoverTitle/Title":"CoverTitle/CoverStamp",974,702,500,90,66);
                Transform nav = memory ? root : root.Find("Navigation");
                Action(nav,"btnNext","Next","next",1575,904,190,66,true);
                Action(nav,"btnPrevious","Previous","prev",345,904,190,66,false);
                Action(nav,"btnClose","Close","close",1539,132,168,60,false);
                Label(nav,"PageNumber",960,936,174,47,26);
                Pic(nav,"Corner","PageCurl",1720,906,68,68);
                if (memory)
                {
                    StyleMemory(root);
                }
                else
                {
                    StyleProject(root);
                }
                if (PrefabUtility.SaveAsPrefabAsset(obj,path)==null)
                {
                    throw new InvalidOperationException(path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(obj);
            }
        }

        /// <summary>插画和文字分层，锁页只在未取得当前插画时显示。</summary>
        private static void StyleMemory(Transform root)
        {
            Transform words = root.Find("Words");
            Pic(words,"ChapterPlate","BookHeading",960,116,660,100);
            Label(words,"Chapter",960,116,486,66,42,true);
            Label(words,"Caption",960,877,995,61,29);
            Label(words,"Unavailable",960,496,1110,90,38);
            Image locked = Pic(words,"Locked","LockedLandscape",960,511,1158,651);
            locked.transform.SetAsFirstSibling();
            locked.gameObject.SetActive(false);
            root.Find("DragHint").gameObject.SetActive(false);
            root.Find("Notice/Frame").gameObject.SetActive(false);
            root.Find("Notice/Fill").GetComponent<Image>().sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Shared+"AbbeyBookNotice.png");
            root.Find("Notice/Fill").GetComponent<Image>().color = Color.white;
        }

        /// <summary>为正式项目书装配赞助按钮和弹层。</summary>
        public static void BakeSponsor()
        {
            const string prefab = "Assets/GameRes/UI/Panel/ProjectOpenSource/ProjectOpenSourcePanel.prefab";
            const string texture = Book + "WeChatSponsor.png";
            File.Copy(Path.Combine(Application.dataPath, "../../../../docs/images/wechat-sponsor.png"), texture, true);
            AssetDatabase.ImportAsset(texture, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texture);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.SaveAndReimport();
            var root = PrefabUtility.LoadPrefabContents(prefab);
            try
            {
                var overview = root.transform.Find("Pages/Overview");
                var template = overview.Find("btnCopyGroup");
                if (overview.Find("btnSponsor") == null)
                {
                    UnityEngine.Object.Instantiate(template, overview, false).name = "btnSponsor";
                }
                Action(overview,"btnSponsor","Secondary","team",541,898,245,62,false);
                overview.Find("btnSponsor").GetComponentInChildren<Text>().text = "赞助作者";
                var layer = root.transform.Find("Sponsor");
                if (layer == null)
                {
                    layer = new GameObject("Sponsor",typeof(RectTransform),typeof(Image)).transform;
                    layer.SetParent(root.transform,false);
                    var rect = (RectTransform)layer;
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                    layer.GetComponent<Image>().color = new Color(.08f,.26f,.23f,.58f);
                    new GameObject("Code",typeof(RectTransform),typeof(RawImage)).transform.SetParent(layer,false);
                    UnityEngine.Object.Instantiate(overview.Find("RepositoryAddress"),layer,false).name = "Thanks";
                    UnityEngine.Object.Instantiate(template,layer,false).name = "btnCloseSponsor";
                }
                layer.SetAsLastSibling();
                // 纸面按弹层尺寸烘焙，保留细描边和圆角。
                const string cardPath = Book + "SponsorCard.png";
                File.Copy(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/18_晨露书阁/赞助卡/SponsorCard.png"), cardPath, true);
                AssetDatabase.ImportAsset(cardPath, ImportAssetOptions.ForceSynchronousImport);
                var cardImporter = (TextureImporter)AssetImporter.GetAtPath(cardPath);
                cardImporter.alphaIsTransparency = true;
                cardImporter.mipmapEnabled = false;
                cardImporter.npotScale = TextureImporterNPOTScale.None;
                cardImporter.SaveAndReimport();
                if (layer.Find("Card") != null)
                {
                    UnityEngine.Object.DestroyImmediate(layer.Find("Card").gameObject);
                }
                var card = new GameObject("Card", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                card.transform.SetParent(layer, false);
                card.transform.SetAsFirstSibling();
                card.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(cardPath);
                card.raycastTarget = false;
                Place(card.transform, 960, 534, 722, 910);
                var qr = layer.Find("Code").GetComponent<RawImage>();
                qr.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texture);
                qr.raycastTarget = false;
                Place(qr.transform,960,532,501,501f*qr.texture.height/qr.texture.width);
                Label(layer,"Thanks",960,142,590,58,36).text = "感谢各位同志的支持";
                Action(layer,"btnCloseSponsor","Close","close",960,919,174,60,false);
                layer.Find("btnCloseSponsor").GetComponentInChildren<Text>().text = "关闭";
                layer.gameObject.SetActive(false);
                if (PrefabUtility.SaveAsPrefabAsset(root,prefab)==null)
                {
                    throw new InvalidOperationException(prefab);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>项目联系信息保持实时文本，按钮保留原点击路径。两侧各有独立正文栏。</summary>
        private static void StyleProject(Transform root)
        {
            Transform page = root.Find("Pages/Overview");
            Transform author = root.Find("Pages/Author");
            Pic(page,"OverviewHeadingPlate","BookHeading",960,116,660,100);
            // 旧预制体把标题放在牌内；恢复为同级后统一按设计画幅定位。
            page.Find("OverviewHeadingPlate/OverviewHeading")?.SetParent(page,false);
            Label(page,"OverviewHeading",960,116,480,66,43,true);
            Pic(author,"AuthorHeadingPlate","BookHeading",960,116,660,100);
            Label(author,"AuthorHeading",960,116,480,66,43,true);
            Pic(page,"Emblem","ProjectSignature",540,445,660,490,true);
            Pic(page,"RepositorySeal","Medallion_repo",1142,277,87,87,true);
            Pic(page,"GroupSeal","Medallion_team",1142,630,87,87,true);
            Pic(page,"Divider","Rule",1374,537,532,48,true);
            string[] credits = { "TechnicalLead","ArtWorkflow","Design","Friend" };
            for (int i=0;i<credits.Length;i++)
            {
                var line = Label(page,credits[i],562,704+i*47,560,46,30);
                line.alignment = TextAnchor.MiddleLeft;
                if (i==3)
                {
                    line.text = "友情赞助：依薇尔";
                }
            }
            var template = page.Find("Design").GetComponent<Text>();
            foreach (string name in new[] { "CodeTitle","GroupTitle" })
            {
                if (page.Find(name)==null)
                {
                    UnityEngine.Object.Instantiate(template,page,false).name=name;
                }
            }
            Label(page,"CodeTitle",1340,275,322,62,39).text="开源仓库";
            Label(page,"GroupTitle",1396,632,484,62,36).text="游戏开发技术交流群";
            Label(page,"RepositoryAddress",1374,363,680,60,34).text="github.com/Yokino337088/RevGame";
            Label(page,"GroupNumber",1374,707,636,60,38).text="QQ   1130932807";
            Action(page,"btnRepository","Primary","link",1226,443,264,72,true);
            Action(page,"btnCopyRepository","Secondary","copy",1522,443,264,72,false);
            Action(page,"btnJoinGroup","Primary","team",1226,792,264,72,true);
            Action(page,"btnCopyGroup","Secondary","copy",1522,792,264,72,false);
            Label(page,"Notice",1340,848,700,39,23);
            Label(page,"NextHint",1248,906,332,48,23).text="下一页 · 作者的话";
            Pic(author,"LeftRule","Rule",547,208,534,48,true);
            Pic(author,"RightRule","Rule",1397,208,534,48,true);
            Pic(author,"Pen","Quill",1350,911,82,98,true);
            Place(author.Find("Message"),960,549,1510,624);
        }
    }
}
