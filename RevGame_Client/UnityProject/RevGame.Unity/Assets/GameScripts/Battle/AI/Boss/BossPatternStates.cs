// 新增九个独立技能状态；共用原有蓄力/多段/冷却/收招生命周期，不在状态外另开计时器。
using RevGame.Core;
using Revolution;

namespace RevGame.Battle
{
    /// <summary>格子型技能的共同执行：在命中时重新查询固定预警区域，移动出去可以躲避。</summary>
    internal abstract class BossPatternState : BossSkillState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领形态状态的初始状态。</summary>
        protected BossPatternState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>在战术决策应用本次命中，交由现有受击流程决定结果。</summary>
        protected override void Hit(int index)
        {
            // 使用施法快照；即使外部GM挪动主将，命中也必须和玩家已经看到的预警一致。
            BossPatternGeometry.Collect(Owner.Board, Info.Origin, Info.OriginSize, Plan, Def.Radius, index, Victims);
            DamageAll(Victims);
        }
    }
    /// <summary>流星依次落在三个预先锁定的点，身体与范围相交才受伤。</summary>
    internal sealed class BossMeteorShowerState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领陨石落雨状态的初始状态。</summary>
        public BossMeteorShowerState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用陨石落雨作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.MeteorShower;
        /// <summary>沿用陨石落雨作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.MeteorShower;
    }
    /// <summary>从主将中心发出横纵两条贯穿棋盘的光束。</summary>
    internal sealed class BossCrossLaserState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领十字激光状态的初始状态。</summary>
        public BossCrossLaserState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用十字激光作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.CrossLaser;
        /// <summary>沿用十字激光作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.CrossLaser;
    }
    /// <summary>冰霜方环逐段扩散，每一段只命中该圈，不把整片区域重复扣血。</summary>
    internal sealed class BossFrostNovaState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领霜冻冲爆状态的初始状态。</summary>
        public BossFrostNovaState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用霜冻冲爆作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.FrostNova;
        /// <summary>沿用霜冻冲爆作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.FrostNova;
    }
    /// <summary>雷电按顺序跳向锁定的格子，空格不造成伤害。</summary>
    internal sealed class BossChainLightningState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领连锁闪电状态的初始状态。</summary>
        public BossChainLightningState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用连锁闪电作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.ChainLightning;
        /// <summary>沿用连锁闪电作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.ChainLightning;
    }
    /// <summary>固定毒池多段伤害，离开毒池就不再受后续伤害。</summary>
    internal sealed class BossPoisonMarshState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领中毒沼泽状态的初始状态。</summary>
        public BossPoisonMarshState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用中毒沼泽作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.PoisonMarsh;
        /// <summary>沿用中毒沼泽作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.PoisonMarsh;
    }
    /// <summary>一整纵列火墙，持续喷发多次。</summary>
    internal sealed class BossFlameWallState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领火焰墙壁状态的初始状态。</summary>
        public BossFlameWallState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用火焰墙壁作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.FlameWall;
        /// <summary>沿用火焰墙壁作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.FlameWall;
    }
    /// <summary>一整横排冰刺穿透，不会被第一颗受击棋阻挡。</summary>
    internal sealed class BossIceLanceState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领冰霜长枪状态的初始状态。</summary>
        public BossIceLanceState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用冰霜长枪作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.IceLance;
        /// <summary>沿用冰霜长枪作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.IceLance;
    }
    /// <summary>引力伤害区域逐段收缩，外围棋子可以提前脱离。</summary>
    internal sealed class BossGravityWellState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领重力漩涡状态的初始状态。</summary>
        public BossGravityWellState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用重力漩涡作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.GravityWell;
        /// <summary>沿用重力漩涡作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.GravityWell;
    }
    /// <summary>先对角符文再中心爆发，两个阶段的范围在预警中同时标明。</summary>
    internal sealed class BossDoomSigilState : BossPatternState
    {
        /// <summary>用给定的首领 AI 状态、状态机建立首领末日印记状态的初始状态。</summary>
        public BossDoomSigilState(RevHeavyFSM<BossAIState, IBossAIOwner> machine) : base(machine) { }
        /// <summary>沿用末日印记作为当前状态编号，从同一处读取该值。</summary>
        public override BossAIState StateType => BossAIState.DoomSigil;
        /// <summary>沿用末日印记作为当前种类，从同一处读取该值。</summary>
        protected override BossSkillKind Kind => BossSkillKind.DoomSigil;
    }
}
