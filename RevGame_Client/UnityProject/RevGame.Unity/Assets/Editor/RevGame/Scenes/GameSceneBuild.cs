using System;
using System.Linq;
using RevGame.Bootstrap;
using RevGame.UI;
using RevGame.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>
    /// 场景拆分的幂等装配工具，由Unity MCP调用。使用AssetDatabase/PrefabUtility/EditorSceneManager保存资源，
    /// 保留现有StartScene与GameScene的GUID，不通过文本重写YAML或复制一份背景图片。
    /// 编辑器入口只存在于Assets/Editor，不进入手机运行时代码。
    /// </summary>
    public static class GameSceneBuild
    {
        /// <summary>加载面板的正式预制体位置，局部换图和完整场景装配共用。</summary>
        private const string LoadingPanelPath = "Assets/GameRes/UI/Panel/Loading/LoadingPanel.prefab";
        /// <summary>过场正式美术目录，保存进度条源图和晴川整图。</summary>
        private const string LoadingArtPath = "Assets/GameRes/Art/UI/Loading/";
        /// <summary>过场整图采样所用的共享材质路径，使用原画 UV 渲染动效。</summary>
        private const string LoadingPortalMaterialPath = "Assets/GameRes/Material/UI/LoadingPortal.mat";
        /// <summary>独立过场虹彩材质。共享奇术材质仍供其他页面复用原来的像素风格。</summary>
        private const string LoadingRainbowMaterialPath = "Assets/GameRes/Material/Background/LoadingRainbowBackdrop.mat";
        /// <summary>预制体内保存晴川原画的独立背景图层名。</summary>
        private const string PortalBackgroundName = "portalBackground";
        /// <summary>进度条在 1920×1080 设计画布上的宽度。</summary>
        private const float LoadingTrackWidth = 920f;

        /// <summary>依次制作加载面板、图集晚绑定组件与两个场景，编辑态执行。</summary>
        public static string Apply()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("请退出Play再装配场景");
            }
            BuildLoadingPanel();
            int imageCount = BindAtlasImages();
            Scene game = EditorSceneManager.OpenScene("Assets/Scenes/GameScene.unity", OpenSceneMode.Single);
            // 清除先前验收遗留的空容器/框架运行时宿主；框架自己在Play时创建，不应序列化进正式场景。
            foreach (GameObject root in game.GetRootGameObjects())
            {
                if (root.name == "池化动画验收" || root.name == "[RevObjectPool]" || root.name == "[RevResAutoUnloader]")
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
            BoardView board = game.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<BoardView>(true)).Single();
            board.gameObject.SetActive(false);
            EditorSceneManager.SaveScene(game);

            Scene start = EditorSceneManager.OpenScene("Assets/Scenes/StartScene.unity", OpenSceneMode.Additive);
            // StartScene只放入口、相机、光源和局外表现；每次按类型查找，重复执行不会多出第二套宿主。
            Camera camera = start.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Camera>(true)).FirstOrDefault();

            if (camera == null)
            {
                var go = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                SceneManager.MoveGameObjectToScene(go, start);
                camera = go.GetComponent<Camera>();
            }
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.transform.position = new Vector3(0f, 0f, -10f);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.10f, 0.10f);
            GetOrCreate<GameBootstrap>(start, "GameBootstrap");
            GamePresentation presentation = GetOrCreate<GamePresentation>(start, "GamePresentation");

            if (presentation.GetComponent<GameAudio>() == null)
            {
                presentation.gameObject.AddComponent<GameAudio>();
            }
            var fields = new SerializedObject(presentation);
            fields.FindProperty("boardRoot").objectReferenceValue = null;
            fields.FindProperty("boardCamera").objectReferenceValue = camera;
            fields.FindProperty("backgroundRenderer").objectReferenceValue = null;
            fields.ApplyModifiedPropertiesWithoutUndo();
            Light light = GetOrCreate<Light>(start, "Main Light");
            light.type = LightType.Directional;
            EditorSceneManager.SaveScene(start);
            EditorSceneManager.CloseScene(game, true);
            SceneManager.SetActiveScene(start);
            // 重建主线两个场景时，保留无尽、联机和视觉小说各自登记的发布场景。
            const string startPath = "Assets/Scenes/StartScene.unity";
            const string gamePath = "Assets/Scenes/GameScene.unity";
            const string galPath = "Assets/Scenes/GalScene.unity";
            var buildScenes = EditorBuildSettings.scenes
                .Where(scene => scene.path != startPath && scene.path != gamePath).ToList();
            buildScenes.Insert(0, new EditorBuildSettingsScene(startPath, true));
            buildScenes.Insert(1, new EditorBuildSettingsScene(gamePath, true));

            int galIndex = buildScenes.FindIndex(scene => scene.path == galPath);
            if (galIndex < 0)
            {
                buildScenes.Add(new EditorBuildSettingsScene(galPath, true));
            }
            else if (!buildScenes[galIndex].enabled)
            {
                buildScenes[galIndex] = new EditorBuildSettingsScene(galPath, true);
            }
            EditorBuildSettings.scenes = buildScenes.ToArray();
            AssetDatabase.SaveAssets();
            return "StartScene/GameScene已拆分，启动场景在Build Settings第0位；加载面板已保存；" + imageCount + "个Image已接图集晚绑定刷新";
        }
        private static T GetOrCreate<T>(Scene scene, string name) where T : Component
        {
            T found = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).FirstOrDefault();

            if (found != null)
            {
                return found;
            }
            var root = new GameObject(name);
            SceneManager.MoveGameObjectToScene(root, scene);
            return root.AddComponent<T>();
        }
        /// <summary>完整制作独立加载面板，使用雨后晴川背景。</summary>
        private static void BuildLoadingPanel()
        {
            const string folder = "Assets/GameRes/UI/Panel/Loading";

            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel", "Loading");
            }
            GameObject home = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameRes/UI/Panel/HomePanel.prefab");
            Font font = home.GetComponentInChildren<Text>(true).font;
            Material backdrop = GetLoadingRainbowMaterial();

            if (backdrop == null || font == null)
            {
                throw new InvalidOperationException("加载面板缺少现有星雾材质或字体");
            }
            var root = new GameObject("LoadingPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(LoadingPanel));
            try
            {
                Stretch((RectTransform)root.transform);
                Image background = NewImage(root.transform, "screenBackground", Color.white);
                Stretch(background.rectTransform);
                background.material = backdrop;
                background.raycastTarget = true; // 真正盖住全屏点击，不受安全区内缩影响。
                background.gameObject.AddComponent<ArcaneImageCoordinates>();
                NewText(root.transform, "brand", "围 棋 史 莱 姆", font, 28, new Vector2(0f, 120f), new Vector2(900f, 70f));
                NewText(root.transform, "message", "正在唤醒营地…", font, 38, new Vector2(0f, 10f), new Vector2(1400f, 100f));
                Image track = NewImage(root.transform, "progress", new Color(0.025f, 0.08f, 0.08f, 0.85f));
                Position(track.rectTransform, new Vector2(0f, -100f), new Vector2(760f, 16f));
                Image fill = NewImage(track.transform, "fill", new Color(0.64f, 0.93f, 0.73f, 1f));
                Stretch(fill.rectTransform);
                Slider slider = track.gameObject.AddComponent<Slider>();
                slider.fillRect = fill.rectTransform;
                slider.minValue = 0f;
                slider.maxValue = 1f;
                slider.interactable = false;
                slider.transition = Selectable.Transition.None;
                NewText(root.transform, "percent", "0%", font, 24, new Vector2(0f, -145f), new Vector2(160f, 50f));
                Image button = NewImage(root.transform, "btnReturn", new Color(0.13f, 0.28f, 0.25f, 1f));
                Position(button.rectTransform, new Vector2(0f, -240f), new Vector2(290f, 68f));
                button.raycastTarget = true;
                button.gameObject.AddComponent<Button>().targetGraphic = button;
                NewText(button.transform, "label", "返回大厅", font, 28, Vector2.zero, new Vector2(290f, 68f));
                ConfigureLoadingProgress(root.transform);
                ConfigureLoadingBackdrop(root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, LoadingPanelPath);
                AssetImporter.GetAtPath(folder).SetAssetBundleNameAndVariant("ui_loading", string.Empty);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        /// <summary>局部写回加载背景，统一重建晴川图层和进度槽。</summary>
        public static string UpdateLoadingBackdrop()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(LoadingPanelPath);
            try
            {
                ConfigureLoadingProgress(root.transform);
                ConfigureLoadingBackdrop(root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, LoadingPanelPath, out bool saved);
                if (!saved)
                {
                    throw new InvalidOperationException("加载背景保存失败：" + LoadingPanelPath);
                }
                AssetDatabase.SaveAssets();
                return "加载背景已写回，雨后晴川与溪流进度条，平台 " + EditorUserBuildSettings.activeBuildTarget;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>读取过场虹彩材质，缺失时从正式虹彩模板复制一次，关闭按固定格子取样。</summary>
        public static Material GetLoadingRainbowMaterial()
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(LoadingRainbowMaterialPath);
            if (material == null)
            {
                Material source = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameRes/Material/Background/ArcaneBackdrop.mat");
                if (source == null)
                {
                    throw new InvalidOperationException("缺少过场虹彩的原始材质");
                }
                material = new Material(source) { name = "LoadingRainbowBackdrop" };
                material.SetFloat("_PixelFilter", 0f);
                AssetDatabase.CreateAsset(material, LoadingRainbowMaterialPath);
            }
            else if (material.GetFloat("_PixelFilter") != 0f)
            {
                material.SetFloat("_PixelFilter", 0f);
                EditorUtility.SetDirty(material);
            }
            return material;
        }

        /// <summary>晴川原画拦截全屏点击，旧虹彩节点仅供回退。</summary>
        private static void ConfigureLoadingBackdrop(Transform root)
        {
            string path = LoadingArtPath + "LoadingPortalBackdrop.png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Material material = AssetDatabase.LoadAssetAtPath<Material>(LoadingPortalMaterialPath);
            LoadingPanel panel = root.GetComponent<LoadingPanel>();
            Transform rainbow = root.Find("screenBackground");
            if (importer == null || material == null || panel == null || rainbow == null)
            {
                throw new InvalidOperationException("加载背景缺少独立原画、共享动效材质或现有漩涡与面板");
            }
            rainbow.GetComponent<Image>().material = GetLoadingRainbowMaterial();
            ConfigureLoadingBackdropImporter(importer, false);
            foreach (string layer in GameResourceBuild.LoadingLayers)
            {
                string source = LoadingArtPath + "Kamchatka" + layer + ".png";
                ConfigureLoadingBackdropImporter((TextureImporter)AssetImporter.GetAtPath(source), layer == "Title");
            }

            // 平台导入会重新装载材质。等所有层导入完毕再统一绑定，避免首次装配丢失最早的雾层。
            material = AssetDatabase.LoadAssetAtPath<Material>(LoadingPortalMaterialPath);
            foreach (string layer in GameResourceBuild.LoadingLayers)
            {
                string source = LoadingArtPath + "Kamchatka" + layer + ".png";
                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(source);
                if (texture == null || (layer != "Title" && !material.HasProperty("_" + layer)))
                {
                    throw new InvalidOperationException("晴川图层或材质属性缺失：" + source);
                }
                if (layer == "Title")
                {
                    Transform title = root.Find("sunriseTitle");
                    if (title == null)
                    {
                        title = new GameObject("sunriseTitle", typeof(RectTransform), typeof(RawImage)).transform;
                        title.SetParent(root, false);
                    }
                    RawImage logo = title.GetComponent<RawImage>();
                    logo.texture = texture;
                    logo.raycastTarget = false;
                    Position(logo.rectTransform, new Vector2(0f, 402f), new Vector2(540f, 184f));
                    root.Find("brand").gameObject.SetActive(false);
                }
                else
                {
                    material.SetTexture("_" + layer, texture);
                }
            }
            material.SetVector("_Effects", Vector4.one);
            EditorUtility.SetDirty(material);
            Texture2D artwork = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (artwork == null)
            {
                throw new InvalidOperationException("无法读取加载背景整图：" + path);
            }

            // 新旧图层都保留全屏锚点。新图的 UV 由 GameMobileLayout 根据视口等比裁切。
            Transform existing = root.Find(PortalBackgroundName);
            RawImage portal;
            if (existing == null)
            {
                var node = new GameObject(PortalBackgroundName, typeof(RectTransform), typeof(RawImage));
                node.transform.SetParent(root, false);
                portal = node.GetComponent<RawImage>();
            }
            else
            {
                portal = existing.GetComponent<RawImage>();
                if (portal == null)
                {
                    throw new InvalidOperationException("晴川背景节点缺少 RawImage");
                }
            }
            Stretch(portal.rectTransform);
            portal.transform.SetAsFirstSibling();
            portal.texture = artwork;
            portal.material = material;
            portal.color = Color.white;
            portal.uvRect = new Rect(0f, 0f, 1f, 1f);
            portal.raycastTarget = true;
            var options = new SerializedObject(panel);
            SerializedProperty selection = options.FindProperty("usePortalBackdrop");
            selection.boolValue = true;
            options.ApplyModifiedPropertiesWithoutUndo();
            portal.gameObject.SetActive(true);
            rainbow.gameObject.SetActive(false);
        }

        /// <summary>背景使用原图数值做 Shader 混合，标题走标准 UI 的 sRGB 采样。保留遮罩透明度。</summary>
        private static void ConfigureLoadingBackdropImporter(TextureImporter importer, bool title)
        {
            string before = EditorJsonUtility.ToJson(importer);
            importer.textureType = TextureImporterType.Default;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = title;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.sRGBTexture = title;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.assetBundleName = "ui_loading";
            foreach (string platform in new[] { "Standalone", "Android", "WebGL" })
            {
                importer.ClearPlatformTextureSettings(platform);
            }
            if (EditorJsonUtility.ToJson(importer) != before)
            {
                importer.SaveAndReimport();
            }
        }

        /// <summary>只更新现有加载面板的进度条和百分比位置，保存原预制体并归还临时编辑实例。</summary>
        public static string UpdateLoadingProgress()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(LoadingPanelPath);
            try
            {
                ConfigureLoadingProgress(root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, LoadingPanelPath, out bool saved);
                if (!saved)
                {
                    throw new InvalidOperationException("加载面板保存失败：" + LoadingPanelPath);
                }
                return "加载进度条已写回，底槽按原画比例显示，填充横向裁切";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>按进度条原稿装配底槽、填充和棋子，保留 Slider 对填充图的横向裁切。</summary>
        private static void ConfigureLoadingProgress(Transform root)
        {
            Sprite trackSprite = AssetDatabase.LoadAssetAtPath<Sprite>(LoadingArtPath + "LoadingProgressTrack.png");
            Sprite fillSprite = AssetDatabase.LoadAssetAtPath<Sprite>(LoadingArtPath + "LoadingProgressFill.png");
            Sprite stoneSprite = AssetDatabase.LoadAssetAtPath<Sprite>(LoadingArtPath + "LoadingProgressStone.png");
            Image track = root.Find("progress")?.GetComponent<Image>();
            Image fill = root.Find("progress/fill")?.GetComponent<Image>();
            RectTransform percent = root.Find("percent") as RectTransform;
            Slider slider = track != null ? track.GetComponent<Slider>() : null;
            if (trackSprite == null || fillSprite == null || stoneSprite == null || slider == null || fill == null || percent == null)
            {
                throw new InvalidOperationException("加载面板缺少进度条 Sprite、Slider 或百分比节点");
            }
            if (fillSprite.rect.width > trackSprite.rect.width || fillSprite.rect.height > trackSprite.rect.height)
            {
                throw new InvalidOperationException("加载进度条填充原画应完全位于底槽尺寸内");
            }

            // 槽口中心在画稿 (960,913)，左右各留 80 像素给岸草。
            Vector2 trackSize = new Vector2(LoadingTrackWidth, 126f);
            Position(track.rectTransform, new Vector2(0f, -373f), trackSize);
            track.sprite = trackSprite;
            track.color = Color.white;
            track.type = Image.Type.Simple;
            track.preserveAspect = true;
            track.useSpriteMesh = false;
            track.raycastTarget = false;
            track.rectTransform.sizeDelta = trackSize;

            // Filled 模式让 Slider 更新 fillAmount 时保持整张图的排版矩形。
            fill.sprite = fillSprite;
            fill.color = Color.white;
            fill.type = Image.Type.Filled;
            fill.preserveAspect = true;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 0f;
            fill.raycastTarget = false;
            Stretch(fill.rectTransform);
            fill.rectTransform.offsetMin = new Vector2(80f, 50f);
            fill.rectTransform.offsetMax = new Vector2(-80f, -50f);
            slider.fillRect = fill.rectTransform;
            slider.direction = Slider.Direction.LeftToRight;
            slider.SetValueWithoutNotify(0f);

            // 棋子覆盖在填充上方，以底槽左上角为锚点，由面板按当前显示进度更新。
            Image stone = track.transform.Find("stone")?.GetComponent<Image>() ?? NewImage(track.transform, "stone", Color.white);
            stone.sprite = stoneSprite;
            stone.raycastTarget = false;
            RectTransform cursor = stone.rectTransform;
            cursor.SetAsLastSibling();
            cursor.anchorMin = cursor.anchorMax = Vector2.up;
            cursor.pivot = new Vector2(.5f, .5f);
            cursor.sizeDelta = new Vector2(104f, 88f);
            cursor.anchoredPosition = new Vector2(80f, -63f);

            Text message = root.Find("message").GetComponent<Text>();
            message.fontSize = 33;
            message.color = new Color32(255, 248, 221, 255);
            message.alignment = TextAnchor.MiddleRight;
            Position(message.rectTransform, new Vector2(-674f, -440f), new Vector2(1400f, 86f));
            Text digits = percent.GetComponent<Text>();
            digits.fontSize = 35;
            digits.color = new Color32(255, 218, 118, 255);
            digits.alignment = TextAnchor.MiddleLeft;
            Position(percent, new Vector2(178f, -440f), new Vector2(160f, 60f));
            Transform accent = root.Find("sunriseStar");
            Image star = accent == null ? NewImage(root, "sunriseStar", digits.color) : accent.GetComponent<Image>();
            Position(star.rectTransform, new Vector2(52f, -440f), new Vector2(8f, 8f));
            star.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            star.rectTransform.localScale = Vector3.one;
            Position((RectTransform)root.Find("btnReturn"), new Vector2(0f, -258f), new Vector2(290f, 68f));
        }

        /// <summary>所有UI/事件通知的Image统一接入。保留原Sprite、字体、材质和布局，只加生命周期适配组件。</summary>
        private static int BindAtlasImages()
        {
            int count = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/GameRes/UI" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    foreach (Image image in root.GetComponentsInChildren<Image>(true))
                    {
                        if (image.GetComponent<AtlasImageBinding>() == null)
                        {
                            image.gameObject.AddComponent<AtlasImageBinding>();
                        }
                        count++;
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            return count;
        }
        private static Image NewImage(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
        private static Text NewText(Transform parent, string name, string value, Font font, int size, Vector2 position, Vector2 dimensions)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);
            Text text = go.GetComponent<Text>();
            text.font = font;
            text.text = value;
            text.fontSize = size;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(0.96f, 0.99f, 0.85f, 1f);
            text.raycastTarget = false;
            go.GetComponent<Shadow>().effectColor = new Color(0.01f, 0.04f, 0.03f, 0.9f);
            Position(text.rectTransform, position, dimensions);
            return text;
        }
        private static void Position(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
