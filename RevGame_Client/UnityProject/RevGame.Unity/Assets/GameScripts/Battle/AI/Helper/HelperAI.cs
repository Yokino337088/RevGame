using System;
using Revolution;

namespace RevGame.Battle
{
    /// <summary>帮手重量级状态机：充能等待、爬行、弹幕、持续激光、停战。状态时钟由固定模拟步驱动。</summary>
    public enum HelperAIState
    {
        /// <summary>表示通关辅助角色 AI 状态的蓄力取值。</summary>
        Charge,
        // 表示通关辅助角色 AI 状态的爬行取值。
        Crawl,
        // 表示通关辅助角色 AI 状态的弹幕取值。
        Barrage,
        // 表示通关辅助角色 AI 状态的光束取值。
        Beam,
        // 表示通关辅助角色 AI 状态的风暴取值。
        Storm,
        // 表示通关辅助角色 AI 状态的停歇取值。
        Rest
    }
    /// <summary>状态只读感知，并通过宿主的原子动作提交；不碰UI、占格或历史积分存储。</summary>
    public interface IHelperAIOwner : RevIHeavyFSMOwner
    {
        /// <summary>标记当前战术决策是否允许可战斗。</summary>
        bool CanFight
        {
            get;
        }
        /// <summary>标记是否具备目标。</summary>
        bool HasTarget
        {
            get;
        }
        /// <summary>跟踪战术决策的光束正在运行是否成立。</summary>
        bool BeamRunning
        {
            get;
        }
        /// <summary>标记当前战术决策是否允许可光束。</summary>
        bool CanBeam
        {
            get;
        }
        /// <summary>跟踪战术决策的移动到期是否成立。</summary>
        bool MoveDue
        {
            get;
        }
        /// <summary>跟踪战术决策的发射到期是否成立。</summary>
        bool ShotDue
        {
            get;
        }
        /// <summary>仅剩少量真实玩家棋子时启动；全灭和结算由CanFight优先阻止。</summary>
        bool StormActive
        {
            get;
        }
        /// <summary>执行爬行，处理本次战术决策操作。</summary>
        void Crawl();
        /// <summary>执行弹幕，处理本次战术决策操作。</summary>
        void Barrage();
        /// <summary>执行光束，处理本次战术决策操作。</summary>
        void Beam(float seconds);
        /// <summary>执行风暴，处理本次战术决策操作。</summary>
        void Storm(float seconds);
    }
    /// <summary>BattleService拥有唯一机器；换回合Dispose重建，退出后不会留旧目标引用。</summary>
    public sealed class HelperAI : IDisposable
    {
        /// <summary>保存状态机，供战术决策读取。</summary>
        private readonly RevHeavyFSM<HelperAIState, IHelperAIOwner> _machine;
        /// <summary>沿用当前状态编号作为当前状态，从同一处读取该值。</summary>
        public HelperAIState State => _machine.CurrentStateType;
        /// <summary>用给定的所有者建立通关辅助角色 AI 的初始状态。</summary>
        public HelperAI(IHelperAIOwner owner)
        {
            _machine = new RevHeavyFSM<HelperAIState, IHelperAIOwner>(owner);
            foreach (HelperAIState state in Enum.GetValues(typeof(HelperAIState)))
            {
                _machine.AddState(state, new StateNode(_machine, state));
            }
            _machine.ChangeState(HelperAIState.Charge, "帮手进入本回合");
        }
        /// <summary>推进当前战术决策。</summary>
        public void Tick(float seconds)
        {
            _machine.UpdateState(seconds);
        }
        /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
        public void Dispose()
        {
            _machine.Dispose();
        }
        /// <summary>只在OnUpdate切状态；OnEnter/OnExit不重入。每步最多一个动作，避免追帧时瞬间无限发射。</summary>
        private sealed class StateNode : RevHeavyFSMState<HelperAIState, IHelperAIOwner>
        {
            /// <summary>记录状态节点采用的分类，供后续分支选择。</summary>
            private readonly HelperAIState _kind;
            /// <summary>沿用种类作为当前状态编号，从同一处读取该值。</summary>
            public override HelperAIState StateType => _kind;
            /// <summary>用给定的通关辅助角色 AI 状态、状态机、种类建立状态节点的初始状态。</summary>
            public StateNode(RevHeavyFSM<HelperAIState, IHelperAIOwner> machine, HelperAIState kind) : base(machine) { _kind = kind; }
            /// <summary>由宿主按帧调用，用本帧增量推进当前状态。</summary>
            public override void OnUpdate(float seconds)
            {
                HelperAIState next = !Owner.CanFight ? HelperAIState.Rest
                    : !Owner.HasTarget ? HelperAIState.Charge
                    : Owner.StormActive ? HelperAIState.Storm
                    : Owner.BeamRunning || Owner.CanBeam ? HelperAIState.Beam
                    : Owner.MoveDue ? HelperAIState.Crawl
                    : Owner.ShotDue ? HelperAIState.Barrage : HelperAIState.Charge;

                if (next != StateType)
                {
                    ChangeTo(next, "感知目标、积分与动作冷却");
                }
                if (next == HelperAIState.Crawl)
                {
                    Owner.Crawl();
                }
                else

                    if (next == HelperAIState.Barrage)
                    {
                        Owner.Barrage();
                    }
                    else

                        if (next == HelperAIState.Beam)
                        {
                            Owner.Beam(seconds);
                        }
                        else

                            if (next == HelperAIState.Storm)
                            {
                                Owner.Storm(seconds);
                            }
            }
        }
    }
}
