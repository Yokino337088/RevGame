using System.IO;
using System.Linq;
using RevGame.Pvp.Duel;
using RevGame.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>使用正式动作帧与技能材质离屏预览鸦术。只写编辑器临时目录，结束时回收预览场景。</summary>
    public static partial class GamePvpBuild
    {
        /// <summary>按动作年龄观察发射、标记、横扫、引爆和鸦宴，方便检查粒子与手势的对应关系。</summary>
        public static object PreviewRavenSkills()
        {
            const string folder = "Temp/RavenPreview";
            Directory.CreateDirectory(folder);
            Scene preview = EditorSceneManager.NewPreviewScene();
            RenderTexture previous = RenderTexture.active;
            bool asyncShader = ShaderUtil.allowAsyncCompilation;
            var target = RenderTexture.GetTemporary(1060, 620, 24);
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                var camera = new GameObject("Raven Camera", typeof(Camera)).GetComponent<Camera>();
                SceneManager.MoveGameObjectToScene(camera.gameObject, preview);
                camera.enabled = false;
                camera.scene = preview;
                camera.orthographic = true;
                camera.orthographicSize = target.height * .5f;
                camera.transform.position = new Vector3(0, 72, -100);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.25f, .32f, .42f);
                camera.targetTexture = target;
                var canvas = new GameObject("Arena", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
                SceneManager.MoveGameObjectToScene(canvas.gameObject, preview);
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
                var rect = (RectTransform)canvas.transform;
                rect.sizeDelta = new Vector2(1920, 1080);
                rect.pivot = new Vector2(.5f, .425f);
                Image actor = AddFighter("Caster", rect, 0);
                Image enemy = AddFighter("Target", rect, 0);
                enemy.rectTransform.localScale = new Vector3(-1, 1, 1);
                Image reference = AddEffectLayer("Material", rect);
                reference.material = AssetDatabase.LoadAssetAtPath<Material>(YayaDuelMaterial);
                var magic = new GameObject("RavenMagic", typeof(RectTransform), typeof(CanvasRenderer), typeof(DuelRavenGraphic)).GetComponent<DuelRavenGraphic>();
                SceneManager.MoveGameObjectToScene(magic.gameObject, preview);
                magic.Initialize(reference);
                // 每次只创建一个独立预览。最后画引爆，避免上一张的粒子残留。
                foreach (var sample in new[] { (2, 3, 0), (2, 5, 1), (4, 4, 1), (3, 6, 0), (3, 7, 0), (4, 5, 2) })
                {
                    int action = sample.Item1;
                    int age = sample.Item2;
                    int hit = DuelConfig.ActionHitFrame(action);
                    string pose = "Attack" + action;
                    int key = YayaContactKeys[System.Array.IndexOf(DuelPoses, pose)];
                    Sprite[] frames = LoadYayaDuelSequence(pose);
                    int index = age < hit ? age * key / hit :
                        key + (age - hit) * (frames.Length - key) / (DuelConfig.ActionDuration(action) + 1 - hit);
                    actor.sprite = frames[index];
                    enemy.sprite = sample.Item3 == 2 ? LoadYayaDuelSequence("Hit")[3] : LoadYayaDuelSequence("Idle")[0];
                    float half = action == 4 ? 191 : 232;
                    actor.rectTransform.anchoredPosition = Vector2.left * half;
                    enemy.rectTransform.anchoredPosition = Vector2.right * half;
                    var state = new DuelSnapshot { FirstAction = action, FirstAge = age, FirstFacing = 1,
                        SecondMark = sample.Item3 == 1 ? 48 : 0 };
                    magic.Preview(state, half, sample.Item3 == 2);
                    Canvas.ForceUpdateCanvases();
                    magic.Rebuild(CanvasUpdate.PreRender);
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes($"{folder}/{action}-{age}.png", pixels.EncodeToPNG());
                }
                if (ShaderUtil.ShaderHasError(reference.material.shader))
                {
                    throw new System.InvalidOperationException(string.Join("\n", ShaderUtil.GetShaderMessages(reference.material.shader)
                        .Select(message => message.line + " " + message.message)));
                }
                return new System.Collections.Generic.Dictionary<string, object> { ["folder"] = folder, ["vertices"] = magic.canvasRenderer.GetMesh()?.vertexCount, ["materials"] = magic.canvasRenderer.materialCount, ["culled"] = magic.canvasRenderer.cull, ["active"] = magic.isActiveAndEnabled };
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = asyncShader;
                EditorSceneManager.ClosePreviewScene(preview);
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
            }
        }
    }
}
