// ============================================================
// RevShader.cs —— C# 到Shader参数的运行时门面。
//
// Renderer用参数覆盖保留共享材质，UI需要单独改材质时由宿主持有克隆。
// 参数发布由表现代码选择时间，框架负责复用入口和明确回收。
// ============================================================

using System;
using UnityEngine;

namespace Revolution
{
    /// <summary>在Unity主线程声明属性、绑定渲染器及创建自有材质。参数的意义由项目Shader与表现层决定。</summary>
    public static class RevShader
    {
        /// <summary>将Shader属性名转换为进程内的编号。在static readonly字段缓存，资产和存档仍记录属性名。</summary>
        public static int Id(string property)
        {
            if (string.IsNullOrWhiteSpace(property))
            {
                throw new ArgumentException("Shader属性名不能为空。", nameof(property));
            }

            return Shader.PropertyToID(property);
        }

        /// <summary>独占Renderer的参数槽并记下原来的参数。-1表示整Renderer。退出时由宿主或RevScope释放。</summary>
        public static RevShaderBinding Bind(Renderer renderer, int materialIndex = -1)
        {
            return new RevShaderBinding(renderer, materialIndex);
        }

        /// <summary>清空指定Renderer或材质槽的覆盖，使绘制重新使用其下层默认参数。仅由该槽的写入方调用。</summary>
        public static void ClearOverrides(Renderer renderer, int materialIndex = -1)
        {
            if (materialIndex == -1)
            {
                renderer.SetPropertyBlock(null);
            }
            else
            {
                renderer.SetPropertyBlock(null, materialIndex);
            }
        }

        /// <summary>为必须直接改材质的UI或绘制路径复制一次模板。使用方先解绑，再释放返回的租约。</summary>
        public static RevShaderMaterial OwnMaterial(Material template)
        {
            return new RevShaderMaterial(template);
        }
    }

    /// <summary>单个Runtime材质克隆的所有者。借出的Material由本租约销毁，模板的寿命仍由原资源宿主管理。</summary>
    public sealed class RevShaderMaterial : IDisposable
    {
        /// <summary>供宿主绑定和写入的材质。已释放时为null，宿主要在释放前移除所有渲染引用。</summary>
        public Material Material { get; private set; }

        /// <summary>确认模板存活，复制Shader与初值。克隆在绑定时创建一次，供后续重复调整。</summary>
        internal RevShaderMaterial(Material template)
        {
            if (template == null)
            {
                throw new ArgumentNullException(nameof(template));
            }

            Material = new Material(template);
        }

        /// <summary>结束对克隆的所有权。运行时交给Unity在安全时点销毁，编辑态即时回收，重复调用安全。</summary>
        public void Dispose()
        {
            Material owned = Material;
            Material = null;
            if (owned == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(owned);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(owned);
            }
        }
    }
}
