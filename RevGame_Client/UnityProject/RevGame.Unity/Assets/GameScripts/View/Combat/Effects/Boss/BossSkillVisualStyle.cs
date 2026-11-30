using RevGame.Core;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>为每个 Boss 技能提供自己的可读形状与节奏。只在取用特效时读取，不参与命中、伤害或角色存档。</summary>
    public static class BossSkillVisualStyle
    {
        /// <summary>与 BossSkill Shader 的轮廓分支对应，零留给能量炸弹等未选用 Boss 风格的效果。</summary>
        private enum Motif
        {
            /// <summary>单侧扫出的斩弧。</summary>
            Arc = 1,
            /// <summary>沿射向拉长的平行速度线。</summary>
            Rails = 2,
            /// <summary>向外分散的棱晶或雨滴。</summary>
            Shards = 3,
            /// <summary>分层外扩的破裂圆环。</summary>
            Rings = 4,
            /// <summary>先亮外沿、向里收紧的暗核。</summary>
            Void = 5,
            /// <summary>有内外结构的封印或烙印。</summary>
            Seal = 6,
            /// <summary>从圆心向正交方向延伸的交叉光路。</summary>
            Cross = 7,
            /// <summary>近直线折向的雷弧或裂缝。</summary>
            Bolt = 8,
            /// <summary>沿一个方向推进的数道波峰。</summary>
            Wave = 9,
            /// <summary>两侧向中央收压的笼或巨口。</summary>
            Cage = 10,
            /// <summary>中央向边缘张开的叶片或火羽。</summary>
            Fan = 11,
            /// <summary>从种子向四周绽开的花瓣轮廓。</summary>
            Bloom = 12,
            /// <summary>固定方向的多枝冰晶或星芒。</summary>
            Crystal = 13,
            /// <summary>折线方格和断续的刻度。</summary>
            Grid = 14,
            /// <summary>相对方向排布的双排尖齿。</summary>
            Teeth = 15
        }

        /// <summary>参数交给属性块。X 是轮廓，Y 是条数或密度，Z 控制推进方向与快慢，W 改变轮廓宽窄。</summary>
        public static Vector4 For(BossSkillKind kind)
        {
            return kind switch
            {
                // 通用招式的刀光、准星、轨迹与图集粒子仍保留，预警中心用对应轮廓。
                BossSkillKind.Cleave => Style(Motif.Arc, 1, .82f, .33f),
                BossSkillKind.Snipe => Style(Motif.Rails, 1, -.75f, .08f),
                BossSkillKind.Bombard => Style(Motif.Rings, 3, .72f, .49f),
                BossSkillKind.BulletRing => Style(Motif.Shards, 6, .91f, .24f),
                BossSkillKind.BlinkBlast => Style(Motif.Void, 2, .85f, .21f),
                BossSkillKind.LaserSpin => Style(Motif.Cross, 2, .8f, .23f),
                BossSkillKind.SoulDrain => Style(Motif.Void, 1, -.9f, .38f),
                BossSkillKind.Summon => Style(Motif.Seal, 3, -.42f, .55f),
                BossSkillKind.Enrage => Style(Motif.Bloom, 5, .95f, .66f),
                BossSkillKind.MeteorShower => Style(Motif.Shards, 3, .87f, .32f),
                BossSkillKind.CrossLaser => Style(Motif.Cross, 1, .96f, .09f),
                BossSkillKind.FrostNova => Style(Motif.Crystal, 3, .75f, .36f),
                BossSkillKind.ChainLightning => Style(Motif.Bolt, 5, .98f, .12f),
                BossSkillKind.PoisonMarsh => Style(Motif.Bloom, 2, .24f, .73f),
                BossSkillKind.FlameWall => Style(Motif.Fan, 5, .89f, .6f),
                BossSkillKind.IceLance => Style(Motif.Rails, 2, .72f, .19f),
                BossSkillKind.GravityWell => Style(Motif.Void, 2, -.52f, .53f),
                BossSkillKind.DoomSigil => Style(Motif.Seal, 2, -.92f, .65f),

                // 星落小径从四向星芒、连轨、碎星到吸积盘、断环和星座落印。
                BossSkillKind.StarStorm => Style(Motif.Crystal, 2, .73f, .47f),
                BossSkillKind.BlackHole => Style(Motif.Void, 3, -.74f, .36f),
                BossSkillKind.CometRails => Style(Motif.Rails, 2, .94f, .31f),
                BossSkillKind.AstralShards => Style(Motif.Shards, 4, .63f, .52f),
                BossSkillKind.EventHorizon => Style(Motif.Void, 5, -.34f, .73f),
                BossSkillKind.ConstellationSeal => Style(Motif.Grid, 2, -.36f, .42f),

                // 青藤村的日系火光分成放射、烙印、枪、羽扇、熔岩环、凤翼与日蚀。
                BossSkillKind.SolarFlare => Style(Motif.Bloom, 5, .66f, .41f),
                BossSkillKind.SunBrand => Style(Motif.Seal, 1, -.54f, .4f),
                BossSkillKind.SolarSpears => Style(Motif.Rails, 3, .95f, .16f),
                BossSkillKind.EmberFan => Style(Motif.Fan, 5, .8f, .38f),
                BossSkillKind.MagmaRings => Style(Motif.Rings, 3, .76f, .72f),
                BossSkillKind.PhoenixDescent => Style(Motif.Fan, 2, .93f, .69f),
                BossSkillKind.SolarEclipse => Style(Motif.Void, 1, -.27f, .67f),

                // 镜湖用横卷波峰、回水弧、急流枪、水泡、向心流、礁刺和深水围栏。
                BossSkillKind.TidalSurge => Style(Motif.Wave, 3, .86f, .31f),
                BossSkillKind.Maelstrom => Style(Motif.Arc, 3, -.58f, .57f),
                BossSkillKind.TidalLances => Style(Motif.Rails, 4, .86f, .27f),
                BossSkillKind.FoamBurst => Style(Motif.Rings, 4, .64f, .29f),
                BossSkillKind.Undertow => Style(Motif.Wave, 2, -.79f, .72f),
                BossSkillKind.ReefSpikes => Style(Motif.Teeth, 4, .8f, .27f),
                BossSkillKind.LeviathanWake => Style(Motif.Wave, 1, .94f, .76f),
                BossSkillKind.AbyssalCage => Style(Motif.Cage, 4, -.51f, .65f),

                // 迷雾沼泽的形态强调闭合、牵制和交替爆发，避免九种都变成一圈绿烟。
                BossSkillKind.SwampMaw => Style(Motif.Teeth, 3, -.71f, .76f),
                BossSkillKind.MireChains => Style(Motif.Bolt, 3, -.45f, .54f),
                BossSkillKind.BogSpines => Style(Motif.Crystal, 1, .68f, .59f),
                BossSkillKind.VenomFan => Style(Motif.Fan, 4, .49f, .69f),
                BossSkillKind.MireRipples => Style(Motif.Wave, 4, .36f, .52f),
                BossSkillKind.BlightSeeds => Style(Motif.Shards, 3, .44f, .61f),
                BossSkillKind.PlagueBloom => Style(Motif.Bloom, 6, .54f, .76f),
                BossSkillKind.HydraFangs => Style(Motif.Teeth, 5, .91f, .5f),

                // 寒星原使用尖锐寒晶、多段坠击和不同方向的断面。
                BossSkillKind.FrozenPrison => Style(Motif.Cage, 3, -.77f, .36f),
                BossSkillKind.GlacialAegis => Style(Motif.Seal, 3, -.36f, .79f),
                BossSkillKind.SnowCross => Style(Motif.Cross, 2, .56f, .45f),
                BossSkillKind.HailBarrage => Style(Motif.Shards, 5, .95f, .14f),
                BossSkillKind.IceFault => Style(Motif.Bolt, 2, .67f, .64f),
                BossSkillKind.AbsoluteZero => Style(Motif.Crystal, 4, -.81f, .44f),
                BossSkillKind.Avalanche => Style(Motif.Wave, 5, .97f, .81f),

                // 神殿以正交裁决和规则造型为主。光矛、圣环、棋阵和最终律令各有远读外形。
                BossSkillKind.DivineCross => Style(Motif.Cross, 3, .83f, .66f),
                BossSkillKind.Sanctuary => Style(Motif.Seal, 4, -.29f, .82f),
                BossSkillKind.JudgementLances => Style(Motif.Rails, 5, .9f, .22f),
                BossSkillKind.HaloPulse => Style(Motif.Rings, 2, .67f, .51f),
                BossSkillKind.RunicGrid => Style(Motif.Grid, 4, .52f, .39f),
                BossSkillKind.Heavenfall => Style(Motif.Fan, 3, .92f, .84f),
                BossSkillKind.FinalEdict => Style(Motif.Grid, 6, -.62f, .77f),
                _ => Vector4.zero
            };
        }

        /// <summary>只有表现明确沿方向推进的形态需要传输光路。面状和封印技能省掉通用连线。</summary>
        internal static bool UsesTrajectory(Vector4 pattern)
        {
            return pattern.x == (float)Motif.Rails || pattern.x == (float)Motif.Bolt;
        }

        /// <summary>集中定义推给 GPU 的四个数字，调用处以具名轮廓接入，不通过技能编号计算外观。</summary>
        private static Vector4 Style(Motif motif, float detail, float movement, float width)
        {
            return new Vector4((float)motif, detail, movement, width);
        }
    }
}
