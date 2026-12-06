// 章节专属状态仍使用既有FSM的蓄力、多段、收招和冷却契约，不另开业务计时器。
using RevGame.Core;
using Revolution;
namespace RevGame.Battle
{
    /// <summary>十二个技能各自注册独立状态实例；几何、持续效果与资源表现分开维护。</summary>
    internal sealed class BossExclusiveState : BossSkillState
    {
        /// <summary>记录首领专属状态采用的分类，供后续分支选择。</summary>
        private readonly BossSkillKind _kind;
        /// <summary>用给定的首领 AI 状态、状态机、种类建立首领专属状态的初始状态。</summary>
        public BossExclusiveState(RevHeavyFSM<BossAIState, IBossAIOwner> machine, BossSkillKind kind) : base(machine) { _kind = kind; }
        /// <summary>战术决策读取的状态编号，由当前实例提供。</summary>
        public override BossAIState StateType => BossAI.StateOf(_kind);
        /// <summary>战术决策读取的种类，由当前实例提供。</summary>
        protected override BossSkillKind Kind => _kind;
        /// <summary>在已规划回调中更新战术决策相关状态。</summary>
        protected override void OnPlanned()
        {
            if (_kind == BossSkillKind.GlacialAegis)
            {
                Owner.Boss.BossInvulnerable = true;
            }
        }
        /// <summary>在战术决策应用本次命中，交由现有受击流程决定结果。</summary>
        protected override void Hit(int index)
        {
            // 爆炸之前先撤无敌；被GM打断、死亡或离场时OnExit同样兜底撤销。
            if (_kind == BossSkillKind.GlacialAegis)
            {
                Owner.Boss.BossInvulnerable = false;
            }
            Owner.ExclusiveHit(Info.WithIndex(index));
        }
        /// <summary>在退出回调中更新战术决策相关状态。</summary>
        public override void OnExit()
        {
            if (_kind == BossSkillKind.GlacialAegis)
            {
                Owner.Boss.BossInvulnerable = false;
            }
            base.OnExit();
        }
    }
}
