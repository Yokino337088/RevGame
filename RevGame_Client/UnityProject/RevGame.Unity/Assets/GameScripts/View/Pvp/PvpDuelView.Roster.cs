using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>决斗双方共用鸦鸦原画，席位箭头随各自绘制点更新，避开头顶的鸦印。</summary>
    public sealed partial class PvpDuelView
    {
        /// <summary>黑方席位徽记，随决斗场景销毁。</summary>
        private RectTransform _blackBadge;
        /// <summary>白方席位徽记，随决斗场景销毁。</summary>
        private RectTransform _whiteBadge;

        /// <summary>跟随 HUD 租约使用专用席位底图，文字颜色与双方生命条一致。</summary>
        private void BuildMirrorBadges()
        {
            _blackBadge = BuildMirrorBadge(First, "1P", new Color32(145, 255, 235, 255));
            _whiteBadge = BuildMirrorBadge(Second, "2P", new Color32(255, 218, 151, 255));
        }

        /// <summary>将铭牌放在角色的同级，保留舞台镜头运动和正向排版。</summary>
        private RectTransform BuildMirrorBadge(Image actor, string label, Color color)
        {
            var node = new GameObject(label, typeof(RectTransform), typeof(Image));
            var badge = (RectTransform)node.transform;
            badge.SetParent(actor.transform.parent, false);
            badge.anchorMin = actor.rectTransform.anchorMin;
            badge.anchorMax = actor.rectTransform.anchorMax;
            badge.sizeDelta = new Vector2(80, 48);
            var background = node.GetComponent<Image>();
            background.sprite = label == "1P" ? HudPanel.SeatFrame : HudPanel.PeachSeat;
            background.raycastTarget = false;
            var text = new GameObject("Seat", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(badge, false);
            text.rectTransform.sizeDelta = badge.sizeDelta;
            text.rectTransform.anchoredPosition = Vector2.up * 4;
            text.font = HudPanel.FirstName.font;
            text.fontSize = 19;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.raycastTarget = false;
            text.text = label;
            return badge;
        }

        /// <summary>标记跟随各自动作锚点，维持屏幕字号。近景让开旋踢的火花和鸦宴俯冲线。</summary>
        private void PaintMirrorBadges(int firstMark, int secondMark)
        {
            if (_blackBadge == null)
            {
                return;
            }
            Vector2 first = First.rectTransform.anchoredPosition;
            Vector2 second = Second.rectTransform.anchoredPosition;
            float scale = CameraRig.PresentationScale;
            float side = first.x <= second.x ? 1 : -1;
            float separation = Mathf.Abs(first.x - second.x);
            float shift = Mathf.Max(0, 84 / scale - separation) * .5f;
            bool close = separation < 96 && (firstMark > 0 || secondMark > 0);
            bool firstAttacks = _shotAction > 0;
            float reach = Mathf.Abs(_shotAction) == 3 ? 156 : 88;
            // 取景层会改变比例，铭牌保留设计稿的 80×48 画布。带印一席再上移，避免盖住鸦眼。
            Vector3 size = new Vector3(1 / scale, 1 / scale, 1);
            _blackBadge.localScale = _whiteBadge.localScale = size;
            _blackBadge.anchoredPosition = first + Offset(firstAttacks, close || firstMark > 0, -side);
            _whiteBadge.anchoredPosition = second + Offset(!firstAttacks, close || secondMark > 0, side);

            // 这里的位移是相对画稿主角中心的偏移，反向出手时按所在一侧镜像。
            Vector2 Offset(bool attacker, bool marked, float direction)
            {
                float x = Mathf.Max(shift, _shot.Weight * (attacker ? 27 : reach) / scale);
                float artScale = Mathf.Abs(_shotAction) == 3 ? 1.17f : 1.24f;
                float badgeHeight = (835 - (attacker ? 361 : 323)) / artScale - 204;
                float y = Mathf.Lerp(190, badgeHeight, _shot.Weight);
                if (marked)
                {
                    y = Mathf.Max(270, y);
                }
                return new Vector2(direction * x, y);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 只读显示证据；测试不能用该入口造出选角结果。
        internal bool HasMirrorBadges => _blackBadge != null && _whiteBadge != null;
#endif
    }
}
