// 项目专用的离线资源接线入口：只处理固定四种动作，不执行传入的代码/方法名，不修改框架快照。
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>
    /// Unity MCP断连时，项目CLI仍能给已打开的编辑器发出明确请求。
    /// 请求/结果均位于可再生成的Library内；不保存场景、不启动第二个编辑器，也不暴露任意执行能力。
    /// </summary>
    [InitializeOnLoad]
    public static class GameCombatUpgradeTools
    {
        /// <summary>原离线工具约定的本地请求目录。</summary>
        private const string Root = "Library/RevGameCombatUpgrade";
        /// <summary>只把请求文件是否存在交给后台；资源操作及工单消费仍在编辑器主线程。</summary>
        private const string Request = Root + "/request.txt";
        /// <summary>避免慢盘阻塞本帧，且最多只有一个并发探测。</summary>
        private static int _checking;
        /// <summary>缓存委托，避免每次空轮询重新创建。</summary>
        private static readonly System.Threading.WaitCallback Check = CheckRequest;
        /// <summary>只在后台发现文件后再唤醒主线程消费。</summary>
        private static int _pending;
        /// <summary>保留原来的半秒探测间距。</summary>
        private static double _nextPoll;

        /// <summary>域重载后重新安装工单入口。</summary>
        static GameCombatUpgradeTools()
        {
            EditorApplication.update += Poll;
        }
        /// <summary>后台只访问固定相对路径，不触碰 Unity 对象，文件丢失时等待下一轮。</summary>
        private static void CheckRequest(object state)
        {
            try
            {
                if (File.Exists(Request))
                {
                    System.Threading.Interlocked.Exchange(ref _pending, 1);
                }
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _checking, 0);
            }
        }

        /// <summary>没有工单时只检查时钟和内存标志。编辑器的文件操作不能在后台线程调用。</summary>
        private static void Poll()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextPoll && System.Threading.Volatile.Read(ref _pending) == 0)
            {
                return;
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return;
            }
            if (System.Threading.Interlocked.Exchange(ref _pending, 0) == 0)
            {
                _nextPoll = now + .5;
                if (System.Threading.Interlocked.CompareExchange(ref _checking, 1, 0) == 0)
                {
                    if (!System.Threading.ThreadPool.QueueUserWorkItem(Check))
                    {
                        System.Threading.Interlocked.Exchange(ref _checking, 0);
                    }
                }
                return;
            }
            string request = Request;

#if UNITY_EDITOR_WIN
            long start = Bootstrap.LobbyGapProbe.PollStart();
#endif
            bool exists = File.Exists(request);
#if UNITY_EDITOR_WIN
            Bootstrap.LobbyGapProbe.PollEnd(start, false);
#endif
            if (!exists)
            {
                return;
            }
            string action = File.ReadAllText(request).Trim();
            File.Delete(request);
            try
            {
                string result;
                switch (action)
                {
                    case "prepare":
                        result = Prepare();
                        break;
                    case "build-pc":
                        result = GameResourceBuild.BuildAndCopy(BuildTarget.StandaloneWindows64);
                        break;
                    case "verify-rules":
                        result = GameRuleChecks.Run();
                        break;
                    case "verify-play":
                        GameCombatUpgradeChecks.Begin();
                        result = "started";
                        break;
                    case "check-result":
                        result = GameCombatUpgradeChecks.LastResult;

                        if (result.StartsWith("失败", StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException(result);
                        }
                        break;
                    default:
                        throw new ArgumentException("未知动作，仅支持prepare/build-pc/verify-rules/verify-play/check-result");
                }
                WriteResult(true, result);
            }
            catch (Exception error) { WriteResult(false, error.ToString()); Debug.LogException(error); }
        }
        [Serializable]
        private sealed class Result
        {
            public bool success;
            public string message;
        }
        private static void WriteResult(bool success, string message)
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Root + "/result.json", JsonUtility.ToJson(new Result { success = success, message = message }, true));
        }
        /// <summary>把已入库PNG导入成图集适用的Sprite，并赋给真实特效预制体；重复执行结果相同。</summary>
        [MenuItem("RevGame/资源/配置战斗节奏与Boss扩展素材")]
        public static void PrepareMenu()
        {
            Debug.Log(Prepare());
        }
        public static string Prepare()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("请先退出Play再配置资源");
            }
            Sprite Import(string name)
            {
                string path = "Assets/GameRes/Art/Combat/" + name + ".png";
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;

                if (importer == null)
                {
                    throw new InvalidOperationException("缺少素材：" + path);
                }
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100;
                importer.spritePivot = new Vector2(.5f, .5f);
                importer.spriteBorder = Vector4.zero;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
                Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);

                if (sprite == null)
                {
                    throw new InvalidOperationException("Sprite导入失败：" + path);
                }
                return sprite;
            }
            const string prefabPath = "Assets/GameRes/Effects/Combat/BossSkillFx.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var view = root.GetComponent<RevGame.View.BossSkillFxView>();

                if (view == null)
                {
                    throw new InvalidOperationException("Boss特效预制体缺少脚本");
                }
                var serialized = new SerializedObject(view);
                serialized.FindProperty("energyBomb").objectReferenceValue = Import("EnergyBomb");
                SerializedProperty sprites = serialized.FindProperty("extendedSprites");
                sprites.arraySize = 9;
                for (int i = 0; i < 9; i++)
                {
                    sprites.GetArrayElementAtIndex(i).objectReferenceValue = Import("BossExt_" + (9 + i));
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            const string cellPath = "Assets/GameRes/Board/Tile/BoardCell.prefab";
            root = PrefabUtility.LoadPrefabContents(cellPath);
            try
            {
                var cell = root.GetComponent<RevGame.View.BoardCellView>();
                var serialized = new SerializedObject(cell);
                serialized.FindProperty("hazardSprite").objectReferenceValue = Import("RegionHazard");
                serialized.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, cellPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            string configured = GameResourceBuild.Configure();
            return "11张Sprite、Boss特效与格子预制体已接线；" + configured;
        }
    }
}
