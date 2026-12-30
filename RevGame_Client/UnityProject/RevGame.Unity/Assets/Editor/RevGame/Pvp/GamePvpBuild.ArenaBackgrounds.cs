using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>在编辑器保存两张背景的引用。正式运行时直接随决斗场景或围棋棋盘资源加载。</summary>
    public static partial class GamePvpBuild
    {
        /// <summary>围棋原画随棋盘材质入包，重建时使用同一个绢本纹理路径。</summary>
        private const string PvpLandscape = GameResourceBuild.PvpInkLandscape;
        // 决斗底图是画布第一层，之后的角色和按钮依照现有层级绘制。
        private const string DuelBackdropName = "SunlitTownBackdrop";
        // 围棋保留烟岚对弈与神殿过渡，不带入决斗光影。
        private const string ArenaShaderPath = "Assets/GameShader/Pvp/PvpArenaBackdrop.shader";
        /// <summary>仅由决斗场景及其运行时预制体使用的斜照着色器。</summary>
        private const string TerraceShader = "Assets/GameShader/Pvp/DuelTerrace.shader";
        /// <summary>分区图按左上原点烘焙，通道分别对应景深、瀑布与水晶、窗灯、树影。</summary>
        private const string TerraceZones = DuelArt + "DuelTerrace.png";

        /// <summary>只更新背景资产及其绑定，保留决斗场景中已有的角色、招式、HUD 和控件引用。</summary>
        public static string BuildArenaBackgrounds()
        {
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("请先退出 Play 再更新竞技场背景。");
            }

            Scene existing = SceneManager.GetSceneByPath(DuelScenePath);
            bool wasLoaded = existing.isLoaded;
            if (wasLoaded && existing.isDirty)
            {
                throw new InvalidOperationException("决斗场景有未保存改动，请先保存。");
            }

            // 围棋 Prefab 已引用此材质，保留 GUID 即可更新显示，无需重新保存棋盘。
            GetInkLandscapeMaterial();
            Scene prior = SceneManager.GetActiveScene();
            Scene duel = wasLoaded ? existing : EditorSceneManager.OpenScene(DuelScenePath, OpenSceneMode.Additive);
            try
            {
                Transform canvas = duel.GetRootGameObjects().Single(root => root.name == "Duel").transform;
                Transform backdrop = canvas.Find("ArenaFighters/" + DuelBackdropName) ??
                    throw new InvalidOperationException("决斗场景缺少背景节点。");
                ImportDuelSprites();
                ApplyDuelBackdrop(backdrop.GetComponent<Image>());
                if (!EditorSceneManager.SaveScene(duel))
                {
                    throw new InvalidOperationException("决斗场景背景保存失败。");
                }
                DuelDelivery.SavePresentation(duel);
            }
            finally
            {
                SceneManager.SetActiveScene(prior);
                if (!wasLoaded)
                {
                    EditorSceneManager.CloseScene(duel, true);
                }
            }

            AssetDatabase.SaveAssets();
            return "已保存决斗晴天小镇擂台，并更新围棋的烟岚对弈背景绑定。";
        }

        /// <summary>重建场景和替换序列帧时复用同一张原画、同一材质 GUID。背景不参与触控。</summary>
        private static void ApplyDuelBackdrop(Image image)
        {
            image.gameObject.name = DuelBackdropName;
            // 编辑器中也按飞瀑广场的站立线预览，运行时由镜头适配实际视口。
            image.rectTransform.pivot = new Vector2(.5f, RevGame.View.DuelCameraRig.FloorRatio);
            image.rectTransform.sizeDelta = new Vector2(2667, 1330);
            image.sprite = LoadArcadeSprite("SunlitTownArena");
            image.color = Color.white;
            image.material = BindTerraceMaterial();
            image.raycastTarget = false;
        }

        /// <summary>把四通道遮罩作为线性数据引入原材质。树影只占透明通道，任何预乘或颜色校正都会破坏城镇分区。</summary>
        private static Material BindTerraceMaterial()
        {
            var importer = AssetImporter.GetAtPath(TerraceZones) as TextureImporter ??
                throw new InvalidOperationException("缺少飞瀑广场分区图");
            if (importer.textureType != TextureImporterType.Default || importer.sRGBTexture || importer.alphaIsTransparency ||
                importer.mipmapEnabled || importer.maxTextureSize != 4096 || importer.npotScale != TextureImporterNPOTScale.None ||
                importer.wrapMode != TextureWrapMode.Clamp || importer.filterMode != FilterMode.Bilinear ||
                importer.textureCompression != TextureImporterCompression.Uncompressed || importer.alphaSource != TextureImporterAlphaSource.FromInput)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaIsTransparency = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.mipmapEnabled = false;
                importer.maxTextureSize = 4096;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            Texture2D zones = AssetDatabase.LoadAssetAtPath<Texture2D>(TerraceZones);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(TerraceShader);
            if (zones == null || zones.width != 2500 || zones.height != 1000 || shader == null ||
                ShaderUtil.ShaderHasError(shader) || !shader.isSupported)
            {
                throw new InvalidOperationException("斜照分区图尺寸或着色器异常，请检查导入设置与编译信息");
            }
            // 分包标记由 GameResourceBuild.AssignOptionalBundles 统一写入，装配时只绑定材质。
            var material = AssetDatabase.LoadAssetAtPath<Material>(DuelMaterials + "/BoxingRingBackdrop.mat") ??
                throw new InvalidOperationException("晴天擂台的光效材质未导入");
            if (material.shader != shader)
            {
                // 去掉旧的围棋主题参数，只改序列化内容，不替换资产文件。
                var template = new Material(shader) { name = material.name };
                try
                {
                    EditorUtility.CopySerialized(template, material);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(template);
                }
            }
            if (material.GetTexture("_Zones") != zones)
            {
                material.SetTexture("_Zones", zones);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
            return material;
        }

        /// <summary>绑定烟岚对弈背景，保留 PvpTemple 的 GUID 和 AB 逻辑路径。</summary>
        private static Material GetInkLandscapeMaterial()
        {
            Texture art = AssetDatabase.LoadAssetAtPath<Texture2D>(PvpLandscape);
            if (art == null)
            {
                throw new InvalidOperationException("烟岚对弈原画缺失：" + PvpLandscape);
            }

            Material material = SaveArenaMaterial("Assets/GameRes/Material/Pvp/Board/PvpTemple.mat", 1, art);
            // 沿用无尽的共享神殿原图，禁止复制进围棋包。
            material.SetTexture("_TempleTex", ThemeTexture("Assets/GameRes/ChapterBackground/EndlessTemple.png"));
            return material;
        }

        // style 与 Shader 的 _Style 对应。迁移材质时清理旧 Shader 的属性，只保留新 Shader 使用的采样槽。
        private static Material SaveArenaMaterial(string path, int style, Texture art)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ArenaShaderPath) ??
                throw new InvalidOperationException("竞技场背景 Shader 未导入。");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                var replacement = new Material(shader) { name = material.name };
                try
                {
                    EditorUtility.CopySerialized(replacement, material);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(replacement);
                }
            }

            material.SetFloat("_Style", style);
            material.SetTexture("_MainTex", art);
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
