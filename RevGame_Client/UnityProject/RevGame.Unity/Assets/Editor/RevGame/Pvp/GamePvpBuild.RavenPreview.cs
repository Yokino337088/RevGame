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
            // 离屏逐帧取样只写预览副本，避免把最后一帧月蚀保存进正式材质。
            Material terrace = null;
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
                camera.backgroundColor = new Color(.102f, .125f, .17f);
                camera.targetTexture = target;
                var canvas = new GameObject("Arena", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
                SceneManager.MoveGameObjectToScene(canvas.gameObject, preview);
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.worldCamera = camera;
                canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
                var rect = (RectTransform)canvas.transform;
                rect.sizeDelta = new Vector2(1920, 1080);
                rect.pivot = new Vector2(.5f, .425f);
                // 采用正式场景的晴天底图，检查亮背景上的羽刃、鸦印和粒子对比度。
                Image backdrop = BuildDuelBackdrop(rect);
                terrace = new Material(backdrop.material) { hideFlags = HideFlags.HideAndDontSave };
                backdrop.material = terrace;
                Image actor = AddFighter("Caster", rect, 0);
                Image enemy = AddFighter("Target", rect, 0);
                enemy.rectTransform.localScale = new Vector3(-1, 1, 1);
                Image reference = AddEffectLayer("Material", rect);
                reference.material = AssetDatabase.LoadAssetAtPath<Material>(YayaDuelMaterial);
                var magic = new GameObject("RavenMagic", typeof(RectTransform), typeof(CanvasRenderer), typeof(DuelRavenGraphic)).GetComponent<DuelRavenGraphic>();
                SceneManager.MoveGameObjectToScene(magic.gameObject, preview);
                magic.Initialize(reference, actor.transform);
                int peakVertices = 0;
                // 60 Hz 等间距渲染，每三个采样点跨一个逻辑帧。静帧仍保留旧入口的路径。
                Sprite[] reaction = LoadYayaDuelSequence("Hit");
                Sprite idle = LoadYayaDuelSequence("Idle")[0];
                foreach (int action in new[] { 2, 4, 3 })
                {
                    int hit = DuelConfig.ActionHitFrame(action);
                    string pose = "Attack" + action;
                    int key = YayaContactKeys[System.Array.IndexOf(DuelPoses, pose)];
                    Sprite[] frames = LoadYayaDuelSequence(pose);
                    float half = action == 4 ? 191 : 232;
                    actor.rectTransform.anchoredPosition = Vector2.left * half;
                    enemy.rectTransform.anchoredPosition = Vector2.right * half;
                    int steps = (DuelConfig.ActionDuration(action) + 1) * 3;
                    for (int sample = 0; sample < steps; sample++)
                    {
                        int age = sample / 3;
                        float fraction = sample % 3 / 3f;
                        int index = DuelActionTiming.SpriteIndex(action, age + fraction, key, frames.Length);
                        actor.sprite = frames[index];
                        int sinceHit = sample - hit * 3;
                        enemy.sprite = sinceHit < 0 || sinceHit >= reaction.Length * 2 ? idle : reaction[sinceHit / 2];
                        var state = new DuelSnapshot
                        {
                            FirstAction = action, FirstAge = age, FirstFacing = 1,
                            SecondMark = action == 4 && age < hit ? 48 - age :
                                action == 2 && age >= hit ? DuelConfig.RavenMarkFrames - age + hit : 0
                        };
                        float clock = sample / 60f;
                        float ring = clock - hit * DuelActionTiming.Step - 4057f / 44100;
                        float echo = action == 3 && ring >= 0 ? 1 - Mathf.SmoothStep(0, 1, ring / .21f) : 0;
                        terrace.SetVector("_SunPhase", new Vector4(1.85f + clock, DuelActionTiming.Eclipse(action, age, fraction), echo, 0));
                        magic.Preview(state, half, fraction, sample / 60f);
                        Canvas.ForceUpdateCanvases();
                        magic.Rebuild(CanvasUpdate.PreRender);
                        camera.Render();
                        peakVertices = Mathf.Max(peakVertices, magic.canvasRenderer.GetMesh()?.vertexCount ?? 0);
                        RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                        pixels.Apply();
                        byte[] image = pixels.EncodeToPNG();
                        File.WriteAllBytes($"{folder}/skill{action}-{sample:D3}.png", image);
                        if (sample % 3 == 0)
                        {
                            File.WriteAllBytes($"{folder}/{action}-{age}.png", image);
                        }
                    }
                }
                if (ShaderUtil.ShaderHasError(reference.material.shader))
                {
                    throw new System.InvalidOperationException(string.Join("\n", ShaderUtil.GetShaderMessages(reference.material.shader)
                        .Select(message => message.line + " " + message.message)));
                }
                return new System.Collections.Generic.Dictionary<string, object> { ["folder"] = folder, ["peakVertices"] = peakVertices, ["materials"] = magic.canvasRenderer.materialCount, ["culled"] = magic.canvasRenderer.cull, ["active"] = magic.isActiveAndEnabled };
            }
            finally
            {
                RenderTexture.active = previous;
                ShaderUtil.allowAsyncCompilation = asyncShader;
                EditorSceneManager.ClosePreviewScene(preview);
                if (terrace != null)
                {
                    Object.DestroyImmediate(terrace);
                }
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
            }
        }
    }
}
