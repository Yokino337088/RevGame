using UnityEngine;

namespace RevGame.View
{
    /// <summary>本部分集中实现游戏表现中的首领焦点相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class GamePresentation
    {
        /// <summary>保存首领焦点位置，供场景表现读取。</summary>
        private Vector3 _bossFocusPosition;
        /// <summary>保存首领焦点尺寸，供场景表现读取；保存首领焦点混合，供场景表现读取。</summary>
        private float _bossFocusSize, _bossFocusBlend;
        /// <summary>本次镜头接手前的世界旋转，用于在结束、中断或换场时精确还原。</summary>
        private Quaternion _beforePortraitRotation;
        /// <summary>只有演出持有镜头时才写横滚，普通对局继续使用原机位。</summary>
        private bool _ownsPortraitRotation;
        /// <summary>本帧实际横滚角，背景按它计算覆盖范围，避免旋转时露出黑角。</summary>
        private float _portraitRoll;
        /// <summary>当前相机接管的战斗读数组，结束时恢复原透明度。</summary>
        private RevGame.UI.BattleHudPanel _portraitHud;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>取样接口读取实际出图相机；镜头位置、尺寸与横滚都以本帧提交的值为准。</summary>
        internal Camera PortraitCamera => boardCamera;
        /// <summary>这轮相机实际跨过的剪接点数，开始新的入场或退场时清零。</summary>
        internal int ObservedPortraitCuts { get; private set; }
        /// <summary>最近一次切镜前后，实绘相机的世界位置与正交半径变化量之和。</summary>
        internal float LastPortraitJump { get; private set; }
        /// <summary>最近一次切镜前后的真实横滚差，以度计。</summary>
        internal float LastPortraitRollJump { get; private set; }
        /// <summary>上一帧取景的实镜编号，只有编号变更时比较实测机位。</summary>
        private int _measuredPortraitShot;
#endif

        /// <summary>从宽景移向主将，入场在原画显现时归中，退场在碎裂后抽远。变化由主时间轴驱动。</summary>
        public void SetBossFocus(Vector3 position, int bodySize, float blend, int chapter, float progress, bool exiting)
        {
            Vector4 shot = BossPortraitShot.Sample(chapter, exiting, progress);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            Camera measured = boardCamera;
            Vector3 previous = measured == null ? Vector3.zero : measured.transform.position;
            float previousSize = measured == null ? 0f : measured.orthographicSize;
            float previousRoll = measured == null ? 0f : measured.transform.eulerAngles.z;
            int shotNumber = (int)BossPortraitShot.Montage(chapter, exiting, progress).x;
            if (!_ownsPortraitRotation)
            {
                _measuredPortraitShot = 0;
                ObservedPortraitCuts = 0;
                LastPortraitJump = 0;
                LastPortraitRollJump = 0;
            }
#endif
            float size = Mathf.Max(1.25f, bodySize * .83f);
            _bossFocusPosition = position + new Vector3(shot.x, shot.y, 0) * size;
            _bossFocusSize = size * shot.z;
            _bossFocusBlend = Mathf.Clamp01(blend);
            if (!_ownsPortraitRotation && boardCamera != null)
            {
                _beforePortraitRotation = boardCamera.transform.rotation;
                _portraitHud = Revolution.RevUI.Get<RevGame.UI.BattleHudPanel>();
                _ownsPortraitRotation = true;
            }
            _portraitRoll = shot.w * _bossFocusBlend;
            if (_portraitHud != null)
            {
                _portraitHud.SetPortraitBlend(_bossFocusBlend);
            }
            FitCamera();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (measured != null && _measuredPortraitShot > 0 && shotNumber > _measuredPortraitShot)
            {
                LastPortraitJump = Vector3.Distance(previous, measured.transform.position) + Mathf.Abs(previousSize - measured.orthographicSize);
                LastPortraitRollJump = Mathf.Abs(Mathf.DeltaAngle(previousRoll, measured.transform.eulerAngles.z));
                if (LastPortraitJump > .05f || LastPortraitRollJump > 2f)
                {
                    ObservedPortraitCuts++;
                }
            }
            _measuredPortraitShot = shotNumber;
#endif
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
        /// <summary>交还世界旋转，立即重算原棋盘的布局。重复清理不改动其它相机的姿态。</summary>
        public void ClearBossFocus()
        {
            _bossFocusBlend = 0;
            _portraitRoll = 0;
            if (_ownsPortraitRotation && boardCamera != null)
            {
                boardCamera.transform.rotation = _beforePortraitRotation;
            }
            _ownsPortraitRotation = false;
            if (_portraitHud != null)
            {
                _portraitHud.SetPortraitBlend(0f);
                _portraitHud = null;
            }

            if (boardCamera != null)
            {
                FitCamera();
            }
        }
    }
}
