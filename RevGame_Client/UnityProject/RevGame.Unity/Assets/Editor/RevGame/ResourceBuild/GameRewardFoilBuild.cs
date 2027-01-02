using System;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>把审批后的星箔稿交给第一章共用面板。图片保留整张 UV，重复导入不重建原有 GUID。</summary>
    public static class GameRewardFoilBuild
    {
        /// <summary>共用 UI 目录从父层继承分包。</summary>
        internal const string Root = "Assets/GameRes/UI/Panel/RewardFoil/";
        /// <summary>只有章末奖励消费此材质和着色器。</summary>
        internal const string Bundle = "ui_chapters_shared";
        /// <summary>袋面和图标的混合程序。</summary>
        internal const string ShaderPath = "Assets/GameShader/UI/RewardFoilSurface.shader";
        /// <summary>材质模板不在播放时写入。</summary>
        internal const string MaterialPath = "Assets/GameRes/Material/UI/RewardFoil.mat";
        /// <summary>原按钮绑定与根节点保留在这份预制体上。</summary>
        private const string PrefabPath = "Assets/GameRes/UI/Panel/RewardPanel.prefab";

        /// <summary>原工程的局部制作入口。制作阶段运行，云端打包读取检入的资产，无需重绘。</summary>
        [RevAutomationAction("game.resources.reward-foil", Environment = "edit", Keys = new string[0],
            Description = "装配远征奖励袋与专属材质并核对导入和资源映射")]
        public static object Prepare(RevAutomationRequest request)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null || ShaderUtil.ShaderHasError(shader) || !shader.isSupported)
            {
                throw new InvalidOperationException("奖励袋 Shader 不可用：" + ShaderPath);
            }
            if (!AssetDatabase.IsValidFolder(Root.TrimEnd('/')))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel", "RewardFoil");
            }
            Import("RewardVista", 1920, 1080);
            Import("RewardWrap", 1296, 1408);
            Import("RewardTrim", 1024, 752);
            Texture2D crests = Import("RewardCrests", 1600, 1600);
            var template = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (template == null)
            {
                template = new Material(shader);
                AssetDatabase.CreateAsset(template, MaterialPath);
            }
            template.shader = shader;
            template.SetTexture("_Crests", crests);
            EditorUtility.SetDirty(template);
            GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(ShaderPath), Bundle);
            GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(MaterialPath), Bundle);
            using (var session = new PrefabUtility.EditPrefabContentsScope(PrefabPath))
            {
                using var panel = new SerializedObject(session.prefabContentsRoot.GetComponent("RewardPanel"));
                Bind(panel);
                panel.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            string report = GameResourceBuild.ValidateAndGenerate(EditorUserBuildSettings.activeBuildTarget, false);
            return new RevAutomationActions.RevAutomationText("星箔封赏 · 4 张整图、6 种包装、22 枚图标。" + report);
        }

        /// <summary>沿用美术目录中的原图。只有背景启用不透明块压缩，文字、透明折痕和图标保持完整分辨率。</summary>
        private static Texture2D Import(string name, int width, int height)
        {
            string path = Root + name + ".png";
            string source = Path.GetFullPath("../../美术/6.3astra生成素材/矢量作图/03_PNG素材/远征章末奖励_星箔封赏_v1/" + name + ".png");
            File.Copy(source, path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            bool backdrop = name == "RewardVista";
            importer.textureType = TextureImporterType.Default;
            importer.spriteImportMode = SpriteImportMode.None;
            importer.sRGBTexture = true;
            importer.alphaSource = backdrop ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = !backdrop;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = backdrop ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
            if (backdrop)
            {
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Standalone", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.BC7 });
                importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.ETC2_RGB4 });
            }
            importer.SaveAndReimport();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null || texture.width != width || texture.height != height)
            {
                throw new InvalidOperationException("奖励画布尺寸不匹配：" + path);
            }
            return texture;
        }

        /// <summary>局部重装与旧版面板再生成共用此引用表，运行时通过预制体依赖直接得到完整资源。</summary>
        public static void Bind(SerializedObject panel)
        {
            panel.FindProperty("rewardVista").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "RewardVista.png");
            panel.FindProperty("rewardWrap").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "RewardWrap.png");
            panel.FindProperty("rewardTrim").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "RewardTrim.png");
            panel.FindProperty("rewardFoil").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        }
    }
}
