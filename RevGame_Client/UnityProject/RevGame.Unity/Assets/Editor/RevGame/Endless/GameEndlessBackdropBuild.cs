using System;
using System.IO;
using RevGame.Endless;
using RevGame.View;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>制作无尽选阵和局内三地背景，装配循环光场、遮罩与过场图层。</summary>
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
            /// <summary>landscapes 复用现有光场，prepare 和 install 供需要重新烘焙时使用。</summary>
            public string step;
        }

        /// <summary>由 RevCLI 执行固定阶段。仅换原画时沿用独立于画面的预烘光场。</summary>
        public static string Configure(string json)
        {
            switch (JsonUtility.FromJson<BackdropOptions>(json)?.step)
            {
                case "landscapes":
                    PrepareLandscapes();
                    InstallLandscapes();
                    return "三套无尽原画、线性遮罩、透明浪头、棋盘和全屏换景均已接入";
                case "prepare":
                    Prepare();
                    return "无尽三地与选阵材质可供采样";
                case "install":
                    Install();
                    return "已绑定选阵拱门与角斗场，局内默认播放预烘光场";
                default:
                    throw new ArgumentException("无尽背景制作阶段只接受 landscapes、prepare 或 install。");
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

        /// <summary>按同名文件组装材质。灰度权重在线性空间取样，过场绘制要保留墨线外轮廓透明度。</summary>
        private static void PrepareLandscapes()
        {
            int theme = 0;
            foreach (string name in GameResourceBuild.EndlessLandNames)
            {
                string prefix = GameResourceBuild.EndlessLandRoot + name;
                ImportTexture(prefix + ".png", linear: false);
                ImportTexture(prefix + "Mask.png", linear: true);
                ImportTexture(prefix + "Crest.png", linear: false, crest: true);
                Material arena = WriteMaterial(GameResourceBuild.EndlessLandMaterial(name), GameResourceBuild.EndlessArenaShader);
                arena.SetTexture("_ChapterTex", Require<Texture2D>(prefix + ".png"));
                arena.SetTexture("_MotionMask", Require<Texture2D>(prefix + "Mask.png"));
                arena.SetFloat("_Landscape", theme++);
                arena.SetFloat("_MotionBakeSpeed", 1f);
                EditorUtility.SetDirty(arena);
            }
            WriteMaterial(GameResourceBuild.EndlessCrossingMaterial, GameResourceBuild.EndlessCrossingShader);
        }

        /// <summary>完整制作用现行选阵配方，局内部分交由三地共用的导入流程。</summary>
        private static void Prepare()
        {
            PrepareLandscapes();
            ImportTexture(GameResourceBuild.EndlessPortalBackdrop, linear: false);
            ImportTexture(GameResourceBuild.EndlessPortalMask, linear: true);

            var entry = WriteMaterial(GameResourceBuild.EndlessPortalMaterial, GameResourceBuild.EndlessPortalShader);
            entry.SetTexture("_MainTex", Require<Texture2D>(GameResourceBuild.EndlessPortalBackdrop));
            entry.SetTexture("_MotionMask", Require<Texture2D>(GameResourceBuild.EndlessPortalMask));
            EditorUtility.SetDirty(entry);
            GameResourceBuild.ConfigureEndlessBackdropAssets();
            AssetDatabase.SaveAssets();
        }

        /// <summary>完整制作时同时更新选阵和局内预制体。</summary>
        private static void Install()
        {
            InstallLandscapes();
            PatchPrefab(EntryPrefab, root => GameEndlessBuild.ConfigureEntryBackdropLayout(root.transform));
        }

        /// <summary>校验图集和材质后，将三地按统一顺序交付给竞技场。HUD 不直接引用局内贴图。</summary>
        private static void InstallLandscapes()
        {
            ImportTexture(GameResourceBuild.EndlessArenaMotion, linear: true, baked: true);
            Texture2D motion = Require<Texture2D>(GameResourceBuild.EndlessArenaMotion);
            if (!ChapterBackgroundMotionBake.IsAtlasLayout(motion))
            {
                throw new InvalidOperationException("晴风光场图集尺寸或 mip 与 Shader 寻址不一致。");
            }
            foreach (string name in GameResourceBuild.EndlessLandNames)
            {
                Material arena = Require<Material>(GameResourceBuild.EndlessLandMaterial(name));
                arena.SetTexture("_MotionBake", motion);
                arena.SetFloat("_MotionBakeEnabled", 1f);
                EditorUtility.SetDirty(arena);
            }

            PatchPrefab(ArenaPrefab, root =>
            {
                using var serialized = new SerializedObject(root.GetComponent<EndlessArena>());
                var renderer = (MeshRenderer)serialized.FindProperty("backgroundRenderer").objectReferenceValue;
                renderer.sharedMaterial = ArenaMaterial();
                renderer.name = "EndlessLandscape";
                BindLandscapes(serialized);
                serialized.ApplyModifiedPropertiesWithoutUndo();
            });
            PatchPrefab("Assets/GameRes/UI/Panel/Endless/EndlessHudPanel.prefab", InstallCurtain);
            GameResourceBuild.ConfigureEndlessBackdropAssets();
            AssetDatabase.SaveAssets();
        }

        /// <summary>按麦田、荒野、浅海装配场景与相同主题的浪头，预制体从自己的包持有完整引用。</summary>
        internal static void BindLandscapes(SerializedObject arena)
        {
            SerializedProperty lands = arena.FindProperty("landscapes");
            SerializedProperty crests = arena.FindProperty("crossingArt");
            lands.arraySize = crests.arraySize = GameResourceBuild.EndlessLandNames.Length;
            for (int i = 0; i < lands.arraySize; ++i)
            {
                string name = GameResourceBuild.EndlessLandNames[i];
                lands.GetArrayElementAtIndex(i).objectReferenceValue = Require<Material>(GameResourceBuild.EndlessLandMaterial(name));
                crests.GetArrayElementAtIndex(i).objectReferenceValue = Require<Texture2D>(GameResourceBuild.EndlessLandRoot + name + "Crest.png");
            }
            arena.FindProperty("crossingTemplate").objectReferenceValue = Require<Material>(GameResourceBuild.EndlessCrossingMaterial);
        }

        /// <summary>浪头沿 HUD 的全屏锚点绘制，平时关闭，播放时拦截手牌和棋盘输入。</summary>
        internal static void InstallCurtain(GameObject root)
        {
            Transform node = root.transform.Find("landscapeCurtain");
            if (node == null)
            {
                node = new GameObject("landscapeCurtain", typeof(RectTransform), typeof(RawImage)).transform;
                node.SetParent(root.transform, false);
            }
            var rect = (RectTransform)node;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            node.SetAsLastSibling();
            node.GetComponent<RawImage>().raycastTarget = true;
            node.gameObject.SetActive(false);
        }

        /// <summary>独立纹理采用 Clamp，关闭 CPU 读写。浪头保留透明通道，光场与遮罩按线性数据导入。</summary>
        private static void ImportTexture(string path, bool linear, bool baked = false, bool crest = false)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter
                ?? throw new InvalidOperationException("缺少无尽背景纹理：" + path);
            string before = EditorJsonUtility.ToJson(importer);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !linear;
            importer.alphaSource = crest ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = crest;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.maxTextureSize = linear && !baked ? 1024 : 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            SetPlatform(importer, "Standalone", TextureImporterFormat.BC7);
            SetPlatform(importer, "Android", crest ? TextureImporterFormat.ETC2_RGBA8 : TextureImporterFormat.ETC2_RGB4);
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
