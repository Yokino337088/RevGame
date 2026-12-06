namespace RevGame.Core
{
    /// <summary>
    /// 真实扣血的来源，决定Excel弹幕样式及击杀归属。不能由“数字很大”猜暴击。
    /// Boss段与BossSkillKind保持顺序，普通技能、环境事件和普攻不会混用同一颜色。
    /// </summary>
    public enum BattleDamageKind
    {
        /// <summary>表示战斗伤害类型的常规取值。</summary>
        Normal,
        // 表示战斗伤害类型的暴击取值。
        Critical,
        // 表示战斗伤害类型的区域脉冲取值。
        RegionPulse,
        // 表示战斗伤害类型的能量炸弹取值。
        EnergyBomb,
        // 表示战斗伤害类型的火炮取值。
        Artillery,
        // 表示战斗伤害类型的执行取值。
        Execution,
        /// <summary>表示战斗伤害类型的通关辅助角色取值。</summary>
        Helper,
        // 表示战斗伤害类型的通关辅助角色光束取值。
        HelperBeam,
        /// <summary>表示战斗伤害类型的首领顺劈取值。</summary>
        BossCleave = 16,
        // 表示战斗伤害类型的首领狙击取值。
        BossSnipe,
        // 表示战斗伤害类型的首领轰击取值。
        BossBombard,
        // 表示战斗伤害类型的首领弹丸光圈取值。
        BossBulletRing,
        // 表示战斗伤害类型的首领闪现爆炸取值。
        BossBlinkBlast,
        /// <summary>表示战斗伤害类型的首领激光旋转取值。</summary>
        BossLaserSpin,
        // 表示战斗伤害类型的首领灵魂吸取取值。
        BossSoulDrain,
        // 表示战斗伤害类型的首领召唤取值。
        BossSummon,
        // 表示战斗伤害类型的首领狂暴取值。
        BossEnrage,
        // 表示战斗伤害类型的首领陨石落雨取值。
        BossMeteorShower,
        /// <summary>表示战斗伤害类型的首领十字激光取值。</summary>
        BossCrossLaser,
        // 表示战斗伤害类型的首领霜冻冲爆取值。
        BossFrostNova,
        // 表示战斗伤害类型的首领连锁闪电取值。
        BossChainLightning,
        // 表示战斗伤害类型的首领中毒沼泽取值。
        BossPoisonMarsh,
        /// <summary>表示战斗伤害类型的首领火焰墙壁取值。</summary>
        BossFlameWall,
        // 表示战斗伤害类型的首领冰霜长枪取值。
        BossIceLance,
        // 表示战斗伤害类型的首领重力漩涡取值。
        BossGravityWell,
        // 表示战斗伤害类型的首领末日印记取值。
        BossDoomSigil,
        /// <summary>表示战斗伤害类型的首领星级风暴取值。</summary>
        BossStarStorm,
        // 表示战斗伤害类型的首领黑方空洞取值。
        BossBlackHole,
        // 表示战斗伤害类型的首领日耀耀斑取值。
        BossSolarFlare,
        // 表示战斗伤害类型的首领太阳印记取值。
        BossSunBrand,
        // 表示战斗伤害类型的首领潮汐激荡取值。
        BossTidalSurge,
        // 表示战斗伤害类型的首领大漩涡取值。
        BossMaelstrom,
        // 表示战斗伤害类型的首领沼泽吞噬取值。
        BossSwampMaw,
        // 表示战斗伤害类型的首领泥沼连锁取值。
        BossMireChains,
        // 表示战斗伤害类型的首领冻结囚笼取值。
        BossFrozenPrison,
        // 表示战斗伤害类型的首领冰川庇护取值。
        BossGlacialAegis,
        // 表示战斗伤害类型的首领神圣十字取值。
        BossDivineCross,
        // 表示战斗伤害类型的首领庇护区取值。
        BossSanctuary,
        /// <summary>表示战斗伤害类型的首领彗星轨道取值。</summary>
        BossCometRails,
        // 表示战斗伤害类型的首领星辉碎片取值。
        BossAstralShards,
        // 表示战斗伤害类型的首领日耀长矛取值。
        BossSolarSpears,
        // 表示战斗伤害类型的首领余烬扇形取值。
        BossEmberFan,
        // 表示战斗伤害类型的首领岩浆光圈取值。
        BossMagmaRings,
        // 表示战斗伤害类型的首领潮汐长枪取值。
        BossTidalLances,
        // 表示战斗伤害类型的首领泡沫爆发取值。
        BossFoamBurst,
        // 表示战斗伤害类型的首领暗流取值。
        BossUndertow,
        // 表示战斗伤害类型的首领礁石尖刺取值。
        BossReefSpikes,
        // 表示战斗伤害类型的首领泥沼旋转取值。
        BossBogSpines,
        // 表示战斗伤害类型的首领剧毒扇形取值。
        BossVenomFan,
        // 表示战斗伤害类型的首领泥沼涟漪取值。
        BossMireRipples,
        // 表示战斗伤害类型的首领枯萎随机种子取值。
        BossBlightSeeds,
        // 表示战斗伤害类型的首领雪十字取值。
        BossSnowCross,
        // 表示战斗伤害类型的首领冰雹弹幕取值。
        BossHailBarrage,
        // 表示战斗伤害类型的首领冰霜裂隙取值。
        BossIceFault,
        // 表示战斗伤害类型的首领审判长枪取值。
        BossJudgementLances,
        // 表示战斗伤害类型的首领光环脉冲取值。
        BossHaloPulse,
        // 表示战斗伤害类型的首领符文网格取值。
        BossRunicGrid,
        // 表示战斗伤害类型的首领事件地平边界取值。
        BossEventHorizon,
        // 表示战斗伤害类型的首领星座封印取值。
        BossConstellationSeal,
        // 表示战斗伤害类型的首领凤凰降临取值。
        BossPhoenixDescent,
        // 表示战斗伤害类型的首领日耀蚀影取值。
        BossSolarEclipse,
        // 表示战斗伤害类型的首领海兽尾迹取值。
        BossLeviathanWake,
        // 表示战斗伤害类型的首领深渊囚笼取值。
        BossAbyssalCage,
        // 表示战斗伤害类型的首领疫病绽放取值。
        BossPlagueBloom,
        // 表示战斗伤害类型的首领多头蛇獠牙取值。
        BossHydraFangs,
        // 表示战斗伤害类型的首领绝对零取值。
        BossAbsoluteZero,
        // 表示战斗伤害类型的首领雪崩取值。
        BossAvalanche,
        // 表示战斗伤害类型的首领天落取值。
        BossHeavenfall,
        // 表示战斗伤害类型的首领末尾谕令取值。
        BossFinalEdict
    }
}
