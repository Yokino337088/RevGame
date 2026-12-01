// ============================================================
// RevShaderBlock.cs —— 可复用的Shader参数缓冲。
//
// Unity在提交时复制参数。绘制多个对象可以复用同一块缓冲，
// 写完同组值再提交，节省每次写一个属性就重新提交的开销。
// ============================================================

using UnityEngine;

namespace Revolution
{
    /// <summary>调用方持有的临时Shader参数集合。写入只改本缓冲，ApplyTo才提交给目标Renderer。</summary>
    public sealed class RevShaderBlock
    {
        /// <summary>首次实际读写时建立的Unity原生块。声明包装对象时允许还未进入组件的可调用阶段。</summary>
        private MaterialPropertyBlock _block;

        /// <summary>在主线程的首次实际写入或抓取时创建，随后复用。空缓冲的查询和清理保持零分配。</summary>
        private MaterialPropertyBlock LiveBlock => _block ??= new MaterialPropertyBlock();

        /// <summary>缓冲没有任何覆盖值时为true。通常用于绑定初始化和归还。</summary>
        public bool IsEmpty => _block == null || _block.isEmpty;

        /// <summary>清除缓冲中的数值和资源引用，已提交的Renderer保留它收到的副本。</summary>
        public void Clear()
        {
            _block?.Clear();
        }

        /// <summary>把目标当前的原生覆盖复制到缓冲。-1表示Renderer级，否则读取合法的材质槽下标。</summary>
        public void ReadFrom(Renderer renderer, int materialIndex = -1)
        {
            if (materialIndex == -1)
            {
                renderer.GetPropertyBlock(LiveBlock);
            }
            else
            {
                renderer.GetPropertyBlock(LiveBlock, materialIndex);
            }
        }

        /// <summary>提交当前整份缓冲到存活的Renderer。-1表示Renderer级，否则传其合法材质槽。调用方掌握该槽的写权。</summary>
        public void ApplyTo(Renderer renderer, int materialIndex = -1)
        {
            if (materialIndex == -1)
            {
                renderer.SetPropertyBlock(_block);
            }
            else
            {
                renderer.SetPropertyBlock(_block, materialIndex);
            }
        }

        /// <summary>写入Float或Range属性。合法范围、单位和默认值由Shader与表现层约定。</summary>
        public void SetFloat(int id, float value)
        {
            LiveBlock.SetFloat(id, value);
        }

        /// <summary>写入ShaderLab Integer对应的整数属性。以Float存储的旧Int属性使用SetFloat。</summary>
        public void SetInteger(int id, int value)
        {
            LiveBlock.SetInteger(id, value);
        }

        /// <summary>按Unity的颜色属性语义写入Color。装载数值而非颜色时使用SetVector。</summary>
        public void SetColor(int id, Color value)
        {
            LiveBlock.SetColor(id, value);
        }

        /// <summary>写入四个数值分量，适合UV矩形、方向和混合权重。</summary>
        public void SetVector(int id, Vector4 value)
        {
            LiveBlock.SetVector(id, value);
        }

        /// <summary>写入坐标变换矩阵，矩阵空间由写入方与Shader共同约定。</summary>
        public void SetMatrix(int id, Matrix4x4 value)
        {
            LiveBlock.SetMatrix(id, value);
        }

        /// <summary>借用一张存活的纹理。先清除实际绘制引用，再由原所有者释放纹理。</summary>
        public void SetTexture(int id, Texture value)
        {
            LiveBlock.SetTexture(id, value);
        }

        /// <summary>检查缓冲是否有这个Float属性。需区分未覆盖和明确写入0时先调用它。</summary>
        public bool HasFloat(int id)
        {
            return _block != null && _block.HasFloat(id);
        }

        /// <summary>读取缓冲中Float的当前值。需要目标实际覆盖时，先用单独缓冲ReadFrom。</summary>
        public float GetFloat(int id)
        {
            return _block?.GetFloat(id) ?? 0f;
        }
    }
}
