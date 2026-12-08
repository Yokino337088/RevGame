// 专属技能使用已有图集的光晕网格承载程序化图案。无外部贴图依赖、无材质克隆，仍按池对象整体回收。
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using UnityEngine;
namespace RevGame.View
{
    /// <summary>本部分集中实现首领技能特效视图中的专属相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BossSkillFxView
    {
        /// <summary>六章颜色是美术结构常量，不影响命中/伤害。预警、身体与格面统一色语义。</summary>
        public static Color ExclusiveTint(BossSkillKind kind)
        {
            switch (BossSkillCatalog.ThemeChapter(kind) - 1)
            {
                case 0:
                    return new Color(.57f, .25f, 1f);
                case 1:
                    return new Color(1f, .37f, .035f);
                case 2:
                    return new Color(.035f, .7f, 1f);
                case 3:
                    return new Color(.35f, .9f, .12f);
                case 4:
                    return new Color(.3f, .88f, 1f);
                default:
                    return new Color(1f, .79f, .16f);
            }
        }
        /// <summary>专属招式将本段精确覆盖交给棋盘网格，中心图案与极短的爆发同片合成。</summary>
        private float BuildExclusive(BossSkillInfo info, bool warning, BossTileCoverage? coverage = null)
        {
            BossSkillDef def = BossSkillCatalog.Get(info.Kind);
            int theme = BossSkillCatalog.ThemeChapter(info.Kind) - 1;
            Color tint = ExclusiveTint(info.Kind);
            float duration = warning ? info.Windup : Mathf.Max(.85f, def.Duration);
            BoardPos focus = info.Kind == BossSkillKind.SunBrand ? (info.Index % 3 == 0 ? info.A : info.Index % 3 == 1 ? info.B : info.C) : info.A;
            Vector3 center = Center(focus, 1);
            FxMode mode = (FxMode)(10 + theme);
            BuildTileBatch(info, warning, mode, tint, focus, warning ? GroundOrder : GroundOrder + 1, duration, coverage);
            // 中心轮廓以具体招式为准。同章的吸积盘、星芒、封印等不会再共用一种主轮廓。
            int core = Take(glow, mode, tint, .25f, ImpactOrder);

            // 黑洞中心使用不透明暗视界；仅主形态启用，格面仍保留可读的紫色危险标记。
            if (info.Kind == BossSkillKind.BlackHole)
            {
                _shapes[core] = 2f;
                _additive[core] = 0f;
            }
            float diameter = info.Kind == BossSkillKind.StarStorm ? (info.Index + 1) * 2f
                : info.Kind == BossSkillKind.GlacialAegis ? Consts.BoardSize : def.Radius * 2f + 2f;
            Place(core, center, diameter * _cellSize);
            _sequence.Insert(0f, _renderers[core].transform.DOScale(_renderers[core].transform.localScale * (warning ? .8f : 1.25f), duration).SetEase(Ease.OutCubic));
            TweenProgress(core, warning ? .12f : 0f, warning ? .5f : 1f, duration);

            if (!warning && info.Kind == BossSkillKind.TidalSurge)
            {
                PatternBeam(Center(new BoardPos(0, info.A.Y), 1), Center(new BoardPos(Consts.BoardSize - 1, info.A.Y), 1), tint, .8f);
            }
            if (!warning && info.Kind == BossSkillKind.DivineCross)
            {
                PatternBeam(Center(new BoardPos(0, info.A.Y), 1), Center(new BoardPos(Consts.BoardSize - 1, info.A.Y), 1), tint, .8f);
                PatternBeam(Center(new BoardPos(info.A.X, 0), 1), Center(new BoardPos(info.A.X, Consts.BoardSize - 1), 1), tint, .8f);
            }
            return duration;
        }
    }
}
