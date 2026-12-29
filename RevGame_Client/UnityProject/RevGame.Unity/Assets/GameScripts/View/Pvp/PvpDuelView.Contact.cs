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
        /// <summary>近身两席的有符号展示间距补偿，交叉或恢复移动时平滑收回。</summary>
        private float _poseSpread;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>实际交给两席的最近一次停顿时长，单位为毫秒。追帧补播不延长动作。</summary>
        internal int ContactHoldMsForCheck { get; private set; }
        /// <summary>触发过接触的动作位图。第零至第五位依次对应原生动作一至六。</summary>
        internal int ContactActionsForCheck { get; private set; }
#endif

        /// <summary>同高度贴身交锋时留出半个肩宽。朝向死区内延续上一拍左右顺序，只修改这一帧的显示副本。</summary>
        private bool SeparateDuelPoses(ref DuelSnapshot view, ref Vector2 first, ref Vector2 second)
        {
            const float spread = 84f;
            float distance = Mathf.Abs(view.SecondX - view.FirstX) * ArenaScale;
            bool engaged = distance < spread && Mathf.Abs(first.y - second.y) <= 67 &&
                (view.FirstAction != 0 || view.SecondAction != 0 || view.FirstStun != 0 || view.SecondStun != 0);
            if (engaged && distance < FacingHoldDistance && _firstDrawFacing == -_secondDrawFacing)
            {
                view.FirstFacing = _firstDrawFacing;
                view.SecondFacing = _secondDrawFacing;
            }
            float gap = second.x - first.x;
            float target = engaged ? view.FirstFacing * spread - gap : 0;
            _poseSpread = Mathf.MoveTowards(_poseSpread, target, 1300 * Time.unscaledDeltaTime);
            if (_poseSpread != 0)
            {
                // 在结界旁把剩余空间交给靠内一席，越过头顶或恢复走位时迅速还原。
                float half = (gap + _poseSpread) * .5f;
                float limit = Mathf.Max(0, DuelConfig.ArenaExtent * ArenaScale - Mathf.Abs(half));
                float center = Mathf.Clamp((first.x + second.x) * .5f, -limit, limit);
                first.x = center - half;
                second.x = center + half;
            }
            return engaged;
        }

        /// <summary>每次命中的表现数据。停顿按秒，方向按向右攻击存储，镜像时只反转横轴。</summary>
        private readonly struct StrikeProfile
        {
            /// <summary>攻击者定住接触图的秒数，零表示即时收势。</summary>
            internal readonly float AttackHold;
            /// <summary>受击者定住受力图的秒数，与规则硬直独立。</summary>
            internal readonly float HitHold;
            /// <summary>受击者相对确认点的最大表现偏移，单位为舞台像素。</summary>
            internal readonly Vector2 Recoil;
            /// <summary>镜头第一拍在画布上的位移，峰值也用于互击仲裁。</summary>
            internal readonly Vector2 Impulse;
            /// <summary>镜头冲击从推开到完全复位的秒数。</summary>
            internal readonly float ShakeSeconds;

            /// <summary>按设计稿毫秒数创建一次值类型记录，两个角色共读同一击的参数。</summary>
            internal StrikeProfile(int attackMs, int hitMs, Vector2 recoil, Vector2 impulse, int shakeMs)
            {
                AttackHold = attackMs * .001f;
                HitHold = hitMs * .001f;
                Recoil = recoil;
                Impulse = impulse;
                ShakeSeconds = shakeMs * .001f;
            }
        }

        /// <summary>每席只保留一段短反应。下一击直接接管，不排队，也不为每次命中创建补间或回调。</summary>
        private struct ContactMotion
        {
            /// <summary>开始绘制的非缩放秒数，与闪芯、声源使用同一渲染帧。</summary>
            private readonly float _started;
            /// <summary>固定接触位置和原画的秒数。</summary>
            private readonly float _hold;
            /// <summary>整段反应时长，零表示已收尾。</summary>
            private float _duration;
            /// <summary>攻击方原动作编号，用来在取消接段时立即交还姿态。</summary>
            private readonly int _action;
            /// <summary>本席接触时的绘制朝向，交叉换边后释放锁定。</summary>
            private readonly int _facing;
            /// <summary>受击方沿来力方向的退让向量，零向量表示本席为出招方。</summary>
            private readonly Vector2 _recoil;
            /// <summary>接触当帧的绘制位置，不回写本机预测和远端插值。</summary>
            private readonly Vector2 _point;

            /// <summary>互击时每席都按自己受到的那一击采样，避免轻击沿用对手的大招定姿。</summary>
            internal ContactMotion(Vector2 point, int action, int facing, int sourceFacing, StrikeProfile outgoing, StrikeProfile incoming)
            {
                _point = point;
                _action = action;
                _facing = facing;
                _recoil = new Vector2(incoming.Recoil.x * sourceFacing, incoming.Recoil.y);
                _hold = incoming.HitHold > 0 ? incoming.HitHold : outgoing.AttackHold;
                _started = Time.unscaledTime;
                _duration = _hold + .098f + incoming.Recoil.x * .002f;
            }

            /// <summary>返回是否仍固定攻击图。hitTime 是受击姿态的绝对采样秒数，负数交还普通动画时钟。</summary>
            internal bool Sample(Image image, int facing, int action, int stun, int health, ref Vector2 position, out float hitTime)
            {
                hitTime = -1;
                if (_duration == 0)
                {
                    return false;
                }
                float age = Time.unscaledTime - _started;
                bool victim = _recoil != Vector2.zero;
                bool changed = victim ? stun == 0 && health > 0 : action != _action || stun > 0;
                // 先释放旧定格，再交给预测和确认位置，换边或跳跃不会被上一招拖回。
                if (age >= _duration || changed || facing != _facing ||
                    (position - _point).sqrMagnitude > CorrectionSnapDistance * CorrectionSnapDistance)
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
                    // 首拍已看到收肩或抬头。重脚解除定姿后约 15 ms 进入大幅后仰。
                    hitTime = DuelActionTiming.HitPoseTime(_hold, age);
                    float recoil = release * (1 - release) * (1 - release) * (1 - release) * 9.48f;
                    float limit = DuelConfig.ArenaExtent * ArenaScale;
                    position += _recoil * recoil;
                    position.x = Mathf.Clamp(position.x, -limit, limit);
                    float tint = GameDisplaySettings.Budget.Enabled(RevVisualMute.Flash)
                        ? (.23f + Mathf.Abs(_recoil.x) * .012f) * Mathf.Clamp01(1 - age / .095f) : 0;
                    image.color = Color.Lerp(Color.white, new Color(1, .65f, .32f), tint);
                }
                return age < _hold;
            }
        }

        /// <summary>权威互击可能已清掉双方动作，取前一帧动作还原来源。两席分别播放，镜头选一次主冲击。</summary>
        private void BeginContact(DuelSnapshot frame, DuelSnapshot previous, Vector2 first, Vector2 second, bool current)
        {
            StrikeProfile black = default;
            StrikeProfile white = default;
            if (frame.FirstHit != 0)
            {
                int action = frame.FirstAction != 0 ? frame.FirstAction : Mathf.Max(1, previous.FirstAction);
                black = Strike(0, action, frame.FirstFacing, second, action == 4 && previous.SecondMark > 1 && frame.SecondMark == 0, current);
            }
            if (frame.SecondHit != 0)
            {
                int action = frame.SecondAction != 0 ? frame.SecondAction : Mathf.Max(1, previous.SecondAction);
                white = Strike(1, action, frame.SecondFacing, first, action == 4 && previous.FirstMark > 1 && frame.FirstMark == 0, current);
            }
            // 追帧可见短火花，绝不因为历史事件锁定新动作、叠加旧镜头。
            if (!current)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                ContactHoldMsForCheck = 0;
#endif
                return;
            }

            // 击倒只取确认胜负且生命归零的命中，超时、平局与免伤练习沿用普通反馈。
            bool knockout = (frame.Result == 1 && frame.SecondHealth == 0 && frame.FirstHit != 0) ||
                (frame.Result == 2 && frame.FirstHealth == 0 && frame.SecondHit != 0);
            if (knockout)
            {
                var finish = new StrikeProfile(70, 70, new Vector2(22, 7), new Vector2(14, -8), 220);
                if (frame.Result == 1)
                {
                    black = finish;
                }
                else
                {
                    white = finish;
                }
                Effects.PlayFinisher();
            }

            First.color = Second.color = Color.white;
            _firstContact = new ContactMotion(first, frame.FirstAction, frame.FirstFacing, frame.SecondFacing, black, white);
            _secondContact = new ContactMotion(second, frame.SecondAction, frame.SecondFacing, frame.FirstFacing, white, black);
            float blackStrength = black.Impulse.sqrMagnitude;
            float whiteStrength = white.Impulse.sqrMagnitude;
            StrikeProfile main = blackStrength >= whiteStrength ? black : white;
            int facing = blackStrength > whiteStrength ? frame.FirstFacing : whiteStrength > blackStrength ? frame.SecondFacing : 0;
            CameraRig.Kick(main.Impulse, facing, main.ShakeSeconds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ContactHoldMsForCheck = Mathf.RoundToInt(Mathf.Max(black.HitHold, white.HitHold) * 1000);
#endif
        }

        /// <summary>按本次招式挑选攻、受、镜头的独立节奏。鸦袭在旋踢之后回落，掠羽破印才触发重切。</summary>
        private StrikeProfile Strike(int seat, int action, int facing, Vector2 target, bool detonated, bool current)
        {
            Effects.Hit(seat, action, facing, target, detonated, current);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            ContactActionsForCheck |= 1 << (action - 1);
#endif
            return action switch
            {
                5 => new StrikeProfile(16, 24, new Vector2(6, 0), new Vector2(2, 0), 65),
                6 => new StrikeProfile(33, 40, new Vector2(16, 7), new Vector2(6.4f, 4.8f), 122),
                2 => new StrikeProfile(0, 24, new Vector2(4, 1), new Vector2(2, 0), 70),
                4 when detonated => new StrikeProfile(33, 48, new Vector2(17, 3), new Vector2(10, 1), 128),
                4 => new StrikeProfile(16, 30, new Vector2(9, 1), new Vector2(4, 0), 104),
                3 => new StrikeProfile(50, 67, new Vector2(19, -7), new Vector2(0, -13), 165),
                _ => new StrikeProfile(0, 16, new Vector2(3, 0), Vector2.zero, 0)
            };
        }

        /// <summary>重连恢复、离场时同步撤销受力、声画和镜头，防止旧帧在下一次播放中复活。</summary>
        private void ResetContact()
        {
            _firstContact = _secondContact = default;
            _poseSpread = 0;
            if (First != null && Second != null)
            {
                First.color = Second.color = Color.white;
            }
            if (CameraRig != null)
            {
                CameraRig.ResetKick();
            }
            if (Effects != null)
            {
                Effects.ResetPlayback();
            }
        }
    }
}
