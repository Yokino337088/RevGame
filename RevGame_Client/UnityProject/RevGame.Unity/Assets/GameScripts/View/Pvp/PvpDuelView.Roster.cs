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
        /// <summary>正常席位箭头的中心高度，单位为舞台设计像素。</summary>
        private const float BadgeHeight = 200;
        /// <summary>鸦眼位于角色上方两百像素，箭头让出印记半径和自身下沿。</summary>
        private const float MarkedBadgeHeight = 288;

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
            background.sprite = HudPanel.SeatFrame;
            background.raycastTarget = false;
            var text = new GameObject("Seat", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(badge, false);
            text.rectTransform.sizeDelta = badge.sizeDelta;
            text.rectTransform.anchoredPosition = Vector2.up * 7;
            text.font = HudPanel.FirstName.font;
            text.fontSize = 19;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.raycastTarget = false;
            text.text = label;
            return badge;
        }

        /// <summary>近身接触时将两枚箭头向外分开。任一方带印且贴身时，两枚箭头一起让出鸦眼位置。</summary>
        private void PaintMirrorBadges(int firstMark, int secondMark)
        {
            if (_blackBadge == null)
            {
                return;
            }
            Vector2 first = First.rectTransform.anchoredPosition;
            Vector2 second = Second.rectTransform.anchoredPosition;
            float separation = Mathf.Abs(first.x - second.x);
            float shift = Mathf.Max(0, 84 - separation) * .5f * (first.x > second.x ? -1 : 1);
            bool close = separation < 96 && (firstMark > 0 || secondMark > 0);
            _blackBadge.anchoredPosition = first + new Vector2(-shift, close || firstMark > 0 ? MarkedBadgeHeight : BadgeHeight);
            _whiteBadge.anchoredPosition = second + new Vector2(shift, close || secondMark > 0 ? MarkedBadgeHeight : BadgeHeight);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 只读显示证据；测试不能用该入口造出选角结果。
        internal bool HasMirrorBadges => _blackBadge != null && _whiteBadge != null;
#endif
    }
}
