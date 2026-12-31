using System;

namespace RevGame.Pvp.Duel
{
    /// <summary>本地白方的连招决策。只读已封帧快照，按真实起手推进连段，最后仍由双方完整输入帧判定。</summary>
    internal sealed class DuelComputerBrain
    {
        /// <summary>列出本模块用步骤区分的各个取值。</summary>
        private enum Step
        {
            /// <summary>表示步骤的接近取值。</summary>
            Approach,
            /// <summary>表示步骤的跟随上方取值。</summary>
            FollowUp,
            /// <summary>表示步骤的技能取值。</summary>
            Skill,
            /// <summary>表示步骤的完成取值。</summary>
            Finish
        }

        // 相同起手帧可能被多次读取。每个已执行招式只推进一次连招。
        private int _lastStart = -1;
        /// <summary>保存步骤，供本模块读取。</summary>
        private Step _step;
        // 两轮交替选不同技能，能量和命中距离不合适时允许降级。
        private int _preferredSkill = 2;
        // 每次真正开始低扫才推进选路。头两条保留原先的技能交替，随后试用两条新分支。
        private int _chainRoute = 3;

        /// <summary>按本席真实起手和距离挑选接段。新招与旧招共用原生请求掩码和能量门槛。</summary>
        internal int Choose(DuelSnapshot state, bool yaya)
        {
            ObserveAction(state);
            int offset = state.FirstX - state.SecondX;
            int gap = Math.Abs(offset);
            bool inReach = gap <= DuelConfig.ActionRange(yaya, 1);
            if (state.Result != 0 || state.SecondStun > 0)
            {
                return 0;
            }
            // 取消窗口由原生掩码决定。技能被打断或落空时回到普攻，避免远处反复丢大招。
            if (_step == Step.Finish && state.SecondAction is (2 or 4 or DuelCorePipe.RisingFeatherAction) && state.SecondCombo > 0 &&
                CanCast(state, yaya, 3, gap))
            {
                return 3 << 2;
            }
            if (_step == Step.Skill || (_step == Step.FollowUp && !inReach))
            {
                if (_chainRoute == 2 && state.SecondAction == 5 && CanCast(state, yaya, DuelCorePipe.SinkKickRequest, gap))
                {
                    return DuelCorePipe.SinkKickRequest << 2;
                }
                if (_chainRoute == 3 && state.SecondAction == 5 && inReach && state.CanTakeAction(false, 1))
                {
                    // 挑羽的派生必须先由第三段普攻真实起手，保留旋踢自己的命中窗口。
                    return 1 << 2;
                }
                if (_chainRoute == 3 && state.SecondAction == 6 && CanCast(state, yaya, DuelCorePipe.RisingFeatherRequest, gap))
                {
                    return DuelCorePipe.RisingFeatherRequest << 2;
                }
                int first = _preferredSkill;
                int second = first == 2 ? 4 : 2;
                if (CanCast(state, yaya, first, gap))
                {
                    return first << 2;
                }
                if (CanCast(state, yaya, second, gap))
                {
                    return second << 2;
                }
            }
            // 技能或大招的收势结束才重新近身。能量不足时继续打普攻来恢复。
            return inReach ? (state.CanTakeAction(false, 1) ? 1 << 2 : 0) : offset < 0 ? 1 : 2;
        }

        /// <summary>用实际动作号读命中距离和消耗，用请求槽查下一帧资格。</summary>
        private static bool CanCast(DuelSnapshot state, bool yaya, int request, int distance)
        {
            int action = request switch
            {
                DuelCorePipe.SinkKickRequest => DuelCorePipe.SinkKickAction,
                DuelCorePipe.RisingFeatherRequest => DuelCorePipe.RisingFeatherAction,
                _ => request
            };
            return distance <= DuelConfig.ActionRange(yaya, action) && state.SecondEnergy >= DuelConfig.ActionCost(action) &&
                state.CanTakeAction(false, request);
        }

        /// <summary>用实际起手帧和动作推进本地对手的决策。如果输入未成功起手，选择状态不会提前改变。</summary>
        private void ObserveAction(DuelSnapshot state)
        {
            int start = state.Frame - state.SecondAge;
            if (state.SecondAction == 0 || start <= _lastStart)
            {
                return;
            }
            _lastStart = start;
            if (state.SecondAction == 1)
            {
                _chainRoute = (_chainRoute + 1) % 4;
            }
            _step = state.SecondAction switch
            {
                1 => Step.FollowUp,
                5 or 6 or DuelCorePipe.SinkKickAction => Step.Skill,
                2 or 4 or DuelCorePipe.RisingFeatherAction => Step.Finish,
                _ => Step.Approach
            };
            if (state.SecondAction is 2 or 4)
            {
                _preferredSkill = state.SecondAction == 2 ? 4 : 2;
            }
        }

        /// <summary>重新建局时清除上一局观察到的帧号和出招顺序。</summary>
        internal void Reset()
        {
            _lastStart = -1;
            _step = Step.Approach;
            _preferredSkill = 2;
            _chainRoute = 3;
        }
    }
}
