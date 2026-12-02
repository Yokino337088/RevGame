// 将24帧预览迁为正式资源，并在现有TestScene添加可播放实例。
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Revolution.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace RevGame.Editor
{
    /// <summary>大厅待机的编辑态制作入口，维护正式图片、控制器使用的剪辑和测试场景安装配方。</summary>
    public static class GameYayaIdleInstall
    {
        [RevAutomationAction("game.yaya-idle.install", Environment = "edit", Keys = new string[0], Description = "保GUID迁移24帧到GameRes并保存TestScene预览")]
        public static object Install(RevAutomationRequest request)
        {
            const string source = "Assets/ArtPreviews/YayaIdle/Frames24";
            const string art = "Assets/GameRes/Art/Characters/Yaya/Idle24";
            const string content = "Assets/GameRes/Characters/Yaya";
            Directory.CreateDirectory(art);
            Directory.CreateDirectory(content);
            AssetDatabase.Refresh();
            if (AssetDatabase.IsValidFolder(source))
            {
                foreach (string file in Directory.GetFiles(source))
                {
                    if (file.EndsWith(".meta", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    string target = file.EndsWith(".png", StringComparison.Ordinal) || file.EndsWith(".csv", StringComparison.Ordinal) ? art : content;
                    if (file.EndsWith(".spriteatlasv2", StringComparison.Ordinal))
                    {
                        target = "Assets/GameRes/Atlases";
                    }
                    string error = AssetDatabase.MoveAsset(file.Replace('\\', '/'), target + "/" + Path.GetFileName(file));
                    if (!string.IsNullOrEmpty(error))
                    {
                        throw new InvalidOperationException(error);
                    }
                }
            }
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != "Assets/Scenes/TestScene.unity")
            {
                throw new InvalidOperationException("仅允许当前TestScene中装配预览");
            }
            GameObject instance = GameObject.Find("YayaIdle24Preview");
            if (instance == null)
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(content + "/YayaIdle24.prefab"), scene);
                instance.name = "YayaIdle24Preview";
                instance.transform.position = new Vector3(0, 0, 0);
                instance.GetComponent<SpriteRenderer>().sortingOrder = 100;
            }
            Camera camera = Camera.main;
            if (camera != null)
            {
                camera.orthographic = true;
                camera.orthographicSize = 6.5f;
                camera.transform.position = new Vector3(0, 0, -10);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            return new { frames = 24, art, prefab = content + "/YayaIdle24.prefab", scene = scene.path };
        }
        /// <summary>正式帧数与已存在的图集槽一致，更新动作不增加帧图或改动 GUID。</summary>
        private const int IdleFrameCount = 24;

        /// <summary>原始 30 FPS 序列里位姿和运动方向能接上的首帧，按零起编号。</summary>
        private const int SourceFirstFrame = 28;

        /// <summary>源时间线的一圈跨 41 帧。第 69 张是下一圈的相位参考，不在这一圈重复。</summary>
        private const int SourceCycleFrames = 41;

        /// <summary>原始视频的帧采样率，用于保留动作原本的播放速度。</summary>
        private const int SourceFramesPerSecond = 30;

        /// <summary>从原始正向序列选取一圈，保留正式图集帧和剪辑 GUID。预检全部源帧后才写入，失败时恢复原状态。</summary>
        [RevAutomationAction("game.yaya-idle.loop", Environment = "edit", Keys = new string[0], Description = "从原始素材生成鸦鸦24帧正向循环，保留图集与剪辑GUID")]
        public static object Loop(RevAutomationRequest request)
        {
            const string clipPath = "Assets/GameRes/Characters/Yaya/YayaIdle24Clip.anim";
            const string frameFolder = "Assets/GameRes/Art/Characters/Yaya/Idle24";
            string selectionPath = frameFolder + "/选帧清单.csv";
            string sourceFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/AI生成/新版/鸦鸦待机摇_透明序列帧"));
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (clip == null || !Directory.Exists(sourceFolder))
            {
                throw new InvalidOperationException("缺少正式待机剪辑或原始透明序列帧");
            }

            var binding = EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite");
            var oldKeys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            var oldSettings = AnimationUtility.GetAnimationClipSettings(clip);
            float oldRate = clip.frameRate;
            byte[] oldSelection = File.ReadAllBytes(selectionPath);
            var paths = new string[IdleFrameCount];
            var guids = new string[IdleFrameCount];
            var before = new byte[IdleFrameCount][];
            var after = new byte[IdleFrameCount][];
            var selection = new StringBuilder("序号,原始帧,时间秒\n");
            float duration = (float)SourceCycleFrames / SourceFramesPerSecond;
            float step = duration / IdleFrameCount;

            for (int i = 0; i < IdleFrameCount; i++)
            {
                // 在原始一圈上等距取样，映射到最近的源帧。渲染时保持等距换帧，从末尾直接回到首张。
                int offset = (i * SourceCycleFrames + IdleFrameCount / 2) / IdleFrameCount;
                string sourceName = "frame_" + (SourceFirstFrame + offset).ToString("D5", CultureInfo.InvariantCulture) + ".png";
                paths[i] = frameFolder + "/frame_" + i.ToString("D3", CultureInfo.InvariantCulture) + ".png";
                guids[i] = AssetDatabase.AssetPathToGUID(paths[i]);
                if (string.IsNullOrEmpty(guids[i]) || AssetDatabase.LoadAssetAtPath<Sprite>(paths[i]) == null)
                {
                    throw new InvalidOperationException("待机图集帧槽未导入：" + paths[i]);
                }
                before[i] = File.ReadAllBytes(paths[i]);
                after[i] = File.ReadAllBytes(Path.Combine(sourceFolder, sourceName));
                selection.Append(i).Append(',').Append(sourceName).Append(',')
                    .Append((i * step).ToString("F6", CultureInfo.InvariantCulture)).Append('\n');
            }

            try
            {
                WriteIdleFrames(paths, after);
                var keys = new ObjectReferenceKeyframe[IdleFrameCount];
                for (int i = 0; i < keys.Length; i++)
                {
                    Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(paths[i]);
                    if (sprite == null || AssetDatabase.AssetPathToGUID(paths[i]) != guids[i])
                    {
                        throw new InvalidOperationException("导入后帧引用无法读回：" + paths[i]);
                    }
                    keys[i] = new ObjectReferenceKeyframe { time = i * step, value = sprite };
                }
                clip.frameRate = IdleFrameCount / duration;
                AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = true;
                settings.startTime = 0;
                settings.stopTime = duration;
                AnimationUtility.SetAnimationClipSettings(clip, settings);

                var read = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                if (read.Length != IdleFrameCount || !AnimationUtility.GetAnimationClipSettings(clip).loopTime
                    || Mathf.Abs(clip.length - duration) > .002f)
                {
                    throw new InvalidOperationException("正向循环的长度或帧数不符");
                }
                for (int i = 0; i < read.Length; i++)
                {
                    if (read[i].value != keys[i].value || Mathf.Abs(read[i].time - keys[i].time) > .001f)
                    {
                        throw new InvalidOperationException("正向循环读回顺序不符");
                    }
                }
                File.WriteAllText(selectionPath, selection.ToString(), new UTF8Encoding(false));
                AssetDatabase.ImportAsset(selectionPath);
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssetIfDirty(clip);
                return new LoopResult { keyframes = read.Length, duration = clip.length, frameRate = clip.frameRate, firstSourceFrame = SourceFirstFrame, loop = true };
            }
            catch
            {
                // 预检已读完原帧与曲线。途中出错时还原同一组帧槽和剪辑，避免留下半套循环。
                WriteIdleFrames(paths, before);
                File.WriteAllBytes(selectionPath, oldSelection);
                AssetDatabase.ImportAsset(selectionPath);
                clip.frameRate = oldRate;
                AnimationUtility.SetObjectReferenceCurve(clip, binding, oldKeys);
                AnimationUtility.SetAnimationClipSettings(clip, oldSettings);
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssetIfDirty(clip);
                throw;
            }
        }

        /// <summary>只替换 PNG 字节，沿用项目原导入设置和图集引用；放在同一批导入中避免中间状态被读入。</summary>
        private static void WriteIdleFrames(string[] paths, byte[][] content)
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    if (File.ReadAllBytes(paths[i]).SequenceEqual(content[i]))
                    {
                        continue;
                    }
                    File.WriteAllBytes(paths[i], content[i]);
                    AssetDatabase.ImportAsset(paths[i], ImportAssetOptions.ForceUpdate);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        /// <summary>从真实剪辑读回保存前已核实的规格，供 RevCLI 和 AB 验收使用。</summary>
        [Serializable]
        private sealed class LoopResult
        {
            /// <summary>一圈实际保存的关键帧数。</summary>
            public int keyframes;

            /// <summary>剪辑长度，单位秒。</summary>
            public float duration;

            /// <summary>剪辑每秒换帧次数。</summary>
            public float frameRate;

            /// <summary>循环起点对应的原始图片零起编号。</summary>
            public int firstSourceFrame;

            /// <summary>剪辑实际启用首尾循环。</summary>
            public bool loop;
        }
        [RevAutomationAction("game.yaya-idle.build-formal", Environment = "edit", Keys = new string[0], Description = "通过项目正式入口构建并复制PC AB")]
        public static object BuildFormal(RevAutomationRequest request)
        {
            return new { result = GameResourceBuild.BuildAndCopy(BuildTarget.StandaloneWindows64) };
        }
    }
}
