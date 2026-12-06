using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>只在入场时提交书本的透视网格。封皮和内页各用已有的贴图，最终读书仍由正式纸面负责。</summary>
    internal sealed class GameBookOpeningGraphic : MaskableGraphic
    {
        /// <summary>硬封面转到侧边的时刻。切换绘制次序时看不到厚封面跳到纸面上。</summary>
        internal const float CoverEdgeTime = .42f;
        /// <summary>硬封面完全汇入左侧书板的时刻，单位秒。</summary>
        internal const float CoverEnd = .83f;
        /// <summary>纸张沿书脊到页边的分段数，一个局部小网格即可表现折弧。</summary>
        private const int CurlSegments = 16;

        /// <summary>直接借用面板已有的封面或纸张贴图，不持有额外资源句柄。</summary>
        private Texture _texture;
        /// <summary>为真时只绘制硬封面，否则绘制书板、纸叠、翻页和阴影。</summary>
        private bool _binding;
        /// <summary>当前分镜秒数。图形重建时以这一份时间为准。</summary>
        private float _time;
        /// <summary>所有零件共用的视角，从偏俯视逐步回正。</summary>
        private Quaternion _view;
        /// <summary>书在安全阅读区内的比例，摊平时等于一。</summary>
        private float _scale;
        /// <summary>用面板宽高的比例表示书脊位移，闭合时让封面居中。</summary>
        private Vector2 _offset;
        /// <summary>最后摊平的进度，控制投影和书块厚度归位。</summary>
        private float _spread;

        /// <summary>由 uGUI 从绑定贴图创建纹理通道。</summary>
        public override Texture mainTexture => _texture == null ? s_WhiteTexture : _texture;

        /// <summary>装配绘制层后禁止它接管玩家点击。</summary>
        internal void Bind(Texture texture, bool binding)
        {
            _texture = texture;
            _binding = binding;
            raycastTarget = false;
            SetAllDirty();
        }

        /// <summary>记录同一个时钟的姿态，交给 Canvas 在当帧网格提交时出图。</summary>
        internal void Pose(float seconds)
        {
            _time = seconds;
            float arrive = GameBookOpening.Smooth(0f, .47f, seconds);
            _spread = GameBookOpening.Smooth(1.26f, GameBookOpening.Duration, seconds);
            float tilt = 1f - _spread;
            _view = Quaternion.Euler(
                Mathf.Lerp(-17f, -21f, arrive) * tilt,
                Mathf.Lerp(-9f, 5f, arrive) * tilt,
                Mathf.Lerp(-7f, -3f, arrive) * tilt);
            _scale = Mathf.Lerp(Mathf.Lerp(.67f, .745f, arrive), 1f, _spread);
            _offset = new Vector2(
                -.245f * (1f - GameBookOpening.Smooth(.20f, .73f, seconds)),
                Mathf.Lerp(-.046f, -.010f, arrive) * tilt);
            SetVerticesDirty();
        }

        /// <summary>按实际 Canvas 矩形出图，运行期只写 VertexHelper，摊平后宿主停用本节点。</summary>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f || _texture == null)
            {
                return;
            }

            if (_binding)
            {
                float turn = GameBookOpening.Smooth(.15f, .69f, _time);
                float angle = Mathf.PI * turn;
                float opacity = 1f - GameBookOpening.Smooth(.70f, CoverEnd, _time);
                float light = .71f + .29f * Mathf.Abs(Mathf.Cos(angle));
                AddSheet(mesh, rect, angle, 0f, .50f, 1f, .025f, new Rect(0f, 0f, 1f, 1f), light, opacity);
                return;
            }

            // 先画影和纸叠，再画书板。展开后的书板沿 UV 中线无缝拼回原有整幅纸纹。
            AddShadow(mesh, rect);
            float left = Mathf.PI * GameBookOpening.Smooth(.39f, .98f, _time);
            float right = -.12f * GameBookOpening.Smooth(.34f, .65f, _time) * (1f - _spread);
            AddStack(mesh, rect, right);
            AddSheet(mesh, rect, left, 0f, .50f, 1f, 0f, new Rect(.5f, 0f, -.5f, 1f), .79f + .21f * _spread);
            AddSheet(mesh, rect, right, 0f, .50f, 1f, 0f, new Rect(.5f, 0f, .5f, 1f), .92f + .08f * _spread);

            // 尚未抬起或已经落下的纸留在书块里。按纸叠次序提交正在空中交错的几张。
            for (int index = GameBookOpening.LeafCount - 1; index >= 0; index--)
            {
                float progress = GameBookOpening.LeafProgress(_time, index);
                if (progress <= 0f || progress >= 1f)
                {
                    continue;
                }
                float ease = GameBookOpening.Smooth(0f, 1f, progress);
                float lift = Mathf.Sin(Mathf.PI * progress);
                float radians = Mathf.Lerp(.04f, Mathf.PI - .055f, ease);
                float opacity = 1f - GameBookOpening.Smooth(.86f, 1f, progress);
                AddSheet(mesh, rect, radians, -(.94f - index * .07f) * lift,
                    .466f - index * .004f, .933f - index * .009f, .009f + index * .002f,
                    new Rect(.518f, .032f, .453f, .936f), .96f - .035f * index, opacity);
            }
        }

        /// <summary>用逐段弧长生成可弯的纸片。角度从右向左，两端渐变模拟纸纤维明暗。</summary>
        private void AddSheet(VertexHelper mesh, Rect rect, float angle, float bend, float width, float height,
            float depth, Rect uv, float light, float opacity = 1f)
        {
            int segments = Mathf.Abs(bend) < .001f ? 1 : CurlSegments;
            int first = mesh.currentVertCount;
            Color bottomLight = Color.Lerp(new Color(.90f, .88f, .84f), Color.white, _spread);
            for (int index = 0; index <= segments; index++)
            {
                float along = index / (float)segments;
                // 沿圆弧积分得到弦长和中点角，弯曲为零时自然退化成平板。
                float halfBend = bend * along * .5f;
                float length = width * along * (Mathf.Abs(halfBend) < .0001f ? 1f : Mathf.Sin(halfBend) / halfBend);
                float middle = angle + halfBend;
                float x = length * Mathf.Cos(middle);
                float z = depth + length * Mathf.Sin(middle);
                float shading = light * (1f - .32f * Mathf.Abs(bend) * (1f - Mathf.Abs(Mathf.Cos(angle + halfBend * 2f))));
                float u = uv.x + uv.width * along;
                AddVertex(mesh, Project(rect, x, -.5f * height, z),
                    new Color(shading * bottomLight.r, shading * bottomLight.g, shading * bottomLight.b, opacity), new Vector2(u, uv.y));
                AddVertex(mesh, Project(rect, x, .5f * height, z),
                    new Color(shading, shading, shading, opacity), new Vector2(u, uv.y + uv.height));
                if (index > 0)
                {
                    int vertex = first + index * 2;
                    mesh.AddTriangle(vertex - 2, vertex - 1, vertex);
                    mesh.AddTriangle(vertex, vertex - 1, vertex + 1);
                }
            }
        }

        /// <summary>三层纸边跟随右书板共用同一折角，摊平后自然汇入纸面纹理。</summary>
        private void AddStack(VertexHelper mesh, Rect rect, float angle)
        {
            float thickness = .031f * (1f - _spread);
            float x = Mathf.Cos(angle) * .493f;
            float depth = Mathf.Sin(angle) * .493f;
            for (int layer = 0; layer < 3; layer++)
            {
                float top = thickness * (-1f + (layer + 1) / 3f);
                float bottom = top - thickness / 3f;
                float light = .65f + layer * .09f;
                Color tint = new Color(light, light * .95f, light * .85f, 1f - _spread);
                Vector2 uv = new Vector2(.85f, .30f + layer * .045f);
                Vector2 a = Project(rect, 0f, -.492f, bottom);
                Vector2 b = Project(rect, x, -.492f, depth + bottom);
                Vector2 c = Project(rect, x, -.492f, depth + top);
                Vector2 d = Project(rect, 0f, -.492f, top);
                AddQuad(mesh, a, b, c, d, uv, tint);
                AddQuad(mesh, b, Project(rect, x, .492f, depth + bottom), Project(rect, x, .492f, depth + top), c, uv, tint);
            }
        }

        /// <summary>在书下画柔边接触影，让缩小的立体书在背景上有落点。</summary>
        private void AddShadow(VertexHelper mesh, Rect rect)
        {
            const int points = 24;
            float open = GameBookOpening.Smooth(.25f, .85f, _time);
            Vector2 center = rect.center + new Vector2(rect.width * (.245f + _offset.x) * (1f - open), -.18f * rect.height);
            float alpha = .58f * (1f - _spread);
            Vector2 uv = new Vector2(.7f, .3f);
            int start = mesh.currentVertCount;
            AddVertex(mesh, center, new Color(0f, 0f, 0f, alpha), uv);
            for (int index = 0; index <= points; index++)
            {
                float angle = Mathf.PI * 2f * index / points;
                Vector2 edge = new Vector2(
                    Mathf.Cos(angle) * rect.width * Mathf.Lerp(.26f, .49f, open),
                    Mathf.Sin(angle) * rect.height * .31f);
                AddVertex(mesh, center + edge, Color.clear, uv);
                if (index > 0)
                {
                    mesh.AddTriangle(start, start + index, start + index + 1);
                }
            }
        }

        /// <summary>把书宽、书高比例和朝向相机的深度投影到同一张 UI 矩形。</summary>
        private Vector2 Project(Rect rect, float x, float y, float depth)
        {
            // 压低朝向镜头的深度，给竖起的纸角留出 16:9 安全区边缘。
            Vector3 point = _view * new Vector3(x * rect.width, y * rect.height, depth * rect.width * .48f);
            float perspective = 1f / (1f - point.z / (rect.width * 1.98f));
            return rect.center + new Vector2(_offset.x * rect.width, _offset.y * rect.height) +
                new Vector2(point.x, point.y) * (_scale * perspective);
        }

        /// <summary>绘制厚度边，用现有纸纹取色并通过顶点颜色给出层次。</summary>
        private static void AddQuad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector2 uv, Color tint)
        {
            int first = mesh.currentVertCount;
            AddVertex(mesh, a, tint, uv);
            AddVertex(mesh, b, tint, uv);
            AddVertex(mesh, c, tint, uv);
            AddVertex(mesh, d, tint, uv);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }

        /// <summary>统一把投影坐标、顶点色和纹理区域提交给 uGUI。</summary>
        private static void AddVertex(VertexHelper mesh, Vector2 point, Color tint, Vector2 uv)
        {
            mesh.AddVert(new Vector3(point.x, point.y, 0f), tint, uv);
        }
    }
}
