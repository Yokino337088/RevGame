// 声音设置的可重复制作用例：真实UGUI预制体使用项目素材，不在运行时拼控件。
// 所有临时GameObject先制作后保存再销毁；只改本次设置预制体和三个入口，不操作用户场景。
using System;
using System.Collections.Generic;
using System.IO;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;

namespace RevGame.Editor
{
    /// <summary>装配声音设置面板以及大厅、选关与章节战斗的通用设置入口。</summary>
    public static class GameAudioSettingsBuild
    {
        private const string Folder = "Assets/GameRes/UI/Panel/Settings";
        private static readonly Color Ink = new Color(.16f, .24f, .22f);
        /// <summary>只创建设置面板及入口，重复执行覆盖同一个预制体、保留已有GUID；图集/AB由项目资源工具配置。</summary>
        public static string Configure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("设置预制体制作需要编辑态");
            }
            // 用户已在Prefab编辑器选择新图片/调整布局后，不再用旧制作配方覆盖已有预制体。
            if (AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/AudioSettingsPanel.prefab") != null)
            {
                return "声音设置预制体已存在，保留用户图片与尺寸；需要调滑杆时执行slider-layout入口";
            }
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel", "Settings");
            }
            var root = new GameObject("AudioSettingsPanel", typeof(RectTransform), typeof(CanvasGroup), typeof(AudioSettingsPanel));
            try
            {
                ((RectTransform)root.transform).sizeDelta = new Vector2(1920, 1080);
                Image veil = Image("veil", root.transform, new Vector2(1920, 1080), Vector2.zero, null);
                GameAssetBuilder.Stretch(veil.rectTransform);
                veil.color = new Color(.03f, .07f, .08f, .55f);
                veil.raycastTarget = true;
                Image card = Image("card", root.transform, new Vector2(880, 490), Vector2.zero, Sprite("UI_Settlement_imgBK"));
                card.type = UnityEngine.UI.Image.Type.Sliced;
                card.raycastTarget = true;
                Label("title", card.transform, "声音设置", new Vector2(620, 75), new Vector2(0, 157), 40);
                Label("bgmLabel", card.transform, "背景音乐", new Vector2(190, 55), new Vector2(-270, 62), 30);
                Label("volumeText", card.transform, "60%", new Vector2(110, 55), new Vector2(282, 62), 32);
                Label("help", card.transform, "拖动立即生效，关闭后保存", new Vector2(650, 45), new Vector2(0, -160), 22);
                Image track = Image("sldBgm", card.transform, new Vector2(545, 46), new Vector2(0, 2), Sprite("UI_Game_imgMobilityBK"));
                track.color = new Color(.38f, .48f, .40f);
                track.raycastTarget = true;
                Slider slider = track.gameObject.AddComponent<Slider>();
                RectTransform fillArea = Rect("fillArea", track.transform, new Vector2(509, 46), Vector2.zero);
                Image("fill", fillArea, new Vector2(545, 46), Vector2.zero, Sprite("UI_Game_imgEnemyMobility"));
                RectTransform handleArea = Rect("handleArea", track.transform, new Vector2(509, 46), Vector2.zero);
                Image handle = Image("handle", handleArea, new Vector2(22, 60), Vector2.zero, Sprite("UI_Tavern_Handle"));
                handle.raycastTarget = true;
                slider.handleRect = handle.rectTransform;
                slider.targetGraphic = handle;
                slider.direction = Slider.Direction.LeftToRight;
                slider.minValue = 0;
                slider.maxValue = 1;
                slider.value = GameAudioSettings.DefaultVolume;
                ConfigureVolumeSlider(slider, false);
                RectTransform toggleRoot = Rect("tglMute", card.transform, new Vector2(255, 60), new Vector2(-172, -82));
                Toggle toggle = toggleRoot.gameObject.AddComponent<Toggle>();
                Image box = Image("box", toggleRoot, new Vector2(46, 46), new Vector2(-90, 0), Sprite("UI_Setting_Background"));
                box.raycastTarget = true;
                Image check = Image("check", box.transform, new Vector2(34, 34), Vector2.zero, Sprite("UI_Setting_Checkmark"));
                toggle.targetGraphic = box;
                toggle.graphic = check;
                Label("muteLabel", toggleRoot, "音乐静音", new Vector2(180, 50), new Vector2(40, 0), 26);
                Button("btnDefault", card.transform, "恢复默认", new Vector2(245, 68), new Vector2(170, -82));
                Button("btnClose", card.transform, "关闭", new Vector2(105, 58), new Vector2(328, 164));
                BuildDisplayModes(root.transform, card);
                ArrangeSoundRows(card.rectTransform);

                RevGame.UI.SettingsInk.BakePanel(root);
                JadeSpriteBuild.Assign(root);
                if (PrefabUtility.SaveAsPrefabAsset(root, Folder + "/AudioSettingsPanel.prefab") == null)
                {
                    throw new InvalidOperationException("声音设置预制体保存失败");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            AddEntry("HomePanel", false);
            AddEntry("LevelSelectPanel", false);
            AddEntry("BattleHudPanel", true);
            return "声音设置预制体、滑杆/静音/默认按钮、首页/选关/战斗入口已保存";
        }

        /// <summary>在原设置预制体追加音效行，保留底图、控件样式和已有资源身份。</summary>
        public static string AddSoundEffects()
        {
            string path = Folder + "/AudioSettingsPanel.prefab";
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
            {
                throw new InvalidOperationException("请在编辑态且未打开声音设置 Prefab Stage 时装配音效滑杆。");
            }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                ArrangeSoundRows((RectTransform)root.transform.Find("card"));
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("音效滑杆保存失败。");
                }
                return "声音设置已保存独立的背景音乐和游戏音效滑杆";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>复用音乐滑杆的美术和内部引用，在原卡面内为两路音量和底部操作留出空间。</summary>
        private static void ArrangeSoundRows(RectTransform card)
        {
            Slider sfx = SoundRowElement(card, "sldBgm", "sldSfx", 0f, -67f).GetComponent<Slider>();
            sfx.SetValueWithoutNotify(GameAudioSettings.DefaultSfxVolume);
            SoundRowElement(card, "bgmLabel", "sfxLabel", -270f, -20f).GetComponent<Text>().text = "游戏音效";
            SoundRowElement(card, "volumeText", "sfxVolumeText", 282f, -20f).GetComponent<Text>().text = "100%";
            ((RectTransform)card.Find("sldBgm")).anchoredPosition = new Vector2(0f, 37f);
            ((RectTransform)card.Find("bgmLabel")).anchoredPosition = new Vector2(-270f, 84f);
            ((RectTransform)card.Find("volumeText")).anchoredPosition = new Vector2(282f, 84f);
            ((RectTransform)card.Find("tglMute")).anchoredPosition = new Vector2(-211f, -142f);
            ((RectTransform)card.Find("btnDefault")).anchoredPosition = new Vector2(276f, -142f);
            Text help = card.Find("help").GetComponent<Text>();
            help.rectTransform.anchoredPosition = new Vector2(0f, -201f);
            help.text = "音量立即生效，关闭设置时保存";
        }

        /// <summary>首轮复制同用途控件，重复装配时只校正位置，保留节点和滑杆子级的引用。</summary>
        private static RectTransform SoundRowElement(RectTransform card, string source, string name, float x, float y)
        {
            var element = card.Find(name) as RectTransform;
            if (element == null)
            {
                element = (RectTransform)UnityEngine.Object.Instantiate(card.Find(source), card, false);
                element.name = name;
            }
            element.anchoredPosition = new Vector2(x, y);
            return element;
        }

        /// <summary>保留已调过的音量控件和预制体 GUID，只追加桌面显示模式栏。</summary>
        public static string AddDisplayModes()
        {
            string path = Folder + "/AudioSettingsPanel.prefab";
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
            {
                throw new InvalidOperationException("请在编辑态且未打开声音设置 Prefab Stage 时追加显示模式栏。");
            }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (root.transform.Find("displayModes") == null)
                {
                    var card = root.transform.Find("card")?.GetComponent<UnityEngine.UI.Image>();
                    if (card == null)
                    {
                        throw new InvalidOperationException("声音设置面板缺少现有底板。");
                    }
                    BuildDisplayModes(root.transform, card);
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                    {
                        throw new InvalidOperationException("显示模式栏保存失败。");
                    }
                }
                return "设置面板已包含窗口模式和无边框全屏按钮";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // 额外一栏复用当前设置底板和按钮样式，留在原音量卡片下方。
        private static void BuildDisplayModes(Transform root, UnityEngine.UI.Image audioCard)
        {
            const float Height = 104f;
            RectTransform card = audioCard.rectTransform;
            float y = card.anchoredPosition.y - card.sizeDelta.y * .5f - Height * .5f - 20f;
            UnityEngine.UI.Image row = Image("displayModes", root, new Vector2(card.sizeDelta.x, Height), new Vector2(card.anchoredPosition.x, y), audioCard.sprite);
            row.type = UnityEngine.UI.Image.Type.Sliced;
            row.color = audioCard.color;
            row.raycastTarget = true;
            Label("displayModeLabel", row.transform, "显示模式", new Vector2(190, 64), new Vector2(-279, 0), 28);
            UnityEngine.UI.Button window = Button("btnWindowed", row.transform, "窗口模式", new Vector2(212, 68), new Vector2(-24, 0));
            UnityEngine.UI.Button fullscreen = Button("btnFullscreen", row.transform, "无边框全屏", new Vector2(242, 68), new Vector2(220, 0));
            // 当前模式由面板置为不可重复点击，用暖金色标示已选项。
            ColorBlock colors = window.colors;
            colors.disabledColor = new Color(1f, .86f, .57f);
            window.colors = fullscreen.colors = colors;
            row.gameObject.SetActive(false);
        }
        /// <summary>只调整滑杆，优先修改用户正在编辑的同一Prefab Stage，避免额外加载旧副本覆盖未保存的图片选择。</summary>
        public static string AdjustSlider()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("滑杆布局调整只能在编辑态执行");
            }
            string path = Folder + "/AudioSettingsPanel.prefab";
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            bool current = stage != null && stage.assetPath == path;
            GameObject root = current ? stage.prefabContentsRoot : PrefabUtility.LoadPrefabContents(path);
            try
            {
                Slider slider = root.transform.Find("card/sldBgm").GetComponent<Slider>();
                if (slider == null)
                {
                    throw new InvalidOperationException("声音滑杆接线不完整");
                }
                ConfigureVolumeSlider(slider, current);
                EditorUtility.SetDirty(root);

                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("滑杆尺寸保存失败");
                }
                // 保持当前Prefab预览不关闭；同一Stage的最新图片、尺寸与磁盘保存内容一致。
                if (current)
                {
                    EditorSceneManager.MarkSceneDirty(stage.scene);
                }
                return "填充保留原图比例，裁切右边与手柄中心对齐";
            }
            finally
            {
                if (!current)
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        /// <summary>手柄和裁切右边共用行程，黄色原图固定在轨道左端。</summary>
        private static void ConfigureVolumeSlider(Slider slider, bool recordUndo)
        {
            var track = (RectTransform)slider.transform;
            var fillArea = (RectTransform)track.Find("fillArea");
            RectTransform handle = slider.handleRect;
            var handleArea = (RectTransform)handle.parent;
            var clip = (RectTransform)fillArea.Find("clip");
            var fill = (RectTransform)(clip == null ? fillArea.Find("fill") : clip.Find("fill"));

            if (clip == null)
            {
                clip = new GameObject("clip", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
                clip.SetParent(fillArea, false);
                if (recordUndo)
                {
                    Undo.RegisterCreatedObjectUndo(clip.gameObject, "添加声音滑杆裁切");
                    Undo.SetTransformParent(fill, clip, "绑定声音滑杆填充");
                }
                else
                {
                    fill.SetParent(clip, false);
                }
            }
            if (recordUndo)
            {
                Undo.RecordObjects(new UnityEngine.Object[] { slider, track, fillArea, handleArea, handle, clip, fill }, "调整声音设置滑杆");
            }

            const float width = 545f;
            const float height = 46f;
            const float inset = 18f;
            track.sizeDelta = new Vector2(width, height);
            fillArea.sizeDelta = handleArea.sizeDelta = new Vector2(width - 2f * inset, height);
            fillArea.anchoredPosition = handleArea.anchoredPosition = Vector2.zero;
            handle.sizeDelta = new Vector2(22f, 14f);
            handle.anchoredPosition = Vector2.zero;

            // Slider 驱动裁切锚点，额外的左端宽度只用来对齐整张图片的原始位置。
            clip.pivot = new Vector2(0f, .5f);
            clip.sizeDelta = new Vector2(inset, 0f);
            clip.anchoredPosition = new Vector2(-inset, 0f);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.up;
            fill.pivot = new Vector2(0f, .5f);
            fill.sizeDelta = new Vector2(width, 0f);
            fill.anchoredPosition = Vector2.zero;
            slider.fillRect = clip;
            float value = slider.value;
            slider.SetValueWithoutNotify(value < .5f ? 1f : 0f);
            slider.SetValueWithoutNotify(value);
        }
        /// <summary>战斗顶栏原返回按钮拆出右侧设置位，保证两个按钮不互相覆盖；大厅入口放右上角。</summary>
        private static void AddEntry(string name, bool battle)
        {
            string path = "Assets/GameRes/UI/Panel/" + name + ".prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform existing = root.transform.Find("btnSettings");

                if (existing == null)
                {
                    Button button = Button("btnSettings", root.transform, "设置", new Vector2(76f, 76f), Vector2.zero);
                    existing = button.transform;
                }
                var rect = (RectTransform)existing;
                GameAssetBuilder.Anchor(rect, Vector2.one);
                rect.anchoredPosition = new Vector2(battle ? -103 : -130, battle ? -72 : -80);

                if (battle)
                {
                    var home = (RectTransform)root.transform.Find("btnHome");
                    GameAssetBuilder.Anchor(home, Vector2.one);
                    home.anchoredPosition = new Vector2(-317, -72);
                    home.sizeDelta = new Vector2(270, 78);
                }
                ApplyEntrySkin(existing);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        /// <summary>局部刷新大厅、选关和准备／战斗共享顶栏的现有设置按钮，保留原有位置和点击绑定。</summary>
        public static string ApplyEntrySkins()
        {
            string[] names = { "HomePanel", "LevelSelectPanel", "BattleHudPanel" };
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            foreach (string name in names)
            {
                if (stage?.assetPath == "Assets/GameRes/UI/Panel/" + name + ".prefab")
                {
                    throw new InvalidOperationException("请先关闭正在编辑的设置入口预制体：" + name);
                }
            }

            int updated = 0;
            foreach (string name in names)
            {
                string path = "Assets/GameRes/UI/Panel/" + name + ".prefab";
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Transform entry = root.transform.Find("btnSettings");
                    if (entry == null)
                    {
                        throw new InvalidOperationException("找不到设置按钮：" + path);
                    }
                    if (ApplyEntrySkin(entry))
                    {
                        if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                        {
                            throw new InvalidOperationException("设置按钮保存失败：" + path);
                        }
                        updated++;
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return "已检查大厅、选关、章节战斗顶栏，更新预制体 " + updated + " 个";
        }

        /// <summary>使用现有绿色齿轮和等比例图标。返回外观是否发生变化，让调用方只保存实际改动。</summary>
        internal static bool ApplyEntrySkin(Transform entry)
        {
            var image = entry.GetComponent<Image>();
            if (entry.Find("LobbyInk") != null || (image.sprite != null && image.sprite.name == "Jade_Gear"))
            {
                return false;
            }
            Sprite gear = Sprite("UI_ChooseLevel_btnSetting");
            var size = new Vector2(76f, 76f);
            Transform label = entry.Find("label");
            if (image.sprite == gear && image.type == UnityEngine.UI.Image.Type.Simple && image.preserveAspect &&
                image.color == Color.white && image.rectTransform.sizeDelta == size &&
                (label == null || !label.gameObject.activeSelf))
            {
                return false;
            }
            image.sprite = gear;
            image.type = UnityEngine.UI.Image.Type.Simple;
            image.preserveAspect = true;
            image.color = Color.white;
            image.rectTransform.sizeDelta = size;
            if (label != null)
            {
                label.gameObject.SetActive(false);
            }
            return true;
        }

        /// <summary>临时 PlayerPrefs 键验证两路偏好、旧档兼容和恢复默认，不修改当前声音总线。</summary>
        public static string CheckPersistence()
        {
            string key = "RevGame.Tests.Audio." + Guid.NewGuid().ToString("N");
            try
            {
                PlayerPrefs.SetFloat(key, .42f);
                using var first = new GameAudioSettings(key, false);

                if (first.Volume != .42f || first.Muted || first.SfxVolume != GameAudioSettings.DefaultSfxVolume)
                {
                    throw new InvalidOperationException("旧音乐偏好未恢复，或缺失的音效字段未使用默认值");
                }
                first.SetSfxVolume(.35f);
                first.SetMuted(true);
                first.Save();
                using var restored = new GameAudioSettings(key, false);

                if (Mathf.Abs(restored.Volume - .42f) > .0001f || !restored.Muted || restored.SfxVolume != .35f)
                {
                    throw new InvalidOperationException("两路音量和音乐静音未独立保存");
                }
                restored.SetVolume(2);

                if (restored.Volume != 1)
                {
                    throw new InvalidOperationException("上界未截断");
                }
                restored.SetVolume(-1);

                if (restored.Volume != 0)
                {
                    throw new InvalidOperationException("下界未截断");
                }
                bool rejected = false;
                try
                {
                    restored.SetVolume(float.NaN);
                }
                catch (ArgumentOutOfRangeException) { rejected = true; }

                if (!rejected)
                {
                    throw new InvalidOperationException("NaN未拒绝");
                }
                restored.RestoreDefault();
                restored.Save();
                using var reset = new GameAudioSettings(key, false);

                if (reset.Volume != GameAudioSettings.DefaultVolume || reset.Muted || reset.SfxVolume != GameAudioSettings.DefaultSfxVolume)
                {
                    throw new InvalidOperationException("恢复默认未保存");
                }
                if (Mathf.Abs(GameAudioSettings.MusicBaseVolume * GameAudioSettings.DefaultVolume - .06f * 1.2f) > .000001f)
                {
                    throw new InvalidOperationException("默认BGM不是原音量120%");
                }
                return "旧档兼容、音乐与音效独立持久化、静音、上下界、NaN拒绝和恢复默认检查通过";
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.DeleteKey(key + ".Muted");
                PlayerPrefs.DeleteKey(key + ".Sfx");
                PlayerPrefs.Save();
            }
        }
        /// <summary>借真实 PC 包做离屏绘制，并通过临时配置验证滑杆和静音的回调。</summary>
        public static string Preview()
        {
            return CaptureSettings(false);
        }

        /// <summary>只绘制运行时设置布局，便于查看保存提示、复选框和底边之间的间距。</summary>
        public static string PreviewLayout()
        {
            return CaptureSettings(true);
        }

        /// <summary>共用真实 PC 包和隔离相机。只查看布局时跳过滑杆操作与保存检查。</summary>
        private static string CaptureSettings(bool layoutOnly)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || RevServices.Get<GameAudioSettings>() != null)
            {
                throw new InvalidOperationException("设置离屏验收需编辑态且不能占用已有设置服务");
            }
            foreach (AssetBundle existing in AssetBundle.GetAllLoadedAssetBundles())
            {
                throw new InvalidOperationException("已有AB被其它工具持有：" + existing.name);
            }
            string key = "RevGame.Tests.AudioPreview." + Guid.NewGuid().ToString("N");
            string output = "Temp/AudioSettingsChecks";
            System.IO.Directory.CreateDirectory(output);
            float oldBgm = RevSound.GetVolume(RevSoundKind.Bgm);
            float oldSfx = RevSound.GetVolume(RevSoundKind.Sfx);
            var bundles = new List<AssetBundle>();
            Scene scene = EditorSceneManager.NewPreviewScene();
            RenderTexture target = null;
            Texture2D readback = null;
            RenderTexture previous = RenderTexture.active;
            var settings = new GameAudioSettings(key, true);
            bool registered = false;
            var atlases = new Dictionary<string, SpriteAtlas>(StringComparer.Ordinal);
            var previewSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            Action<string, Action<SpriteAtlas>> atlasRequested = (tag, bind) =>
            {
                if (!atlases.TryGetValue(tag, out SpriteAtlas atlas))
                {
                    throw new InvalidOperationException("设置预览缺少图集：" + tag);
                }
                bind(atlas);
            };
            try
            {
                RevServices.Register<GameAudioSettings>(settings);
                registered = true;
                AssetBundle main = LoadBundle("PC", bundles);
                AssetBundleManifest manifest = main.LoadAsset<AssetBundleManifest>("AssetBundleManifest");

                if (manifest == null)
                {
                    throw new InvalidOperationException("PC AB主包缺失Manifest");
                }
                foreach (string dependency in manifest.GetAllDependencies("ui_settings"))
                {
                    AssetBundle loaded = LoadBundle(dependency, bundles);
                    foreach (SpriteAtlas atlas in loaded.LoadAllAssets<SpriteAtlas>())
                    {
                        atlases[atlas.tag] = atlas;
                    }
                }
                // 仅夹具提供已冷加载的图集；正式游戏仍使用GameSpriteAtlasService/RevResManager。
                SpriteAtlasManager.atlasRequested += atlasRequested;
                AssetBundle bundle = LoadBundle("ui_settings", bundles);
                GameObject prefab = bundle.LoadAsset<GameObject>("assets/gameres/ui/panel/settings/audiosettingspanel.prefab");

                if (prefab == null)
                {
                    throw new InvalidOperationException("真实AB设置预制体缺失");
                }
                var cameraObject = new GameObject("设置验收相机", typeof(Camera));
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                Camera camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 540;
                camera.transform.position = new Vector3(0, 0, -100);
                camera.nearClipPlane = 1;
                camera.farClipPlane = 500;
                camera.scene = scene;
                camera.backgroundColor = new Color(.1f, .2f, .18f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                target.Create();
                camera.targetTexture = target;
                readback = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
                var canvasObject = new GameObject("设置验收画布", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                SceneManager.MoveGameObjectToScene(canvasObject, scene);
                Canvas canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                ((RectTransform)canvas.transform).sizeDelta = new Vector2(1920, 1080);
                GameObject instance = UnityEngine.Object.Instantiate(prefab, canvas.transform, false);
                // 非Play编辑器不保证atlasRequested立即完成；隔离夹具显式借真实AB图集Sprite绘制布局。
                // 每个名字只克隆一次并在finally销毁。这只验证包中素材与UGUI排版，不冒充运行时首次自动绑定。
                // 页面初始图与切换状态共用克隆表，退出预览时由 finally 统一归还。
                Sprite ResolvePreviewSprite(string spriteName)
                {
                    if (!previewSprites.TryGetValue(spriteName, out Sprite sprite))
                    {
                        foreach (SpriteAtlas atlas in atlases.Values)
                        {
                            sprite = atlas.GetSprite(spriteName);

                            if (sprite != null)
                            {
                                break;
                            }
                        }

                        if (sprite == null || sprite.texture == null)
                        {
                            throw new InvalidOperationException("真实AB图集未包含设置素材：" + spriteName);
                        }
                        previewSprites.Add(spriteName, sprite);
                    }
                    return sprite;
                }
                instance.GetComponent<RevGame.UI.JadePalette>()?.BindPreview(ResolvePreviewSprite);
                foreach (Image image in instance.GetComponentsInChildren<Image>(true))
                {
                    if (image.sprite == null)
                    {
                        continue;
                    }
                    image.sprite = ResolvePreviewSprite(image.sprite.name);
                    image.SetAllDirty();
                }
                var panel = instance.GetComponent<AudioSettingsPanel>();

                if (panel == null)
                {
                    throw new InvalidOperationException("设置Panel组件未装配");
                }
                Slider slider = instance.GetComponentInChildren<Slider>(true);
                Toggle toggle = instance.GetComponentInChildren<Toggle>(true);
                Text volume = instance.transform.Find("card/volumeText").GetComponent<Text>();
                // 两种预览都经过运行时的换肤入口，避免导出仍显示旧背景的预制体原图。
                using var visual = new RevVisualSettings(null, RevVisualLevel.Medium);
                if (layoutOnly)
                {
                    // 在独立实例上绘制没有桌面选项的布局，避免改变后续桌面预览的控件层级。
                    var compact = UnityEngine.Object.Instantiate(instance, canvas.transform, false);
                    instance.SetActive(false);
                    var compactPanel = compact.GetComponent<AudioSettingsPanel>();
                    compactPanel.PreviewVisualSettings(visual, false, false, false);
                    Canvas.ForceUpdateCanvases();
                    Capture(camera, target, readback, output + "/Compact.png");
                    compactPanel.PreviewVisualSettings(visual, true, false, false);
                    Canvas.ForceUpdateCanvases();
                    Capture(camera, target, readback, output + "/CompactVisual.png");
                    compact.SetActive(false);
                    instance.SetActive(true);
                }
                panel.PreviewVisualSettings(visual, false);
                Canvas.ForceUpdateCanvases();
                if (layoutOnly)
                {
                    string path = output + "/General.png";
                    Capture(camera, target, readback, path);
                    // 兼容旧入口读取的文件名，两条路径均提供新版通用页。
                    System.IO.File.Copy(path, output + "/ChapterReplayLayout.png", true);
                    panel.PreviewVisualSettings(visual, true);
                    Canvas.ForceUpdateCanvases();
                    Capture(camera, target, readback, output + "/Visual.png");
                    visual.Set(new RevVisualOptions(RevVisualLevel.High, RevVisualLevel.Low, RevVisualMute.Flash | RevVisualMute.Shake));
                    panel.PreviewVisualSettings(visual, true);
                    Canvas.ForceUpdateCanvases();
                    Capture(camera, target, readback, output + "/Custom.png");
                    return Path.GetFullPath(path);
                }

                if (slider == null || slider.handleRect == null || slider.fillRect == null || toggle.graphic == null)
                {
                    throw new InvalidOperationException("滑杆/静音预制体接线不完整");
                }
                // 编辑态不启动RevUI管理器；夹具将真实控件事件转入同一组属性回调，验证业务处理与总线结果。
                slider.onValueChanged.AddListener(v => RevUIWidgetEvents.Invoke(panel, "sldBgm", RevUIWidgetEventKind.SliderChanged, v));
                toggle.onValueChanged.AddListener(v => RevUIWidgetEvents.Invoke(panel, "tglMute", RevUIWidgetEventKind.ToggleChanged, v));
                CheckSliderDrag(slider, settings, volume, camera, target, readback, output, canvasObject.GetComponent<GraphicRaycaster>());
                toggle.isOn = true;

                if (!settings.Muted || RevSound.GetVolume(RevSoundKind.Bgm) != 0 || RevSound.GetVolume(RevSoundKind.Sfx) != settings.SfxVolume)
                {
                    throw new InvalidOperationException("静音未生效或误伤音效分类");
                }
                Capture(camera, target, readback, output + "/Muted.png");
                RevUIWidgetEvents.Invoke(panel, "btnDefault", RevUIWidgetEventKind.Click);

                if (settings.Volume != GameAudioSettings.DefaultVolume || settings.Muted)
                {
                    throw new InvalidOperationException("恢复默认按钮回调失败");
                }
                slider.SetValueWithoutNotify(settings.Volume);
                toggle.SetIsOnWithoutNotify(settings.Muted);
                volume.text = "60%";
                Capture(camera, target, readback, output + "/Default.png");
                settings.Save();
                var restored = new GameAudioSettings(key, false);

                if (restored.Volume != .6f || restored.Muted)
                {
                    throw new InvalidOperationException("真实控件操作后的持久化失败");
                }
                foreach (Image image in instance.GetComponentsInChildren<Image>(true))
                {
                    if (image.sprite != null && image.mainTexture == null)
                    {
                        throw new InvalidOperationException("设置UI图集未绑定：" + image.name);
                    }
                }
                return "真实PC AB设置UI已绘制；滑杆42%、静音仅BGM、恢复默认60%、保存重建通过；" + Path.GetFullPath(output);
            }
            finally
            {
                RenderTexture.active = previous;
                SpriteAtlasManager.atlasRequested -= atlasRequested;
                EditorSceneManager.ClosePreviewScene(scene);
                foreach (Sprite sprite in previewSprites.Values)
                {
                    UnityEngine.Object.DestroyImmediate(sprite);
                }
                if (readback != null)
                {
                    UnityEngine.Object.DestroyImmediate(readback);
                }
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }
                if (registered)
                {
                    RevServices.Unregister<GameAudioSettings>();
                }
                settings.Dispose();
                RevSound.SetVolume(RevSoundKind.Bgm, oldBgm);
                RevSound.SetVolume(RevSoundKind.Sfx, oldSfx);
                for (int i = bundles.Count - 1; i >= 0; i--)
                {
                    bundles[i].Unload(true);
                }
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.DeleteKey(key + ".Muted");
                PlayerPrefs.DeleteKey(key + ".Sfx");
                PlayerPrefs.Save();
            }
        }

        /// <summary>用真实 UGUI 拖动事件扫过两端和中间，验证共用行程、固定原画与即时声音。</summary>
        private static void CheckSliderDrag(Slider slider, GameAudioSettings settings, Text volume, Camera camera,
            RenderTexture target, Texture2D readback, string output, GraphicRaycaster raycaster)
        {
            RectTransform clip = slider.fillRect;
            var track = (RectTransform)slider.transform;
            var travel = (RectTransform)slider.handleRect.parent;
            var picture = (RectTransform)clip.Find("fill");
            if (clip.GetComponent<RectMask2D>() == null || picture == null)
            {
                throw new InvalidOperationException("滑杆填充缺少固定原画或裁切组件");
            }
            var pointer = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                pointerPressRaycast = new RaycastResult { module = raycaster }
            };
            slider.OnInitializePotentialDrag(pointer);
            foreach (float progress in new[] { 0f, .01f, .12f, .42f, .83f, 1f, .42f })
            {
                Vector3 world = travel.TransformPoint(new Vector3(Mathf.Lerp(travel.rect.xMin, travel.rect.xMax, progress), 0f));
                pointer.position = camera.WorldToScreenPoint(world);
                slider.OnDrag(pointer);
                Canvas.ForceUpdateCanvases();
                float edge = track.InverseTransformPoint(clip.TransformPoint(new Vector3(clip.rect.xMax, 0f))).x;
                float imageLeft = track.InverseTransformPoint(picture.TransformPoint(new Vector3(picture.rect.xMin, 0f))).x;
                float handle = track.InverseTransformPoint(slider.handleRect.position).x;
                if (Mathf.Abs(settings.Volume - progress) > .001f || Mathf.Abs(RevSound.GetVolume(RevSoundKind.Bgm) - progress) > .001f
                    || Mathf.Abs(edge - handle) > .01f || Mathf.Abs(imageLeft - track.rect.xMin) > .01f || picture.rect.width != track.rect.width)
                {
                    throw new InvalidOperationException("滑杆拖动、填充裁切或即时音量错误：" + progress);
                }
                int percent = Mathf.RoundToInt(progress * 100f);
                volume.text = percent + "%";
                Capture(camera, target, readback, output + "/Volume" + percent.ToString("D2") + ".png");
            }
        }
        private static AssetBundle LoadBundle(string name, List<AssetBundle> owned)
        {
            AssetBundle bundle = AssetBundle.LoadFromFile("Assets/StreamingAssets/PC/" + name);

            if (bundle == null)
            {
                throw new InvalidOperationException("设置AB加载失败：" + name);
            }
            owned.Add(bundle);
            return bundle;
        }
        private static void Capture(Camera camera, RenderTexture target, Texture2D readback, string file)
        {
            Canvas.ForceUpdateCanvases();
            camera.Render();
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            readback.Apply(false, false);
            File.WriteAllBytes(file, readback.EncodeToPNG());
        }
        private static Sprite Sprite(string name)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/GameRes/Art/UI/" + name + ".png");

            if (sprite == null)
            {
                throw new InvalidOperationException("设置素材缺失：" + name);
            }
            return sprite;
        }
        private static RectTransform Rect(string name, Transform parent, Vector2 size, Vector2 position)
        {
            return (RectTransform)GameAssetBuilder.Rect(name, parent, size, position).transform;
        }
        private static Image Image(string name, Transform parent, Vector2 size, Vector2 position, Sprite sprite)
        {
            Image image = Rect(name, parent, size, position).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }
        private static Text Label(string name, Transform parent, string value, Vector2 size, Vector2 position, int fontSize)
        {
            Text text = GameAssetBuilder.Label(name, parent, value, size, position, fontSize);
            text.color = Ink;
            return text;
        }
        private static Button Button(string name, Transform parent, string value, Vector2 size, Vector2 position)
        {
            Button button = GameAssetBuilder.MakeButton(name, parent, value, size, position);
            button.image.raycastTarget = true;
            return button;
        }
    }
}
