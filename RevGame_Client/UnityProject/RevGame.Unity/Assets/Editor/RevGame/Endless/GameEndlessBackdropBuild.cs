using System;
using System.IO;
using RevGame.Endless;
using RevGame.View;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>装配无尽选阵和局内的两套背景，并把离屏生成的光场绑定到正式材质。</summary>
    public static class GameEndlessBackdropBuild
    {
        /// <summary>使用固定资源地址的选阵预制体。</summary>
        private const string EntryPrefab = "Assets/GameRes/UI/Panel/Endless/EndlessEntryPanel.prefab";
        /// <summary>现有的角斗场预制体，保留落子、棋盘、相机和所有绑定。</summary>
        private const string ArenaPrefab = "Assets/GameRes/Endless/EndlessArena.prefab";
        /// <summary>制作动作只支持准备材质和安装正式资源两个阶段。</summary>
        [Serializable]
        private sealed class BackdropOptions
        {
            /// <summary>prepare 导入四张源图，install 绑定已生成光场。</summary>
            public string step;
        }

        /// <summary>由 RevCLI 执行固定阶段。两阶段之间用 ta.bake 在源材质上采集线性光场。</summary>
        public static string Configure(string json)
        {
            switch (JsonUtility.FromJson<BackdropOptions>(json)?.step)
            {
                case "prepare":
                    Prepare();
                    return "已导入无尽两张原画和两张位置遮罩，正式材质可供采样";
                case "install":
                    Install();
                    return "已绑定选阵拱门与角斗场，局内默认播放预烘光场";
                default:
                    throw new ArgumentException("无尽背景制作阶段只接受 prepare 或 install。");
            }
        }

        /// <summary>生成器和局部装配共用现有局内材质 GUID。</summary>
        internal static Material ArenaMaterial()
        {
            return Require<Material>(GameResourceBuild.EndlessArenaMaterial);
        }

        /// <summary>RawImage 将其裁切 UV 传给 Shader，不拦截面板输入。</summary>
        internal static void ApplyPortal(RawImage image)
        {
            image.texture = Require<Texture2D>(GameResourceBuild.EndlessPortalBackdrop);
            image.material = Require<Material>(GameResourceBuild.EndlessPortalMaterial);
            image.raycastTarget = false;
        }

        /// <summary>根据色图和线性数据各自的规格导入素材，然后重置材质到新的 Shader 默认值。</summary>
        private static void Prepare()
        {
            ImportTexture(GameResourceBuild.EndlessArenaBackdrop, linear: false);
            ImportTexture(GameResourceBuild.EndlessPortalBackdrop, linear: false);
            ImportTexture(GameResourceBuild.EndlessArenaMask, linear: true);
            ImportTexture(GameResourceBuild.EndlessPortalMask, linear: true);

            var arena = WriteMaterial(GameResourceBuild.EndlessArenaMaterial, GameResourceBuild.EndlessArenaShader);
            arena.SetTexture("_ChapterTex", Require<Texture2D>(GameResourceBuild.EndlessArenaBackdrop));
            arena.SetTexture("_MotionMask", Require<Texture2D>(GameResourceBuild.EndlessArenaMask));
            arena.SetFloat("_MotionBakeSpeed", 1f);
            EditorUtility.SetDirty(arena);

            var entry = WriteMaterial(GameResourceBuild.EndlessPortalMaterial, GameResourceBuild.EndlessPortalShader);
            entry.SetTexture("_MainTex", Require<Texture2D>(GameResourceBuild.EndlessPortalBackdrop));
            entry.SetTexture("_MotionMask", Require<Texture2D>(GameResourceBuild.EndlessPortalMask));
            EditorUtility.SetDirty(entry);
            GameResourceBuild.ConfigureEndlessBackdropAssets();
            AssetDatabase.SaveAssets();
        }

        /// <summary>校验与运行时寻址一致的图集规格，再更新原有预制体引用。</summary>
        private static void Install()
        {
            ImportTexture(GameResourceBuild.EndlessArenaMotion, linear: true, baked: true);
            Texture2D motion = Require<Texture2D>(GameResourceBuild.EndlessArenaMotion);
            if (!ChapterBackgroundMotionBake.IsAtlasLayout(motion))
            {
                throw new InvalidOperationException("晴风光场图集尺寸或 mip 与 Shader 寻址不一致。");
            }
            Material arena = ArenaMaterial();
            arena.SetTexture("_MotionBake", motion);
            arena.SetFloat("_MotionBakeEnabled", 1f);
            EditorUtility.SetDirty(arena);

            PatchPrefab(ArenaPrefab, root =>
            {
                using var serialized = new SerializedObject(root.GetComponent<EndlessArena>());
                var renderer = (MeshRenderer)serialized.FindProperty("backgroundRenderer").objectReferenceValue;
                renderer.sharedMaterial = arena;
                renderer.name = "SunwindArenaBackdrop";
            });
            PatchPrefab(EntryPrefab, root => GameEndlessBuild.ConfigureEntryBackdropLayout(root.transform));
            GameResourceBuild.ConfigureEndlessBackdropAssets();
            AssetDatabase.SaveAssets();
        }

        /// <summary>独立背景纹理采用 Clamp，无需 CPU 读写。线性权重只在各自实际消费者包中使用。</summary>
        private static void ImportTexture(string path, bool linear, bool baked = false)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter
                ?? throw new InvalidOperationException("缺少无尽背景纹理：" + path);
            string before = EditorJsonUtility.ToJson(importer);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !linear;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.maxTextureSize = linear && !baked ? 1024 : 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            SetPlatform(importer, "Standalone", TextureImporterFormat.BC7);
            SetPlatform(importer, "Android", TextureImporterFormat.ETC2_RGB4);
            if (linear)
            {
                // 网页使用线性数据，避免不支持 BC7 或低比特压缩时出现色块。
                SetPlatform(importer, "WebGL", TextureImporterFormat.RGB24);
            }
            if (EditorJsonUtility.ToJson(importer) != before)
            {
                importer.SaveAndReimport();
            }
        }

        /// <summary>在目标格式上核对同一纹理尺寸上限，防止平台覆盖重新放大数据纹理。</summary>
        private static void SetPlatform(TextureImporter importer, string platform, TextureImporterFormat format)
        {
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = platform,
                overridden = true,
                maxTextureSize = importer.maxTextureSize,
                format = format,
                compressionQuality = 100
            });
        }

        /// <summary>写入新 Shader 的材质模板，保留老文件 GUID 并丢弃旧主题的冗余参数。</summary>
        private static Material WriteMaterial(string path, string shaderPath)
        {
            var template = new Material(Require<Shader>(shaderPath)) { name = Path.GetFileNameWithoutExtension(path) };
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(template, path);
                return template;
            }
            try
            {
                EditorUtility.CopySerialized(template, existing);
                return existing;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(template);
            }
        }

        /// <summary>在隔离的预制体编辑上下文更新背景节点，保存成功或失败都释放该上下文。</summary>
        private static void PatchPrefab(string path, Action<GameObject> update)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                update(root);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("保存无尽背景预制体失败：" + path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>要求指定正式资产存在，缺失时停在制作阶段报告实际路径。</summary>
        private static T Require<T>(string path) where T : UnityEngine.Object
        {
            return AssetDatabase.LoadAssetAtPath<T>(path)
                ?? throw new InvalidOperationException("无尽背景缺少资产：" + path);
        }
    }
}
