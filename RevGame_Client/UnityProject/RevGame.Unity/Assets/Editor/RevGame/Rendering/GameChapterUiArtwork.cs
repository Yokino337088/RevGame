using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevGame.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>在原工程装配选关与奖励资源。保留原预制体 GUID，章节背景图只用于编辑期生成预览。</summary>
    internal static class GameChapterUiArtwork
    {
        /// <summary>选关页现有预制体，制作时只更新这份资产。</summary>
        private const string LevelPrefabPath = GameResourceBuild.ChapterSelectPrefab;
        /// <summary>独立于通用漩涡背景的选关 Shader。</summary>
        private const string ShaderPath = GameResourceBuild.ChapterSelectShader;
        /// <summary>选关页序列化持有的材质，随同一分包交付。</summary>
        internal const string MaterialPath = GameResourceBuild.ChapterSelectMaterial;
        /// <summary>三张奖励卡所在的现有预制体。</summary>
        private const string RewardPrefabPath = "Assets/GameRes/UI/Panel/RewardPanel.prefab";
        /// <summary>透明原图以单张图片交付，导入后切出四类奖励。</summary>
        private const string RewardIconPath = "Assets/GameRes/Art/UI/ChapterReward/ChapterRewardIcons.png";
        /// <summary>领取对勾复用项目已经使用的原图。</summary>
        private const string ClaimedIconPath = "Assets/GameRes/Art/UI/BattleHud/JadeHudCheck.png";
        /// <summary>六章低分辨率预览共用一张源图，运行时无需加载对应战斗背景。</summary>
        private const string PreviewPath = "Assets/GameRes/Art/UI/ChapterSelect/ChapterPreviews.png";
        /// <summary>单个预览的像素宽度。以卡片可见区域的比例裁切章画。</summary>
        private const int PreviewWidth = 400;
        /// <summary>单个预览的像素高度，原画只在制作时读取。</summary>
        private const int PreviewHeight = 146;
        /// <summary>按章节顺序读取已经交付的场景原画，预览图色彩与真实地图一致。</summary>
        private static readonly string[] ChapterArt =
        {
            "SceneBackdrop_0fc7e394", "Chapter02_Village", "Chapter03_Lake",
            "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Temple"
        };
        /// <summary>徽章顺序由 RewardKind 固定，材质与界面按照相同顺序读取。</summary>
        private static readonly string[] RewardSpriteNames = { "TeamBoost", "DuplicateCard", "NewPiece", "EyeStone" };

        /// <summary>在线编辑器中执行本次的导入、预制体保存和局部图集配方，输出真实资产路径。</summary>
        public static object Prepare()
        {
            PreparePortalMaterial();
            CreatePreviews();
            ImportRewardSprites();
            SavePrefab(LevelPrefabPath, root =>
            {
                if (!ApplyLevel(root))
                {
                    throw new InvalidOperationException("无法读取六章预览或选关材质");
                }
            });
            SavePrefab(RewardPrefabPath, root =>
            {
                if (!ApplyReward(root.GetComponent<RewardPanel>()))
                {
                    throw new InvalidOperationException("奖励图标尚未完成导入");
                }
            });
            GameResourceBuild.ConfigureChapterUiAssets();
            AssetDatabase.SaveAssets();
            return new Dictionary<string, object>
            {
                ["selectedPrefab"] = LevelPrefabPath, ["chapterArt"] = PreviewPath,
                ["rewardPrefab"] = RewardPrefabPath, ["rewards"] = RewardIconPath,
                ["backdrop"] = GameResourceBuild.ChapterSelectBackdrop, ["motionMask"] = GameResourceBuild.ChapterSelectMotionMask,
                ["material"] = MaterialPath, ["shader"] = ShaderPath
            };
        }

        /// <summary>核对传送门的 Shader 和两张全幅贴图，再修复材质引用，保留已调好的颜色和强度。</summary>
        private static void PreparePortalMaterial()
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            Texture2D backdrop = AssetDatabase.LoadAssetAtPath<Texture2D>(GameResourceBuild.ChapterSelectBackdrop);
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(GameResourceBuild.ChapterSelectMotionMask);
            if (shader == null || backdrop == null || mask == null)
            {
                throw new InvalidOperationException("选关传送门的 Shader、原画或遮罩尚未导入");
            }
            if (ShaderUtil.ShaderHasError(shader))
            {
                string errors = string.Join("；", ShaderUtil.GetShaderMessages(shader)
                    .Select(message => $"{message.line} 行 {message.message}"));
                throw new InvalidOperationException("选关背景编译失败：" + errors);
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            if (material.shader != shader || material.GetTexture("_BackdropTex") != backdrop || material.GetTexture("_MotionMask") != mask)
            {
                material.shader = shader;
                material.SetTexture("_BackdropTex", backdrop);
                material.SetTexture("_MotionMask", mask);
                EditorUtility.SetDirty(material);
            }
        }

        /// <summary>从工作预制体加载并保存指定资源，失败时释放编辑实例。</summary>
        private static void SavePrefab(string path, Action<GameObject> style)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                style(root);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new IOException("无法保存预制体：" + path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>将当前原画裁成六张宽图并写入一张预览图。重复执行保留资产身份。</summary>
        private static void CreatePreviews()
        {
            // 先校验全部原画，再写单张输出，避免中途缺图造成不完整的预览表。
            var originals = ChapterArt.Select(name => AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/GameRes/ChapterBackground/" + name + ".png")).ToArray();
            if (originals.Any(value => value == null))
            {
                throw new InvalidOperationException("六章预览缺少场景原画");
            }
            const string folder = "Assets/GameRes/Art/UI/ChapterSelect";
            if (!AssetDatabase.IsValidFolder(folder))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/Art/UI", "ChapterSelect");
            }
            WritePreviews(originals);

            var slices = new SpriteMetaData[ChapterArt.Length];
            for (int i = 0; i < slices.Length; i++)
            {
                slices[i] = Slice("Chapter" + (i + 1), new Rect(i % 3 * PreviewWidth, (1 - i / 3) * PreviewHeight,
                    PreviewWidth, PreviewHeight));
            }
            ImportSlices(PreviewPath, slices);
        }

        /// <summary>按宽幅画框等比裁切章画上部的地标。归还临时渲染目标和颜色空间状态。</summary>
        private static void WritePreviews(IReadOnlyList<Texture2D> originals)
        {
            var sheet = new Texture2D(PreviewWidth * 3, PreviewHeight * 2, TextureFormat.RGBA32, false);
            RenderTexture preview = RenderTexture.GetTemporary(PreviewWidth, PreviewHeight, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            bool previousSrgbWrite = GL.sRGBWrite;
            try
            {
                for (int i = 0; i < originals.Count; i++)
                {
                    Texture2D art = originals[i];
                    float ratio = ((float)art.width / art.height) / ((float)PreviewWidth / PreviewHeight);
                    var scale = new Vector2(Mathf.Min(1f, 1f / ratio), Mathf.Min(1f, ratio));
                    var offset = new Vector2((1f - scale.x) * .5f, (1f - scale.y) * .91f);
                    GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                    Graphics.Blit(art, preview, scale, offset);
                    RenderTexture.active = preview;
                    sheet.ReadPixels(new Rect(0, 0, PreviewWidth, PreviewHeight),
                        i % 3 * PreviewWidth, (1 - i / 3) * PreviewHeight, false);
                }
                sheet.Apply(false);
                byte[] bytes = sheet.EncodeToPNG();
                if (!File.Exists(PreviewPath) || !bytes.SequenceEqual(File.ReadAllBytes(PreviewPath)))
                {
                    File.WriteAllBytes(PreviewPath, bytes);
                }
            }
            finally
            {
                GL.sRGBWrite = previousSrgbWrite;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(preview);
                UnityEngine.Object.DestroyImmediate(sheet);
            }
            AssetDatabase.ImportAsset(PreviewPath, ImportAssetOptions.ForceSynchronousImport);
        }

        /// <summary>把透明徽章原图按实际留白切成四块。图片坐标从左上起，Sprite 需要左下原点。</summary>
        private static void ImportRewardSprites()
        {
            var importer = AssetImporter.GetAtPath(RewardIconPath) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("缺少奖励徽章原图");
            }
            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            // 1254 像素原图的每块区域含透明边缘，换同布局的原图时按相对位置缩放。
            var bounds = new[]
            {
                Rect.MinMaxRect(75, 60, 601, 585), Rect.MinMaxRect(686, 69, 1187, 573),
                Rect.MinMaxRect(71, 659, 580, 1145), Rect.MinMaxRect(622, 648, 1209, 1190)
            };
            var slices = new SpriteMetaData[bounds.Length];
            for (int i = 0; i < bounds.Length; i++)
            {
                Rect box = bounds[i];
                slices[i] = Slice(RewardSpriteNames[i], new Rect(box.x * width / 1254f, (1254f - box.yMax) * height / 1254f,
                    box.width * width / 1254f, box.height * height / 1254f));
            }
            ImportSlices(RewardIconPath, slices);
        }

        /// <summary>定义一块以中心为轴、边界完整的 UI Sprite。</summary>
        private static SpriteMetaData Slice(string name, Rect rect)
        {
            return new SpriteMetaData { name = name, rect = rect, alignment = (int)SpriteAlignment.Center, pivot = Vector2.one * .5f };
        }

        /// <summary>经正式导入器保存切片和纹理预算。奖励图标缩为 1024 像素整图，章画保留预览尺寸。</summary>
        private static void ImportSlices(string path, SpriteMetaData[] slices)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = path == RewardIconPath ? 1024 : 2048;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
#pragma warning disable 618
            // 项目使用 Unity 2022 的切片入口，保留 Unity 为同名切片写出的身份。
            importer.spritesheet = slices;
#pragma warning restore 618
            importer.SaveAndReimport();
        }

        /// <summary>装配选关页的传送门和六章卡片，将全幅背景放在按钮下方且禁用射线拦截。</summary>
        internal static bool ApplyLevel(GameObject root)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            var images = AssetDatabase.LoadAllAssetsAtPath(PreviewPath).OfType<Sprite>()
                .ToDictionary(sprite => sprite.name, StringComparer.Ordinal);
            if (material == null || images.Count != ChapterArt.Length || root.transform.Find("screenBackground") == null)
            {
                return false;
            }
            Image background = root.transform.Find("screenBackground").GetComponent<Image>();
            background.sprite = null;
            background.overrideSprite = null;
            background.color = Color.white;
            background.raycastTarget = false;
            background.material = material;
            GameMobileLayout.StretchToParent(background.rectTransform);
            Transform oldPlate = root.transform.Find("contentPlate");
            if (oldPlate != null)
            {
                UnityEngine.Object.DestroyImmediate(oldPlate.gameObject);
            }

            Text title = root.transform.Find("title").GetComponent<Text>();
            title.gameObject.SetActive(true);
            title.text = "选择章节";
            Title(title, new Color32(255, 229, 167, 255), 64);
            title.verticalOverflow = VerticalWrapMode.Overflow;
            Place(title.rectTransform, new Vector2(0f, 421f), new Vector2(1200f, 119f));
            Text hint = root.transform.Find("hint").GetComponent<Text>();
            Title(hint, new Color32(221, 228, 243, 255), 24);
            Place(hint.rectTransform, new Vector2(0f, -352f), new Vector2(1370f, 66f));
            Place((RectTransform)root.transform.Find("btnHome"), new Vector2(0f, -448f), new Vector2(270f, 68f));
            for (int i = 0; i < ChapterArt.Length; i++)
            {
                Transform card = root.transform.Find("chapter" + (i + 1));
                StyleCard(card, images["Chapter" + (i + 1)], i);
            }
            return true;
        }

        /// <summary>在原按钮上叠放细边框、小幅章画及两行文字。图像自身不接管点击。</summary>
        private static void StyleCard(Transform card, Sprite art, int index)
        {
            Place((RectTransform)card, new Vector2((index % 3 - 1) * 446f, 147f - index / 3 * 254f), new Vector2(418f, 228f));
            Image rim = card.GetComponent<Image>();
            rim.sprite = null;
            rim.overrideSprite = null;
            rim.material = null;
            rim.type = Image.Type.Simple;
            rim.color = new Color32(112, 129, 156, 255);

            Image face = Picture(card, "cardFace");
            face.color = new Color32(22, 32, 53, 255);
            face.transform.SetAsFirstSibling();
            Stretch(face.rectTransform, .005f, .009f, .995f, .991f);
            Image terrain = Picture(card, "chapterPreview");
            terrain.sprite = art;
            terrain.type = Image.Type.Simple;
            terrain.preserveAspect = false;
            Stretch(terrain.rectTransform, .015f, .365f, .985f, .973f);
            terrain.transform.SetSiblingIndex(1);

            Text title = card.Find("label").GetComponent<Text>();
            Title(title, new Color32(246, 231, 196, 255), 30);
            Stretch(title.rectTransform, .05f, .175f, .95f, .348f);
            Text status = card.Find("chapterStatus")?.GetComponent<Text>();
            if (status == null)
            {
                status = UnityEngine.Object.Instantiate(title, card, false);
                status.name = "chapterStatus";
            }
            Title(status, new Color32(189, 205, 227, 255), 23);
            Stretch(status.rectTransform, .05f, .045f, .95f, .177f);
        }

        /// <summary>创建或复用卡片内不接收输入的绘制层。</summary>
        private static Image Picture(Transform parent, string name)
        {
            var image = parent.Find(name)?.GetComponent<Image>();
            if (image == null)
            {
                var node = new GameObject(name, typeof(RectTransform), typeof(Image)) { layer = parent.gameObject.layer };
                image = node.GetComponent<Image>();
                image.rectTransform.SetParent(parent, false);
            }
            image.raycastTarget = false;
            return image;
        }

        /// <summary>套用面板的高对比文字和自适应字号，清除旧底板使用的粗描边。</summary>
        private static void Title(Text text, Color color, int size)
        {
            foreach (Shadow shadow in text.GetComponents<Shadow>())
            {
                UnityEngine.Object.DestroyImmediate(shadow);
            }
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.fontSize = size;
            text.fontStyle = FontStyle.Normal;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = size - 6;
            text.resizeTextMaxSize = size;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
        }

        /// <summary>把固定设计像素的节点放到画布中央坐标系。</summary>
        private static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        /// <summary>使用父卡片比例缩放边框、章画和文字区。</summary>
        private static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>将星箔袋与旧版回退图标一起装配到原奖励预制体。</summary>
        internal static bool ApplyReward(RewardPanel panel)
        {
            var icons = AssetDatabase.LoadAllAssetsAtPath(RewardIconPath).OfType<Sprite>()
                .ToDictionary(sprite => sprite.name, StringComparer.Ordinal);
            Sprite claimed = AssetDatabase.LoadAssetAtPath<Sprite>(ClaimedIconPath);
            if (RewardSpriteNames.Any(name => !icons.ContainsKey(name)) || claimed == null)
            {
                return false;
            }
            using var data = new SerializedObject(panel);
            SerializedProperty values = data.FindProperty("rewardIcons");
            values.arraySize = RewardSpriteNames.Length;
            for (int i = 0; i < RewardSpriteNames.Length; i++)
            {
                values.GetArrayElementAtIndex(i).objectReferenceValue = icons[RewardSpriteNames[i]];
            }
            data.FindProperty("claimedIcon").objectReferenceValue = claimed;
            GameRewardFoilBuild.Bind(data);
            data.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }
    }
}
