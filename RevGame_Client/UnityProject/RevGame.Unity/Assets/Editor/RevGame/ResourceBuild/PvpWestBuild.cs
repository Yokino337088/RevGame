using System;
using System.IO;
using System.Collections.Generic;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>用评审通过的西欧魔幻切片重装四张对战菜单，保留原节点、脚本和交互绑定。</summary>
    public static class PvpWestBuild
    {
        /// <summary>单独目录避免与其他玩法的切片同名，沿用首屏已有的 PvpMenu 图集。</summary>
        private const string Folder = "Assets/GameRes/Art/UI/PvpMenu/West";
        /// <summary>共用墨色。</summary>
        private static readonly Color Ink = new Color32(18, 63, 61, 255);
        /// <summary>主操作字色。</summary>
        private static readonly Color Cream = new Color32(255, 249, 223, 255);
        /// <summary>辅助提示字色。</summary>
        private static readonly Color Soft = new Color32(74, 111, 103, 255);

        /// <summary>仅导入配方实际使用的图片，覆盖时保留原 GUID，重建图集时按依赖清理旧成员。</summary>
        [RevAutomationAction("game.pvp.west", Environment = "edit", Keys = new string[0], Description = "重装玩家对战四页西欧魔幻素材与图集")]
        public static object Bake(RevAutomationRequest request)
        {
            var sources = new Dictionary<string, string>();
            string source = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/03_PNG素材"));
            foreach (string file in Directory.GetFiles(source, "*.png", SearchOption.AllDirectories))
            {
                sources.Add(Path.GetFileNameWithoutExtension(file), file);
            }
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/Art/UI/PvpMenu", "West");
            }
            var cache = new Dictionary<string, Sprite>();
            foreach (string name in new[] { "Entry", "Server", "Lan", "AgentSettings" })
            {
                string path = "Assets/GameRes/UI/Panel/Pvp/Menu/Pvp" + name + "Panel.prefab";
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    new Menu(root.transform, sources, cache).Build(name);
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
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            return new Result { count = cache.Count };
        }

        /// <summary>只重装三页风景和独立边框，避免完整菜单重制覆盖现有联机控件。</summary>
        [RevAutomationAction("game.pvp.landscapes", Environment = "edit", Keys = new string[0], Description = "更新对战入口与联机页的背景及边框")]
        public static object ImportLandscapes(RevAutomationRequest request)
        {
            string source = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/03_PNG素材"));
            var sources = new Dictionary<string, string>();
            var cache = new Dictionary<string, Sprite>();
            foreach (string page in new[] { "Entry", "Server", "Lan" })
            {
                string path = "Assets/GameRes/UI/Panel/Pvp/Menu/Pvp" + page + "Panel.prefab";
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    string background = Menu.Background(page);
                    string border = Menu.Border(page);
                    sources[background] = Path.Combine(source, "01_背景", background + ".png");
                    sources[border] = Path.Combine(source, "05_装饰", border + ".png");
                    var menu = new Menu(root.transform, sources, cache);
                    root.transform.Find("screenBackground").GetComponent<Image>().sprite = menu.Art(background);
                    root.transform.Find("westBorder").GetComponent<Image>().sprite = menu.Art(border);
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
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            AssetDatabase.SaveAssets();
            return new Result { count = cache.Count };
        }

        /// <summary>从批准的模型管理源稿导入透明控件，通过预制体显式依赖加入现有战斗图集。</summary>
        [RevAutomationAction("game.pvp.library-art", Environment = "edit", Keys = new string[0], Description = "导入模型管理切片并更新 PvpMenu")]
        public static object LibraryArt(RevAutomationRequest request)
        {
            const string prefab = "Assets/GameRes/UI/Panel/Pvp/Menu/PvpAgentSettingsPanel.prefab";
            string source = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../../美术/6.3astra生成素材/矢量作图/围棋Agent多模型/方案评审_棋院模型管理/03_PNG素材"));
            var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(source, "*.png", SearchOption.AllDirectories))
            {
                sources.Add("Model_" + Path.GetFileNameWithoutExtension(file), file);
            }
            string selection = Path.GetFullPath(Path.Combine(source, "../../方案评审_默认模型与局内切换/03_PNG素材"));
            foreach (string file in Directory.GetFiles(selection, "*.png"))
            {
                sources.Add("Model_" + Path.GetFileNameWithoutExtension(file), file);
            }
            var cache = new Dictionary<string, Sprite>();
            AttachLibraryArt(prefab, sources, cache, false);
            AttachLibraryArt("Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab", sources, cache, true);
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            AssetDatabase.SaveAssets();
            return new Result { count = sources.Count };
        }

        /// <summary>联机聊天沿用棋局图集和隐藏引用，避免运行时重复加载。</summary>
        [RevAutomationAction("game.pvp.chat-art", Environment = "edit", Keys = new string[0], Description = "导入联机聊天与模型按钮")]
        public static object ChatArt(RevAutomationRequest request)
        {
            string source = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../../美术/6.3astra生成素材/矢量作图/08_九路围棋局内/03_PNG素材/联机聊天"));
            var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(source, "*.png"))
            {
                string key = Path.GetFileNameWithoutExtension(file);
                sources.Add("Model_" + key, file);
            }
            AttachLibraryArt("Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab", sources, new Dictionary<string, Sprite>(), true);
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            AssetDatabase.SaveAssets();
            return new Result { count = sources.Count };
        }

        /// <summary>晨岚结算切片只挂到对局预制体，分数与目差由真实对局填入。</summary>
        [RevAutomationAction("game.pvp.result-art", Environment = "edit", Keys = new string[0], Description = "导入九路围棋结算面板与按钮状态")]
        public static object ResultArt(RevAutomationRequest request)
        {
            string source = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../../美术/6.3astra生成素材/矢量作图/08_九路围棋局内/05_晨岚结算/03_PNG素材"));
            var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(source, "*.png"))
            {
                string key = Path.GetFileNameWithoutExtension(file).Replace("黑方胜", "Black").Replace("白方胜", "White").Replace("和棋", "Draw");
                sources.Add("Model_MatchResult_" + key, file);
            }
            AttachLibraryArt("Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab", sources, new Dictionary<string, Sprite>(), true);
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            AssetDatabase.SaveAssets();
            return new Result { count = sources.Count };
        }

        /// <summary>棋盘只引入局内抽屉、分席和共享徽标，模型库保留局外切片。</summary>
        private static void AttachLibraryArt(string prefab, SortedDictionary<string, string> sources,
            Dictionary<string, Sprite> cache, bool battle)
        {
            var root = PrefabUtility.LoadPrefabContents(prefab);
            try
            {
                var holder = root.transform.Find("libraryArt");
                if (holder == null)
                {
                    holder = new GameObject("libraryArt", typeof(RectTransform)).transform;
                    holder.SetParent(root.transform, false);
                }
                holder.gameObject.SetActive(false);
                var recipe = new Menu(root.transform, new Dictionary<string, string>(sources), cache);
                foreach (var entry in sources)
                {
                    string name = entry.Key.Substring(6);
                    bool shared = name == "whale" || name == "home" || name == "bridge" || name == "flower" || name == "sun";
                    if (!shared && battle != (name.StartsWith("Match", StringComparison.Ordinal) || name == "Seat"))
                    {
                        continue;
                    }
                    var node = holder.Find(name);
                    if (node == null)
                    {
                        node = new GameObject(name, typeof(RectTransform), typeof(Image)).transform;
                        node.SetParent(holder, false);
                    }
                    string path = Folder + "/West_" + entry.Key + ".png";
                    var existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    var image = node.GetComponent<Image>();
                    image.raycastTarget = false;
                    image.sprite = existing != null && System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), File.ReadAllBytes(entry.Value))
                        ? existing : recipe.Art(entry.Key);
                }
                if (PrefabUtility.SaveAsPrefabAsset(root, prefab) == null)
                {
                    throw new InvalidOperationException(prefab);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>记录实际导入数量。</summary>
        [Serializable] private sealed class Result
        {
            /// <summary>跨面板去重后的图片数量。</summary>
            public int count;
        }

        /// <summary>只持有当前预制体，坐标均取自 1920×1080 设计稿左上角。</summary>
        private sealed class Menu
        {
            /// <summary>当前面板。</summary>
            private readonly Transform root;
            /// <summary>已批准的图片来源。</summary>
            private readonly Dictionary<string, string> sources;
            /// <summary>同一轮制作只导入一次。</summary>
            private readonly Dictionary<string, Sprite> cache;

            /// <summary>按面板隔离装配过程。</summary>
            public Menu(Transform root, Dictionary<string, string> sources, Dictionary<string, Sprite> cache)
            {
                this.root = root;
                this.sources = sources;
                this.cache = cache;
            }

            /// <summary>原始切片不重复压缩，最终由图集统一决定平台格式。</summary>
            internal Sprite Art(string key)
            {
                if (cache.TryGetValue(key, out var sprite))
                {
                    return sprite;
                }
                string path = Folder + "/West_" + key + ".png";
                File.Copy(sources[key], path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = importer.isReadable = false;
                importer.alphaIsTransparency = true;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteGenerateFallbackPhysicsShape = false;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path);
                cache.Add(key, sprite);
                return sprite;
            }

            /// <summary>固定设计框内部使用中心锚点，以免图标随父控件拉伸。</summary>
            private static void Place(Transform node, float x, float y, float w, float h)
            {
                var rect = (RectTransform)node;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
                rect.sizeDelta = new Vector2(w, h);
                rect.anchoredPosition = new Vector2(x, -y);
            }

            /// <summary>已有节点沿用原身份，新增装饰不接管输入。</summary>
            private static T Get<T>(Transform parent, string key) where T : Graphic
            {
                // 嵌套路径缺少末级节点时，直接在实际输入框下创建，避免把路径当作节点名。
                int split = key.LastIndexOf('/');
                if (split >= 0)
                {
                    parent = parent.Find(key.Substring(0, split));
                    key = key.Substring(split + 1);
                }
                Transform node = parent.Find(key);
                if (node == null)
                {
                    node = new GameObject(key, typeof(RectTransform)).transform;
                    node.SetParent(parent, false);
                }
                return node.GetComponent<T>() ?? node.gameObject.AddComponent<T>();
            }

            /// <summary>重置旧材质、九宫和颜色，避免旧外框再次着色。</summary>
            private Image Pic(Transform parent, string name, string key, float x, float y, float w, float h)
            {
                Image pic = Get<Image>(parent, name);
                Place(pic.transform, x, y, w, h);
                pic.overrideSprite = null;
                pic.sprite = Art(key);
                pic.material = null;
                pic.type = Image.Type.Simple;
                pic.preserveAspect = false;
                pic.enabled = true;
                pic.raycastTarget = pic.GetComponent<Selectable>() != null;
                pic.color = Color.white;
                return pic;
            }

            /// <summary>保留业务文字与本地化能力，较长的网络状态允许缩小。</summary>
            private Text Label(string name, float x, float y, float w, float h, int size, Color color, string value = null, bool left = false)
            {
                var label = Get<Text>(root, name);
                Place(label.transform, x - 960, y - 540, w, h);
                label.font = root.Find("heading").GetComponent<Text>().font;
                label.fontStyle = FontStyle.Normal;
                label.fontSize = label.resizeTextMaxSize = size;
                label.resizeTextMinSize = 18;
                label.resizeTextForBestFit = true;
                label.alignment = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                label.color = color;
                label.raycastTarget = false;
                if (value != null)
                {
                    label.text = value;
                }
                foreach (var fx in label.GetComponents<Shadow>())
                {
                    fx.enabled = false;
                }
                return label;
            }

            /// <summary>按钮图标和文字分层，保留原有点击节点。</summary>
            private void ButtonRow(string name, int x, int y, int w, string skin, string icon, string text, Color color, int size = 32)
            {
                var face = Pic(root, name, "Button_" + skin + "_" + w, x - 960, y - 540, w, 96);
                Pic(face.transform,"westIcon","Icon_" + icon,57-w/2, -3,62,62);
                Label(name+"/label",982,537,w-86,78,size,color,text);
            }

            /// <summary>输入文本区避开左侧图标，原输入限制和密码类型保持不变。</summary>
            private void Field(string name, int x, int y, int w, string icon)
            {
                var field = Pic(root,name,"Field_"+w,x-960,y-540,w,98);
                Pic(field.transform,"westIcon",icon=="whale" ? "Decor_Whale" : "Icon_"+icon,49-w/2,-3,icon=="whale"?89:66,66);
                Label(name+"/text",1010,536,w-146,70,32,Ink,null,true);
            }

            /// <summary>配置状态切片，使运行时切换后仍使用本稿。</summary>
            private void State(string name, string key)
            {
                var obj = new SerializedObject(root.GetComponent("Pvp" + (root.name.Contains("Lan") ? "Lan" : "Server") + "Panel"));
                obj.FindProperty(name).objectReferenceValue = Art(key);
                obj.ApplyModifiedPropertiesWithoutUndo();
            }

            /// <summary>延用原图名称，保留已有背景的 GUID。</summary>
            internal static string Background(string page)
            {
                return "BG_" + (page == "Entry" ? "Castle" : page == "Lan" ? "Valley" : page == "AgentSettings" ? "Library" : "Observatory");
            }

            /// <summary>模型设置继续使用书阁原框，其余页面各自引用对应景色的透明边框。</summary>
            internal static string Border(string page)
            {
                return page == "AgentSettings" ? "Decor_Border" : "Decor_Border_" + page;
            }

            /// <summary>背景按安全区覆盖，操作区和边框沿设计框等比缩放。</summary>
            public void Build(string page)
            {
                bool entry = page=="Entry", lan=page=="Lan", agent=page=="AgentSettings";
                var bg = Pic(root,"screenBackground",Background(page),0,0,1920,1080);
                bg.transform.SetAsFirstSibling();
                var plate = Pic(root,"background",lan?"Decor_Post":"Panel_1176x756",0,lan?72:-10,lan?828:1176,lan?188:756);
                plate.enabled = !entry;
                plate.transform.SetSiblingIndex(1);
                if (lan)
                {
                    Pic(root,"westPanel","Panel_1176x756",0,-10,1176,756).transform.SetSiblingIndex(1);
                }
                var trim=root.Find(entry?"titleTrim":agent?"agentTrim":"networkTrim");
                foreach (Transform node in trim)
                {
                    node.gameObject.SetActive(false);
                }
                Place(trim,0,0,1920,1080);
                Pic(trim,"westHeading","Heading_"+(entry?"Menu":agent?"Agent":lan?"LAN":"Server"),0,-469,1080,142).gameObject.SetActive(true);
                root.Find("heading").GetComponent<Text>().enabled=false;
                Pic(root,"westBorder",Border(page),0,0,1920,1080).transform.SetAsLastSibling();
                if (entry)
                {
                    Label("subtitle",960,160,920,58,30,Soft);
                    string[] keys={"server","lan","computer","local"};
                    string[] art={"Server","LAN","Bot","Local"};
                    string[] titles={"连接自定义服务器","局域网联机","本地人机","本地双人"};
                    string[] desc={"在线匹配","同一 Wi-Fi","离线练习","同一设备轮流下"};
                    for(int i=0;i<4;i++)
                    {
                        var image=Pic(root,keys[i],"Mode_"+art[i],0,284+162*i-540,1040,150);
                        var label=Label(keys[i]+"/label",975,536,516,132,41,i==0?Cream:Ink,titles[i]+"\n<size=27><color="+(i==0?"#D5F3DD":"#527871")+">"+desc[i]+"</color></size>",true);
                        label.supportRichText=true;
                        var button=image.GetComponent<Button>();
                        button.transition=Selectable.Transition.SpriteSwap;
                        button.spriteState=new SpriteState{pressedSprite=Art("Mode_"+art[i]+"_Press")};
                    }
                    ButtonRow("back",460,973,210,"vanilla","back","返回",Ink);
                    ButtonRow("tutorialReplay",726,973,278,"vanilla","tutorial","围棋教学",Ink);
                    ButtonRow("agentSettings",1038,973,302,"vanilla","agent","Agent 设置",Ink);
                    ButtonRow("duelReplays",1391,973,358,"vanilla","replay","决斗对局回放",Ink,31);
                    return;
                }
                ButtonRow("back",agent?466:516,980,agent?216:248,"vanilla","back","返回",Ink);
                if (agent)
                {
                    Label("disclosure",960,257,1070,110,29,Ink);
                    Pic(root,"westRule","Decor_Rule",0,-202,946,55);
                    Label("keyLabel",960,397,964,61,32,Ink,null,true);
                    Field("key",960,483,972,"key");
                    Label("modelLabel",960,585,964,61,32,Ink,null,true);
                    Field("model",960,670,972,"whale");
                    Label("state",960,789,790,87,29,Ink);
                    Pic(root,"westActive","Icon_check",-428,249,47,47).gameObject.SetActive(false);
                    ButtonRow("enable",826,980,456,"green","shield","保存并授权云端调用",Cream);
                    ButtonRow("disable",1320,980,484,"danger","trash","关闭云端并清除 Key",new Color32(150,63,48,255));
                }
                else if (lan)
                {
                    Label("westName",961,233,960,55,32,Ink,"棋友昵称",true);
                    Field("nickname",730,321,506,"user");
                    ButtonRow("search",1228,321,438,"green","search","搜索同网设备",Cream,34);
                    var row=Pic(root,"presence","Base_Invite",0,-97,968,94);
                    Pic(row.transform,"westIcon","Icon_mail",-428,-4,61,61);
                    Pic(row.transform,"westSwitch","Switch_off",403,-4,94,53);
                    Label("presence/label",917,536,664,62,32,Ink,"允许空闲时接收邀请",true);
                    State("presenceOn","Switch_on");
                    State("presenceOff","Switch_off");
                    State("peerReady","Peer_Ready");
                    State("peerBusy","Peer_Busy");
                    Label("state",960,785,997,101,28,Ink,"搜索同网设备，或开启空闲接收邀请\n若 Windows 弹出防火墙提示，请允许专用网络。");
                    Place(root.Find("scroll"),0,174,968,242);
                    var item=root.Find("scroll/viewport/content/item");
                    item.GetComponent<Image>().sprite=Art("Peer_Ready");
                    item.GetComponent<Image>().type=Image.Type.Simple;
                    item.GetComponent<Image>().color=Color.white;
                    ((RectTransform)item).sizeDelta=new Vector2(0,112);
                    string path="scroll/viewport/content/item/";
                    Label(path+"name",902,519,620,48,31,Ink,null,true);
                    Label(path+"detail",902,560,620,40,24,Soft,null,true);
                    Label(path+"action",1317,537,193,59,28,Cream);
                }
                else
                {
                    Label("nameLabel",583,265,208,68,34,Ink,"棋友昵称",true);
                    Label("endpointLabel",583,393,208,68,34,Ink,"服务器地址",true);
                    Field("nickname",1053,269,768,"user");
                    Field("endpoint",1053,397,768,"host");
                    var address=root.Find("endpoint").GetComponent<InputField>();
                    if (address.placeholder != null && address.placeholder.name == "endpoint/westHint")
                    {
                        UnityEngine.Object.DestroyImmediate(address.placeholder.gameObject);
                    }
                    var hint=Label("endpoint/westHint",1010,536,622,70,32,Soft,"域名或 IP 和端口",true);
                    address.placeholder=hint;
                    address.transition=Selectable.Transition.SpriteSwap;
                    address.spriteState=new SpriteState{selectedSprite=Art("Field_768_active")};
                    Label("westMode",583,521,208,68,34,Ink,"对局模式",true);
                    var mode=Pic(root,"mode","Base_Mode",93,-15,768,98);
                    Pic(mode.transform,"westBoard","Icon_board",-335,-4,64,64);
                    Pic(mode.transform,"westSwap","Icon_swap",328,-3,56,56);
                    Label("mode/label",1012,536,624,74,32,Ink,"新手场 · 二次确认落子",true);
                    Pic(root,"westRule","Decor_Rule",0,92,929,54);
                    Label("state",960,710,1030,73,35,Ink,"连接服务器，与在线棋友相遇");
                    Label("duration",960,771,1050,58,28,Soft,"填入房主提供的域名或 IP 和端口，连接成功后再匹配");
                    ButtonRow("connect",895,980,442,"green","link","连接 / 重连",Cream,35);
                    ButtonRow("match",1330,980,366,"disabled","lock","开始匹配",Soft,34);
                    Pic(root.Find("match"),"westReady","Icon_matchOn",-126,-3,62,62).gameObject.SetActive(false);
                    State("matchReady","Button_green_366");
                    State("matchLocked","Button_disabled_366");
                }
            }
        }
    }
}
