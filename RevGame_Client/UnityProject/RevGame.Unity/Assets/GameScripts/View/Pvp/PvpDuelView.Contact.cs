using RevGame.Pvp.Duel;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>把同一条已确认命中分给两席、爆点、声音和镜头。所有偏移在绘制时计算，绝不参与判伤。</summary>
    public sealed partial class PvpDuelView
    {
        /// <summary>黑方最近一次接触，离场或重连时清空。</summary>
        private ContactMotion _firstContact;
        /// <summary>白方独立保存反应，互击时两席都能受击。</summary>
        private ContactMotion _secondContact;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>实际交给两席的最近一次停顿时长，单位为毫秒。追帧补播不延长动作。</summary>
        internal int ContactHoldMsForCheck { get; private set; }
        /// <summary>触发过接触的动作位图。第零至第五位依次对应原生动作一至六。</summary>
        internal int ContactActionsForCheck { get; private set; }
#endif

        /// <summary>每席只保留一段短反应。下一击直接接管，不排队，也不为每次命中创建补间或回调。</summary>
        private struct ContactMotion
        {
            /// <summary>开始绘制的非缩放秒数，与闪芯、声源使用同一渲染帧。</summary>
            private float _started;
            /// <summary>固定接触位置和原画的秒数。</summary>
            private float _hold;
            /// <summary>整段反应时长，零表示已收尾。</summary>
            private float _duration;
            /// <summary>攻击方原动作编号，用来在取消接段时立即交还姿态。</summary>
            private int _action;
            /// <summary>受击方才有带方向的退让距离，单位为舞台像素。</summary>
            private float _recoil;
            /// <summary>接触当帧的绘制位置，不回写本机预测和远端插值。</summary>
            private Vector2 _point;

            /// <summary>以本次接触帧为起点。旧事件只保留短促反馈，不把新动作拉回过去。</summary>
            internal ContactMotion(Vector2 point, int action, float recoil, float hold)
            {
                _point = point;
                _action = action;
                _recoil = recoil;
                _hold = hold;
                _started = Time.unscaledTime;
                _duration = hold + .098f + Mathf.Abs(recoil) * .002f;
            }

            /// <summary>先顿住，再沿来力方向小幅退让并回稳。返回值只控制动画器本次采样。</summary>
            internal bool Sample(Image image, int action, int stun, int health, ref Vector2 position)
            {
                if (_duration == 0)
                {
                    return false;
                }
                float age = Time.unscaledTime - _started;
                bool victim = _recoil != 0;
                // 下一招、硬直结束和大跨度网络校正优先，避免残留后坐力把已起跳的角色拖回地面。
                bool changed = victim ? stun == 0 && health > 0 : action != _action || stun > 0;
                if (age >= _duration || changed || (position - _point).sqrMagnitude > CorrectionSnapDistance * CorrectionSnapDistance)
                {
                    _duration = 0;
                    image.color = Color.white;
                    return false;
                }

                float release = Mathf.InverseLerp(_hold, _duration, age);
                if (_hold > 0)
                {
                    position = Vector2.Lerp(_point, position, Mathf.SmoothStep(0, 1, release * 2.6f));
                }
                if (victim)
                {
                    // 第一个四分之一行程迅速后撤，剩余时间平滑回到真实位置。场边禁止穿过结界。
                    float recoil = release * (1 - release) * (1 - release) * (1 - release) * 9.48f;
                    float limit = DuelConfig.ArenaExtent * ArenaScale;
                    position.x = Mathf.Clamp(position.x + _recoil * recoil, -limit, limit);
                    float tint = GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash)
                        ? (.36f + Mathf.Abs(_recoil) * .021f) * Mathf.Clamp01(1 - age / (_duration * .8f)) : 0;
                    image.color = Color.Lerp(Color.white, new Color(1, .35f, .22f), tint);
                }
                return age < _hold;
            }
        }

        /// <summary>权威互击可能已经清掉双方动作，取上一帧动作还原来源。双方分别播声画，镜头只响应较重的一次。</summary>
        private void BeginContact(DuelSnapshot frame, DuelSnapshot previous, Vector2 first, Vector2 second, bool current)
        {
            float black = 0;
            float white = 0;
            if (frame.FirstHit != 0)
            {
                int action = frame.FirstAction != 0 ? frame.FirstAction : Mathf.Max(1, previous.FirstAction);
                black = Strike(0, action, frame.FirstFacing, second, action == 4 && previous.SecondMark > 1 && frame.SecondMark == 0);
            }
            if (frame.SecondHit != 0)
            {
                int action = frame.SecondAction != 0 ? frame.SecondAction : Mathf.Max(1, previous.SecondAction);
                white = Strike(1, action, frame.SecondFacing, first, action == 4 && previous.FirstMark > 1 && frame.FirstMark == 0);
            }
            // 轻扫约两张 60 Hz 画面，收尾旋踢约四张，大招约六张。补帧仍播命中声和火花。
            float force = Mathf.Max(black, white);
            float hold = current ? .018f + force * .005f : 0;
            First.color = Second.color = Color.white;
            _firstContact = new ContactMotion(first, frame.FirstAction, white * frame.SecondFacing * 1.7f, hold);
            _secondContact = new ContactMotion(second, frame.SecondAction, black * frame.FirstFacing * 1.7f, hold);
            CameraRig.Kick(force, black > white ? frame.FirstFacing : white > black ? frame.SecondFacing : 0);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ContactHoldMsForCheck = Mathf.RoundToInt(hold * 1000);
#endif
        }

        /// <summary>按低扫、二踢、旋踢、法术、引爆和大招分配冲击像素。数值只调表现，不改变伤害或出招窗口。</summary>
        private float Strike(int seat, int action, int facing, Vector2 target, bool detonated)
        {
            Effects.Hit(seat, action, facing, target, detonated);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ContactActionsForCheck |= 1 << (action - 1);
#endif
            return action switch
            {
                1 => 3f,
                5 => 5f,
                6 => 9f,
                2 => 7f,
                4 => detonated ? 13f : 9f,
                3 => 16f,
                _ => 3f
            };
        }

        /// <summary>回收本场接触偏移和短时着色。重连恢复基线后从新位置开始绘制。</summary>
        private void ResetContact()
        {
            _firstContact = _secondContact = default;
            if (First != null && Second != null)
            {
                First.color = Second.color = Color.white;
            }
            if (CameraRig != null)
            {
                CameraRig.Kick(0, 0);
            }
        }
    }
}
