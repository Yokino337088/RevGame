using System;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>把一张线性数据图绑定到章节身体、光影和施法材质；六章只依赖同一份像素。</summary>
    public static class GameBossShowcaseBuild
    {
        /// <summary>由原创纹章母稿 tools/boss-showcase-masks.py 烘焙的三列两行 RGBA 数据。</summary>
        public const string MaskPath = "Assets/GameRes/Material/Combat/BossShowcaseMasks.png";
        /// <summary>独立小包没有下游依赖，单章可复用，同时避免加载其他章节的原画。</summary>
        public const string MaskBundle = "boss_showcase_masks";

        /// <summary>用原工程的 RevCLI 装配本次纹章，只保存这十三份材质与数据图的导入设置。</summary>
        [RevAutomationAction("game.boss.showcase-configure", Environment = "edit", Keys = new string[0], Description = "装配六章入退场与技能的线性纹章和材质")]
        public static object Configure(RevAutomationRequest request)
        {
            return new RevAutomationActions.RevAutomationText(ConfigureMaterials());
        }

        /// <summary>首次制作和重新制作主将材质共用此配方，材质从零创建时也会重新连接纹章。</summary>
        public static string ConfigureMaterials()
        {
            TextureImporter importer = AssetImporter.GetAtPath(MaskPath) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("缺少六章纹章，先运行 tools/boss-showcase-masks.py 并刷新导入");
            }
            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = false;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.assetBundleName = MaskBundle;
            importer.SaveAndReimport();
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(MaskPath);
            if (mask == null || mask.width != 576 || mask.height != 384)
            {
                throw new InvalidOperationException("六章纹章必须是 3 × 2 格，每格 192 像素");
            }
            string[] materials = Directory.GetFiles("Assets/GameRes/Material/BossDeath", "Chapter*.mat");
            if (materials.Length != 12)
            {
                throw new InvalidOperationException("六章各需要身体与光影两份材质");
            }
            foreach (string path in materials)
            {
                Bind(path.Replace('\\', '/'), mask);
            }
            Bind("Assets/GameRes/Material/Combat/BossSkill.mat", mask);
            return "六章十二份入退场材质和一份技能材质共享 576 × 384 线性纹章";
        }

        /// <summary>先核对 Shader 通道再写入材质，重跑时跳过相同引用。</summary>
        private static void Bind(string path, Texture2D mask)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null || !material.HasProperty("_ShowcaseMap") || ShaderUtil.ShaderHasError(material.shader))
            {
                throw new InvalidOperationException("章节纹章 Shader 未就绪 " + path);
            }
            if (material.GetTexture("_ShowcaseMap") != mask)
            {
                material.SetTexture("_ShowcaseMap", mask);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
        }
    }
}
