using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>区分擂台原色序列帧与程序技能画布，图集 UV 始终沿用 Image 的打包结果。</summary>
    public sealed class DuelCastReveal : BaseMeshEffect
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>已生成真实顶点的腿法接触类型。低扫、二踢、旋踢分别占最低三位。</summary>
        internal int ContactMask { get; private set; }
        /// <summary>本次接触的首批顶点提交帧号，供录制端对比音频输出。</summary>
        internal int ContactFrame { get; private set; } = -1;
        /// <summary>只在首次绘制有效网格后转入已显示掩码；被取消的图片没有记录。</summary>
        private int _pendingMask;

        /// <summary>每次确实命中后等待新图层出网格，空挥不调用。</summary>
        internal void ObserveContact(int action)
        {
            _pendingMask = action switch { 1 => 1, 5 => 2, 6 => 4, _ => 0 };
            graphic.SetVerticesDirty();
        }
#endif

        /// <summary>腿法前后层已有完整光效，把材质切到原色分支，保留 Image 生成的实际图集 UV。</summary>
        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount == 0)
            {
                return;
            }
            var vertex = UIVertex.simpleVert;
            for (int index = 0; index < mesh.currentVertCount; index++)
            {
                mesh.PopulateUIVertex(ref vertex, index);
                vertex.uv1 = new Vector4(0, 0, 1, -1);
                mesh.SetUIVertex(vertex, index);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_pendingMask != 0)
            {
                ContactMask |= _pendingMask;
                ContactFrame = Time.frameCount;
                _pendingMask = 0;
            }
#endif
        }
    }
}
