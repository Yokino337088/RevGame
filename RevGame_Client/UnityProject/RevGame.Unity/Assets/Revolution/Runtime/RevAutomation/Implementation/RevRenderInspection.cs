#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Revolution
{
    /// <summary>界面或场景的渲染绑定检查，可以指定一个对象树或页段。</summary>
    [Serializable]
    public sealed class RevRenderInspectInput
    {
        /// <summary>可选对象树的根实例 ID、层级路径和所属 scene.path。</summary>
        [RevAutomationOptional] public string id;
        [RevAutomationOptional] public string objectPath;
        [RevAutomationOptional] public string scene;
        /// <summary>用于视锥计算的相机。可以填写实例 ID 或完整层级路径。</summary>
        [RevAutomationOptional] public string camera;
        /// <summary>选择 all、renderer 或 ui，默认同时读取两种绑定。</summary>
        [RevAutomationOptional] public string kind;
        /// <summary>为真时也返回已禁用或未激活的组件。</summary>
        [RevAutomationOptional] public bool includeInactive;
        /// <summary>用于查询稳定页段，排序按场景路径，再按对象层级。</summary>
        [RevAutomationOptional] public int offset;
        [RevAutomationOptional] public int limit = 30;
    }

    /// <summary>提供截图与检查共用的画面上下文，检查只读取现有组件和共享材质。</summary>
    public static class RevRenderInspection
    {
        /// <summary>记录此刻的真实游戏时钟、视口和渲染管线，供帧对照定位时间与环境差异。</summary>
        public static Dictionary<string, object> FrameContext()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            return new Dictionary<string, object>
            {
                ["scene"] = SceneManager.GetActiveScene().path,
                ["unityVersion"] = Application.unityVersion,
                ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                ["colorSpace"] = QualitySettings.activeColorSpace.ToString(),
                ["renderPipeline"] = pipeline ? pipeline.GetType().FullName : "Built-in",
                ["pipelineAsset"] = pipeline ? pipeline.name : string.Empty,
                ["quality"] = QualitySettings.names[QualitySettings.GetQualityLevel()],
                ["frame"] = Time.frameCount, ["time"] = Time.timeAsDouble,
                ["unscaledTime"] = Time.unscaledTimeAsDouble, ["deltaTime"] = Time.deltaTime,
                ["unscaledDeltaTime"] = Time.unscaledDeltaTime, ["timeScale"] = Time.timeScale,
                ["dspTime"] = AudioSettings.dspTime, ["audioListenerPaused"] = AudioListener.pause,
                ["runInBackground"] = Application.runInBackground, ["focused"] = Application.isFocused,
                ["playing"] = Application.isPlaying, ["batchMode"] = Application.isBatchMode,
                ["screenWidth"] = Screen.width, ["screenHeight"] = Screen.height
            };
        }

        /// <summary>保存相机世界姿态、像素视口和实际投影，便于分清机位变化与材质变化。</summary>
        public static object CameraInfo(Camera camera)
        {
            var transform = camera.transform;
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            Rect rect = camera.pixelRect;
            Matrix4x4 matrix = camera.projectionMatrix;
            var projection = new float[16];
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    projection[row * 4 + column] = matrix[row, column];
                }
            }
            return new Dictionary<string, object>
            {
                ["id"] = RevRuntimeTools.Identity(camera.gameObject), ["path"] = RevRuntimeTools.HierarchyPath(transform),
                ["scene"] = camera.gameObject.scene.path, ["depth"] = camera.depth, ["enabled"] = camera.isActiveAndEnabled,
                ["targetDisplay"] = camera.targetDisplay, ["cullingMask"] = camera.cullingMask,
                ["targetTexture"] = camera.targetTexture ? camera.targetTexture.name : string.Empty,
                ["position"] = new[] { position.x, position.y, position.z },
                ["rotation"] = new[] { rotation.x, rotation.y, rotation.z, rotation.w },
                ["pixelRect"] = new[] { rect.x, rect.y, rect.width, rect.height }, ["aspect"] = camera.aspect,
                ["projectionMatrix"] = projection, ["fov"] = camera.fieldOfView,
                ["orthographic"] = camera.orthographic, ["orthographicSize"] = camera.orthographicSize,
                ["near"] = camera.nearClipPlane, ["far"] = camera.farClipPlane,
                ["allowHdr"] = camera.allowHDR, ["allowMsaa"] = camera.allowMSAA, ["clearFlags"] = camera.clearFlags.ToString()
            };
        }

        /// <summary>把游戏视口内的已启用相机列入截图回执，纹理相机也保留目标说明。</summary>
        public static object[] ActiveCameras() => Camera.allCameras.Take(32).Select(CameraInfo).ToArray();

        /// <summary>查询和渲染问题直接相关的组件。视锥只是候选，不能断言 GPU 已画出某个对象。</summary>
        public static object Inspect(RevRenderInspectInput options)
        {
            string kind = string.IsNullOrEmpty(options.kind) ? "all" : options.kind;
            if (kind != "all" && kind != "renderer" && kind != "ui")
            {
                throw new ArgumentException("kind 必须为 all/renderer/ui");
            }
            if (options.offset < 0 || options.limit < 1 || options.limit > 100)
            {
                throw new ArgumentException("offset 不能小于零，limit 必须为 1..100");
            }

            var objects = RevRuntimeTools.Objects().Where(go => string.IsNullOrEmpty(options.scene) || go.scene.path == options.scene).ToArray();
            Camera camera = string.IsNullOrEmpty(options.camera) ? Camera.main : FindObject(objects, options.camera, null).GetComponent<Camera>();
            if (!string.IsNullOrEmpty(options.camera) && !camera)
            {
                throw new ArgumentException("指定对象缺少 Camera");
            }
            Plane[] frustum = camera ? GeometryUtility.CalculateFrustumPlanes(camera) : null;
            if (!string.IsNullOrEmpty(options.id) || !string.IsNullOrEmpty(options.objectPath))
            {
                var root = FindObject(objects, options.id, options.objectPath).transform;
                objects = objects.Where(go => go.transform.IsChildOf(root)).ToArray();
            }

            IEnumerable<Component> renderers = kind == "ui" ? Array.Empty<Component>() : objects.SelectMany(go => go.GetComponents<Renderer>());
            IEnumerable<Component> graphics = kind == "renderer" ? Array.Empty<Component>() : objects.SelectMany(go => go.GetComponents<Graphic>());
            var selected = renderers.Concat(graphics).Where(component => options.includeInactive || IsActive(component))
                .OrderBy(component => component.gameObject.scene.path, StringComparer.Ordinal)
                .ThenBy(component => RevRuntimeTools.HierarchyPath(component.transform), StringComparer.Ordinal)
                .ThenBy(component => component.GetInstanceID()).ToArray();
            // 材质和纹理只在当前页读取，不为整个场景分配详情对象。
            var rows = selected.Skip(options.offset).Take(options.limit).Select(component => Describe(component, camera, frustum)).ToArray();
            return new Dictionary<string, object>
            {
                ["context"] = FrameContext(), ["camera"] = camera ? CameraInfo(camera) : null,
                ["total"] = selected.Length, ["offset"] = options.offset,
                ["truncated"] = (long)options.offset + rows.Length < selected.Length, ["items"] = rows
            };
        }

        /// <summary>通过主工程当前对象的实例或路径匹配，重复路径要求使用实例 ID。</summary>
        private static GameObject FindObject(GameObject[] objects, string id, string path)
        {
            string name = string.IsNullOrEmpty(id) ? path : id;
            bool byId = name.StartsWith("instance:", StringComparison.Ordinal);
            var matches = objects.Where(go => (byId ? RevRuntimeTools.Identity(go) : RevRuntimeTools.HierarchyPath(go.transform)) == name).Take(2).ToArray();
            if (matches.Length != 1)
            {
                throw new ArgumentException("渲染检查需要唯一的对象定位：" + name);
            }
            return matches[0];
        }

        /// <summary>以组件启用和对象层级激活判断是否需要列出一项。</summary>
        private static bool IsActive(Component component)
        {
            return component is Renderer renderer ? renderer.enabled && renderer.gameObject.activeInHierarchy : ((Graphic)component).isActiveAndEnabled;
        }

        /// <summary>保留网格渲染器和 UGUI 各自的裁剪与原始资源绑定事实。</summary>
        private static object Describe(Component component, Camera camera, Plane[] frustum)
        {
            var go = component.gameObject;
            var result = new Dictionary<string, object>
            {
                ["id"] = RevRuntimeTools.Identity(go), ["path"] = RevRuntimeTools.HierarchyPath(component.transform),
                ["scene"] = go.scene.path, ["type"] = component.GetType().FullName, ["active"] = IsActive(component), ["layer"] = go.layer
            };
            if (component is Renderer renderer)
            {
                var materials = renderer.sharedMaterials;
                result["kind"] = "renderer";
                result["inCameraFrustum"] = frustum == null ? (object)null : GeometryUtility.TestPlanesAABB(frustum, renderer.bounds);
                result["includedInCameraMask"] = camera ? (object)((camera.cullingMask & (1 << go.layer)) != 0) : null;
                result["forceRenderingOff"] = renderer.forceRenderingOff;
                result["materialSlots"] = materials.Length;
                result["materials"] = materials.Take(12).Select(InspectMaterial).ToArray();
                result["shadowCasting"] = renderer.shadowCastingMode.ToString();
                result["receiveShadows"] = renderer.receiveShadows;
            }
            else if (component is Graphic graphic)
            {
                result["kind"] = "ui";
                result["culled"] = graphic.canvasRenderer.cull;
                result["canvasMode"] = graphic.canvas ? graphic.canvas.renderMode.ToString() : null;
                result["material"] = InspectMaterial(graphic.material);
                result["texture"] = TextureInfo(graphic.mainTexture);
                if (graphic is Image image && image.overrideSprite)
                {
                    var sprite = image.overrideSprite;
                    Rect rect = sprite.rect;
                    Vector4 border = sprite.border;
                    result["sprite"] = sprite.name;
                    result["spriteAsset"] = AssetPath(sprite);
                    result["spriteRect"] = new[] { rect.x, rect.y, rect.width, rect.height };
                    result["spriteBorder"] = new[] { border.x, border.y, border.z, border.w };
                    result["pixelsPerUnit"] = sprite.pixelsPerUnit;
                    result["imageType"] = image.type.ToString();
                }
            }
            return result;
        }

        /// <summary>读取共享材质声明的 Pass 与贴图。统计颗粒度为材质绑定，运行时 Shader 变体由实际抓帧验收。</summary>
        private static object InspectMaterial(Material material)
        {
            if (!material || !material.shader)
            {
                return new Dictionary<string, object> { ["issue"] = !material ? "missingMaterial" : "missingShader" };
            }
            Shader shader = material.shader;
            var textures = new List<object>();
            int propertyCount = shader.GetPropertyCount();
            for (int i = 0; i < propertyCount && textures.Count < 12; i++)
            {
                if (shader.GetPropertyType(i) != ShaderPropertyType.Texture)
                {
                    continue;
                }
                string property = shader.GetPropertyName(i);
                var texture = material.GetTexture(property);
                if (texture)
                {
                    textures.Add(new Dictionary<string, object> { ["property"] = property, ["texture"] = TextureInfo(texture) });
                }
            }
            return new Dictionary<string, object>
            {
                ["name"] = material.name, ["asset"] = AssetPath(material), ["shader"] = shader.name,
                ["shaderAsset"] = AssetPath(shader), ["supported"] = shader.isSupported,
                ["issue"] = shader.name == "Hidden/InternalErrorShader" ? "errorShader" : shader.isSupported ? null : "unsupportedShader",
                ["renderQueue"] = material.renderQueue, ["passCount"] = material.passCount,
                ["passes"] = Enumerable.Range(0, Math.Min(16, material.passCount)).Select(material.GetPassName).ToArray(),
                ["textures"] = textures
            };
        }

        /// <summary>贴图快照只读取绑定和 GPU 格式，不拷贝像素或改变纹理导入设置。</summary>
        private static object TextureInfo(Texture texture)
        {
            return texture ? new Dictionary<string, object>
            {
                ["name"] = texture.name, ["asset"] = AssetPath(texture), ["width"] = texture.width,
                ["height"] = texture.height, ["graphicsFormat"] = texture.graphicsFormat.ToString(),
                ["dimension"] = texture.dimension.ToString(), ["mipCount"] = texture.mipmapCount
            } : null;
        }

        /// <summary>在 Editor 附带真实的工程资产路径。开发版 Player 只报告对象绑定。</summary>
        private static string AssetPath(UnityEngine.Object asset)
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.GetAssetPath(asset);
#else
            return null;
#endif
        }
    }
}
#endif