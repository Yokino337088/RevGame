using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>奖励袋专用网格。静置时只由着色器转动光轴，手势变化和撕开期间才重算顶点。</summary>
    internal sealed class RewardFoilSurface : RawImage
    {
        /// <summary>以袋宽为基准的横向分段数，封条也沿用同一密度。</summary>
        private const int Columns = 22;
        /// <summary>当前手指相对袋心的位置，向下为正。</summary>
        private Vector2 _tilt;
        /// <summary>按下时袋面形变的强度。</summary>
        private float _pressure;
        /// <summary>零为密封，超过零时开始分离顶部压纹。</summary>
        private float _tear;

        /// <summary>改变姿态时统一标记重建，已经回正的袋子无需继续提交。</summary>
        internal void Pose(Vector2 tilt, float pressure, float tear)
        {
            if (tilt == _tilt && pressure == _pressure && tear == _tear)
            {
                return;
            }
            _tilt = tilt;
            _pressure = pressure;
            _tear = tear;
            SetVerticesDirty();
        }

        /// <summary>封条只在飞离时补画，主体和封条的实际边界由同一个片元裁切式确定。</summary>
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            DrawSection(vh, false);
            if (_tear > 0 && _tear < 1)
            {
                DrawSection(vh, true);
            }
        }

        /// <summary>从上往下铺设三角形。单独旋转封条，不用另一张图片，也不移动按钮的点击范围。</summary>
        private void DrawSection(VertexHelper vh, bool lid)
        {
            int rows = lid ? 5 : 36;
            float lift = Mathf.SmoothStep(0, 1, _tear);
            Quaternion roll = Quaternion.Euler(0, 0, -28 * lift);
            Color32 tint = color;
            for (int j = 0; j <= rows; j++)
            {
                float v = j / 36f;
                float y = 2 * v - 1;
                float seal = Mathf.Clamp01((Mathf.Abs(y) - .74f) * 9);
                for (int i = 0; i <= Columns; i++)
                {
                    float u = (float)i / Columns;
                    float x = 2 * u - 1;
                    var delta = new Vector2(x - _tilt.x, (y - _tilt.y) * 1.64f);
                    float dent = _pressure * Mathf.Max(0, 1 - 4 * delta.sqrMagnitude);
                    float curve = (1 - x * x) * (1 - seal);
                    float depth = 22 * curve - 13 * dent;
                    // 控制透视量，让纸面说明仍落在自己的底板中。
                    float perspective = 1 + .026f * (x * _tilt.x + y * _tilt.y);
                    var pos = new Vector3(x * (214 - 5 * curve) - 7 * delta.x * dent - depth * _tilt.x * .22f,
                        -350 * y + 4 * delta.y * dent + depth * _tilt.y * .18f, 0) * perspective;
                    if (lid)
                    {
                        pos = roll * (pos - Vector3.up * 310) + new Vector3(105 * lift, 310 + 244 * lift);
                    }
                    int index = vh.currentVertCount;
                    vh.AddVert(pos, tint, new Vector2(u + (lid ? 2 : 0), v));
                    if (i > 0 && j > 0)
                    {
                        int prev = index - Columns - 1;
                        vh.AddTriangle(prev - 1, prev, index);
                        vh.AddTriangle(prev - 1, index, index - 1);
                    }
                }
            }
        }
    }
}
