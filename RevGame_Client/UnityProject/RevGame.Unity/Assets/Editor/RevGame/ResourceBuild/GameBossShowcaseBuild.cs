using System;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>把四十八帧真实原画的浅浮雕和武器遮罩绑定到章节材质。战斗时由主将出借同一页。</summary>
    public static class GameBossShowcaseBuild
    {
        /// <summary>由原画生成器烘焙的八列六行 RGBA 表面页；沿用原 GUID 以便已有章节材质升级。</summary>
        public const string MaskPath = "Assets/GameRes/Material/Combat/BossShowcaseMasks.png";
        /// <summary>六种全屏元素的独立 RGB/A 场，每章一格，随同一个轻量数据包加载。</summary>
        public const string FieldPath = "Assets/GameRes/Material/Combat/BossCinematicFields.png";
        /// <summary>独立小包没有下游依赖，单章可复用，同时避免加载其他章节的原画。</summary>
        public const string MaskBundle = "boss_showcase_masks";

        /// <summary>用原工程 RevCLI 装配原画表面，并清理旧技能材质对装饰图的引用。</summary>
        [RevAutomationAction("game.boss.showcase-configure", Environment = "edit", Keys = new string[0], Description = "装配六章角色表面、武器遮罩及入退场材质")]
        public static object Configure(RevAutomationRequest request)
        {
            return new RevAutomationActions.RevAutomationText(ConfigureMaterials());
        }

        /// <summary>首次制作和重新制作主将材质共用此配方，材质从零创建时也会重新连接表面数据。</summary>
        public static string ConfigureMaterials()
        {
            Texture2D mask = PrepareField(MaskPath, 1024, 768);
            Texture2D fields = PrepareField(FieldPath, 1152, 768);
            string[] materials = Directory.GetFiles("Assets/GameRes/Material/BossDeath", "Chapter*.mat");
            if (materials.Length != 12)
            {
                throw new InvalidOperationException("六章各需要身体与光影两份材质");
            }
            foreach (string path in materials)
            {
                Bind(path.Replace('\\', '/'), mask, fields);
            }
            // 旧版在独立施法片上画纹章；清理 Shader 已撤掉的槽位，避免普通地面预警也加载角色表面页。
            Material effect = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameRes/Material/Combat/BossSkill.mat");
            var serialized = new SerializedObject(effect);
            SerializedProperty textures = serialized.FindProperty("m_SavedProperties.m_TexEnvs");
            for (int i = textures.arraySize - 1; i >= 0; i--)
            {
                if (textures.GetArrayElementAtIndex(i).FindPropertyRelative("first").stringValue == "_ShowcaseMap")
                {
                    textures.DeleteArrayElementAtIndex(i);
                }
            }
            if (serialized.ApplyModifiedPropertiesWithoutUndo())
            {
                AssetDatabase.SaveAssetIfDirty(effect);
            }
            PrepareHud();
            return "六章 48 帧角色表面、六种全屏元素场和十二份章节材质已装配";
        }

        /// <summary>两张图分别保留角色法线和高频光场。关闭 sRGB、透明扩边和缩放，保持通道原值。</summary>
        private static Texture2D PrepareField(string path, int width, int height)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("舞台数据图未导入 " + path);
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
            importer.maxTextureSize = Mathf.NextPowerOfTwo(width);
            importer.assetBundleName = MaskBundle;
            importer.SaveAndReimport();
            Texture2D image = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (image == null || image.width != width || image.height != height)
            {
                throw new InvalidOperationException("舞台数据图尺寸不符 " + path);
            }
            return image;
        }

        /// <summary>给现有 HUD 的非交互读数加淡出通道，正式预制体保存一次，重复制作不改 GUID 或按钮。</summary>
        private static void PrepareHud()
        {
            const string path = "Assets/GameRes/UI/Panel/BattleHudPanel.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                bool changed = false;
                foreach (string name in new[] { "infoPlate", "scoreFrame", "roundText" })
                {
                    Transform node = root.transform.Find(name);
                    if (node == null)
                    {
                        throw new InvalidOperationException("战斗读数缺少节点 " + name);
                    }
                    if (node.GetComponent<CanvasGroup>() == null)
                    {
                        node.gameObject.AddComponent<CanvasGroup>();
                        changed = true;
                    }
                }
                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>先核对 Shader 通道再写入材质，重跑时跳过相同引用。</summary>
        private static void Bind(string path, Texture2D mask, Texture2D fields)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null || !material.HasProperty("_ShowcaseMap") || !material.HasProperty("_StageFields") || ShaderUtil.ShaderHasError(material.shader))
            {
                throw new InvalidOperationException("主将表面 Shader 未就绪 " + path);
            }
            if (material.GetTexture("_ShowcaseMap") != mask || material.GetTexture("_StageFields") != fields)
            {
                material.SetTexture("_ShowcaseMap", mask);
                material.SetTexture("_StageFields", fields);
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
        }
    }
}
