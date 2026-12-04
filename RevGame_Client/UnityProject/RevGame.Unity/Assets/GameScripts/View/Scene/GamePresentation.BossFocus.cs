using UnityEngine;

namespace RevGame.View
{
    public sealed partial class GamePresentation
    {
        private Vector3 _bossFocusPosition;
        private float _bossFocusSize, _bossFocusBlend;
        /// <summary>六章镜头的横移、升降和镜头远近，以原画尺寸为单位。顺序为星剑、日翼、潮眼、双牙、冰冠、圣门。</summary>
        private static readonly Vector3[] ChapterShots =
        {
            new Vector3(-.21f, -.12f, .88f), new Vector3(.02f, -.24f, .95f),
            new Vector3(.23f, -.04f, 1.02f), new Vector3(-.27f, .07f, .88f),
            new Vector3(.05f, .23f, 1.03f), new Vector3(0f, -.28f, 1.10f)
        };

        /// <summary>从宽景移向主将，入场在原画显现时归中，退场在碎裂后抽远。变化由主时间轴驱动。</summary>
        public void SetBossFocus(Vector3 position, int bodySize, float blend, int chapter, float progress, bool exiting)
        {
            Vector3 shot = ChapterShots[chapter - 1];
            float travel = Mathf.SmoothStep(0f, 1f, progress);
            float drift = exiting ? -travel * .75f : 1f - travel;
            float size = Mathf.Max(1.25f, bodySize * .83f);
            _bossFocusPosition = position + new Vector3(shot.x, shot.y, 0) * (drift * size);
            _bossFocusSize = size * (exiting ? Mathf.Lerp(shot.z, 1.23f, travel) : Mathf.Lerp(1.16f, shot.z, travel));
            _bossFocusBlend = Mathf.Clamp01(blend);
            FitCamera();
        }
        /// <summary>从已叠加震动的基础姿态计算本帧特写。调用者统一提交结果，避免同一帧先写基础姿态再覆盖。</summary>
        private void ApplyBossFocus(ref Vector3 position, ref float size)
        {
            if (_bossFocusBlend <= 0)
            {
                return;
            }
            Vector3 focus = new Vector3(_bossFocusPosition.x, _bossFocusPosition.y, position.z);
            position = Vector3.Lerp(position, focus, _bossFocusBlend);
            size = Mathf.Lerp(size, _bossFocusSize, _bossFocusBlend);
        }
        /// <summary>只读镜头门禁，供实际Play验证弹幕不会在特写中提前弹出。</summary>
        public bool IsBossCameraRestored
        {
            get
            {
                return _bossFocusBlend <= 0f;
            }
        }
        public void ClearBossFocus()
        {
            _bossFocusBlend = 0;

            if (boardCamera != null)
            {
                FitCamera();
            }
        }
    }
}
