// 新增技能沿用共享光晕/光束/星芒图集：规则预警精确到格，爆发主体负责远读与夸张动势。
using DG.Tweening;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using UnityEngine;
namespace RevGame.View
{
    public sealed partial class BossSkillFxView
    {
        /// <summary>
        /// 同一池对象承载一段预警或爆发。最多81格加主环、星芒和三条光束，不超过90片固定预算。
        /// 同段格片共用时间轨。主体放大只影响视觉，精确危险区始终由生产几何标记；回池取消不会追加伤害。
        /// </summary>
        private float BuildExpanded(BossSkillInfo info, bool warning)
        {
            BossSkillDef def = BossSkillCatalog.Get(info.Kind);
            int theme = BossSkillCatalog.ThemeChapter(info.Kind) - 1;
            Color tint = ExclusiveTint(info.Kind);
            float duration = warning ? info.Windup + (def.Count - 1) * def.Interval : Mathf.Max(1.05f, def.Duration);
            Vector3 focus = Center(info.A, 1);
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    BoardPos cell = new BoardPos(x, y);
                    bool affected = false;
                    int first = warning ? 0 : info.Index, last = warning ? info.Count : info.Index + 1;
                    for (int index = first; index < last; index++)
                    {
                        if (BossExpandedGeometry.Contains(info.Kind, info.A, info.B, info.C, info.Radius, index, cell))
                        {
                            affected = true;
                            break;
                        }
                    }

                    if (!affected)
                    {
                        continue;
                    }
                    Vector3 position = Center(cell, 1);

                    if (warning)
                    {
                        CreateZone(position, _cellSize * .94f, 1f, tint);
                    }
                    else
                    {
                        CreateStyledImpactCell(glow, (FxMode)(10 + theme), tint, position, GroundOrder + 1);
                    }
                }
            }
            // 格片共享进度结束登记，中心与外环按自己的节奏分别提交。
            TweenTileProgress(duration);
            // 主形态在原有池片上画。全盘威胁由真实格面表达，装饰轮廓只覆盖必要面积。
            float diameter = Mathf.Clamp(def.Radius * 2f + 2f, 3f, Consts.BoardSize * .72f) * _cellSize;
            int core = Take(glow, (FxMode)(10 + theme), tint, .18f, ImpactOrder);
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
