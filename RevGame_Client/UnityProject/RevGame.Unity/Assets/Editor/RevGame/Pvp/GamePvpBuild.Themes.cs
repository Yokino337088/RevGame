using System;
using System.IO;
using RevGame.Pvp;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>从对战矢量稿的烘焙目录更新两份整图，保留材质和面板的 GUID。</summary>
    public static partial class GamePvpBuild
    {
        /// <summary>重做画境时只保存两份材质和两个引用合图的面板，不重建场景。</summary>
        public static string BuildThemes()
        {
            ImportTheme(GameResourceBuild.PvpInkBoard, false);
            ImportTheme(GameResourceBuild.PvpThemeSheet, true);
            // 同步重新读取导入产物，避免首次导入后材质仍指向旧的临时纹理实例。
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Texture2D paper = ThemeTexture(GameResourceBuild.PvpInkBoard);
            Material background = GetInkLandscapeMaterial();
            Material board = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameRes/Material/Pvp/Board/PvpIvoryBoard.mat");
            board.SetTexture("_InkBoard", paper);
            EditorUtility.SetDirty(board);
            AssetDatabase.SaveAssetIfDirty(board);
            AssetDatabase.SaveAssetIfDirty(background);
            if (board.GetTexture("_InkBoard") != paper || !EditorUtility.IsPersistent(paper))
            {
                throw new InvalidOperationException("棋盘材质未绑定正式的云水纹枰贴图");
            }
            foreach (string path in new[] { "Assets/GameRes/UI/Panel/Pvp/Menu/PvpEntryPanel.prefab", "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab" })
            {
                using (var scope = new PrefabUtility.EditPrefabContentsScope(path))
                {
                    BindThemeSheet(scope.prefabContentsRoot);
                }
            }
            return "云水纹枰、希腊神殿和两个背景入口已绑定";
        }

        /// <summary>按原尺寸采样合图。界面保留透明通道，棋盘使用缩小过滤来稳定细线。</summary>
        private static void ImportTheme(string path, bool ui)
        {
            string source = Path.Combine("../../美术/6.3astra生成素材/矢量作图/03_PNG素材/玩家对战_画境", Path.GetFileName(path));
            File.Copy(source, path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.alphaSource = ui ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = ui;
            importer.isReadable = false;
            importer.mipmapEnabled = !ui;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = ui ? FilterMode.Bilinear : FilterMode.Trilinear;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        /// <summary>缺图时中止制作，避免把白图保存进两个主题。</summary>
        private static Texture2D ThemeTexture(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new InvalidOperationException("缺少画境贴图 " + path);
        }

        /// <summary>面板各持有同一合图的序列化引用，随原有 UI 包加载和释放。</summary>
        private static void BindThemeSheet(GameObject root)
        {
            Component panel = root.GetComponent<PvpEntryPanel>();
            if (panel == null)
            {
                panel = root.GetComponent<PvpPanel>();
            }
            var data = new SerializedObject(panel);
            data.FindProperty("themeSheet").objectReferenceValue = ThemeTexture(GameResourceBuild.PvpThemeSheet);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
