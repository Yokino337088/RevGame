using System;
using System.Linq;
using Revolution.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RevGame.Editor
{
    /// <summary>保留可编辑的决斗场景，构建玩家时将大型表现全部交给按需包。</summary>
    public sealed class DuelDelivery : IProcessSceneWithReport
    {
        /// <summary>原始制作场景只在编辑器保留完整引用。</summary>
        internal const string ScenePath = "Assets/Scenes/PvpDuelScene.unity";
        /// <summary>运行时逻辑路径对应的唯一根。</summary>
        internal const string Prefab = "Assets/GameRes/Pvp/DuelArenaView.prefab";
        /// <summary>与大厅、棋盘分开加载。</summary>
        internal const string Bundle = "pvp_duel_arena";
        /// <summary>在序列化场景之前移除制作副本。</summary>
        public int callbackOrder => 0;

        /// <summary>只操作构建器传入的临时场景，保留相机、场景名与联网切场门禁。</summary>
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (scene.path != ScenePath || !BuildPipeline.isBuildingPlayer || report == null)
            {
                return;
            }
            var root = scene.GetRootGameObjects().Single(item => item.name == "Duel");
            var presentation = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
            if (presentation == null || AssetDatabase.GetImplicitAssetBundleName(Prefab) != Bundle)
            {
                throw new BuildFailedException("请先运行 game.pvp.delivery 并重建资源包");
            }
            // 资源编辑器程序集不引用运行时战斗。预置的只读检查由决斗制作配方登记。
            ValidateDuelPresentation?.Invoke(presentation);
            UnityEngine.Object.DestroyImmediate(root);
        }

        /// <summary>入口先准备组，再读专属表。大厅监听邀请要读 PvpRule，因此这张小表仍在首包。</summary>
        internal static System.Collections.Generic.Dictionary<string, string> OptionalTables()
        {
            var result = new System.Collections.Generic.Dictionary<string, string>();
            foreach (string path in System.IO.Directory.GetFiles("Assets/GameRes/Data", "Endless*.txt"))
            {
                result[path.Replace('\\', '/')] = "endless_tables";
            }
            result["Assets/GameRes/Data/PvpYayaLine.txt"] = "pvp_tables";
            return result;
        }

        /// <summary>每次制作场景、更新角色或替换擂台时，同步重写运行时预制体。</summary>
        public static void SavePresentation(Scene scene)
        {
            var root = scene.GetRootGameObjects().Single(item => item.name == "Duel");
            ValidateDuelPresentation?.Invoke(root);
            if (PrefabUtility.SaveAsPrefabAsset(root, Prefab) == null)
            {
                throw new InvalidOperationException("决斗表现导出失败");
            }
            GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(Prefab), Bundle);
        }

        /// <summary>由决斗制作配方装配的只读检查。生成预制体和玩家构建都在写入或剥离场景对象之前调用。</summary>
        public static Action<GameObject> ValidateDuelPresentation { private get; set; }

        /// <summary>通过原工程场景导出，后续重制决斗时沿用同一 GUID。</summary>
        [RevAutomationAction("game.pvp.delivery", Environment = "edit", Keys = new string[0], Description = "拆分玩家对战图集和决斗场景资源")]
        public static object Export(RevAutomationRequest request)
        {
            if (SceneManager.GetSceneByPath(ScenePath).isLoaded)
            {
                throw new InvalidOperationException("请先保存并关闭决斗制作场景");
            }
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                SavePresentation(scene);
                foreach (var table in OptionalTables())
                {
                    GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(table.Key), table.Value);
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            AssetDatabase.SaveAssets();
            return new Result { path = Prefab };
        }

        /// <summary>向 RevCLI 返回实际写入的位置。</summary>
        [Serializable]
        private sealed class Result
        {
            /// <summary>已导出的预制体路径。</summary>
            public string path;
        }
    }
}
