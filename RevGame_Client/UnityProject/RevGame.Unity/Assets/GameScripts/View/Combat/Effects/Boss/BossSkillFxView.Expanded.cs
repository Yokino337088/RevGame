// 新增技能沿用共享光晕/光束/星芒图集：规则预警精确到格，爆发主体负责远读与夸张动势。
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using UnityEngine;
namespace RevGame.View
{
    /// <summary>本部分集中实现首领技能特效视图中的已展开相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BossSkillFxView
    {
        /// <summary>
        /// 同一池对象承载一段预警或爆发。网格可接收已计算的同段覆盖，独立主形态与光束负责动势。
        /// </summary>
        private float BuildExpanded(BossSkillInfo info, bool warning, BossTileCoverage? coverage = null)
        {
            BossSkillDef def = BossSkillCatalog.Get(info.Kind);
            int theme = BossSkillCatalog.ThemeChapter(info.Kind) - 1;
            Color tint = ExclusiveTint(info.Kind);
            float duration = warning ? info.Windup + (def.Count - 1) * def.Interval : Mathf.Max(1.05f, def.Duration);
            Vector3 focus = Center(info.A, 1);
            FxMode mode = (FxMode)(10 + theme);
            BuildTileBatch(info, warning, mode, tint, info.A, warning ? GroundOrder : GroundOrder + 1, duration, coverage);
            // 主形态在原有池片上画。全盘威胁由真实格面表达，装饰轮廓只覆盖必要面积。
            float diameter = Mathf.Clamp(def.Radius * 2f + 2f, 3f, Consts.BoardSize * .72f) * _cellSize;
            int core = Take(glow, mode, tint, .18f, ImpactOrder);
            Place(core, focus, diameter * (warning ? .72f : 1f));
            _sequence.Insert(0f, _renderers[core].transform.DOScale(_renderers[core].transform.localScale * (warning ? 1.1f : 1.18f), duration).SetEase(Ease.OutCubic));
            TweenProgress(core, warning ? .12f : 0f, warning ? .55f : 1f, duration);

            if (!warning && BossSkillVisualStyle.UsesTrajectory(_skillPattern))
            {
                // 有方向的招式保留轨迹，面状技能不叠通用闪光或全屏波纹。
                Vector3 origin = Center(info.Origin, info.OriginSize);
                PatternBeam(origin, Center(info.A, 1), tint, .7f);

                if (info.B != info.A)
                {
                    PatternBeam(origin, Center(info.B, 1), tint, .65f);
                }
                if (info.C != info.A && info.C != info.B)
                {
                    PatternBeam(origin, Center(info.C, 1), tint, .6f);
                }
            }

            return duration;
        }
    }
}
