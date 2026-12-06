// 每个新增招式持有独立FSM状态实例，复用原有预警、多段、冷却和离场契约。
using RevGame.Core;
using RevGame.Data;
using Revolution;
namespace RevGame.Battle
{
    /// <summary>状态只负责时间推进；命中、控制、占格更新仍由战斗服务的唯一入口提交。</summary>
    internal sealed class BossExpandedState : BossSkillState
    {
        /// <summary>创建后不变的技能身份。状态由当前BossAI拥有，释放机器时一起释放。</summary>
        private readonly BossSkillKind _kind;
        /// <summary>用给定的首领 AI 状态、状态机、种类建立首领已展开状态的初始状态。</summary>
        public BossExpandedState(RevHeavyFSM<BossAIState, IBossAIOwner> machine, BossSkillKind kind) : base(machine)
        {
            _kind = kind;
        }
        /// <summary>战术决策读取的状态编号，由当前实例提供。</summary>
        public override BossAIState StateType => BossAI.StateOf(_kind);
        /// <summary>战术决策读取的种类，由当前实例提供。</summary>
        protected override BossSkillKind Kind => _kind;
        /// <summary>在战术决策应用本次命中，交由现有受击流程决定结果。</summary>
        protected override void Hit(int index)
        {
            if (BossSkillCatalog.IsSpecial(_kind))
            {
                Owner.ExclusiveHit(Info.WithIndex(index));
            }
            else
            {
                BossExpandedGeometry.Collect(Owner.Board, Info.WithIndex(index), Victims);
                DamageAll(Victims);
            }
        }
    }
}
