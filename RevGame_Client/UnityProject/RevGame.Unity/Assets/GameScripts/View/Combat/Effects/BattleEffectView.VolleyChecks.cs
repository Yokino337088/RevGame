#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using DG.Tweening;
using RevGame.Core;
using RevGame.Endless;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>在隔离无尽场景用正式预制体对比逐发与共享进度，不改变伤害、回执序号或活动额度。</summary>
    public sealed partial class BattleEffectView
    {
        /// <summary>两对独立对象共用一组飞行时间，另一对只飞很短距离。每次只在同一方法内借还。</summary>
        internal static object CompareVolley()
        {
            var arena = UnityEngine.Object.FindObjectOfType<EndlessArena>();
            var service = RevServices.Get<EndlessService>();
            if (arena == null || !arena.Ready || service == null || !service.Isolated)
            {
                throw new InvalidOperationException("请先从隔离大厅进入无尽并等竞技场就绪");
            }
            var views = new BattleEffectView[6];
            var flights = new FlightSet();
            var left = new MaterialPropertyBlock();
            var right = new MaterialPropertyBlock();
            var kinds = new[] { PieceKind.Archer, PieceKind.Crossbow, PieceKind.MageFire };
            int comparisons = 0;
            try
            {
                flights.Begin();
                for (int i = 0; i < views.Length; i++)
                {
                    if (!GamePoolRequests.TryGetReady<BattleEffectView>(out views[i], arena.transform) || views[i] == null)
                    {
                        throw new InvalidOperationException("齐射对照需要已载入的战斗特效");
                    }
                    // 若正式配方缺图立即调用 Finish，也由本方法的 finally 负责唯一一次归还。
                    views[i].BindVolleyOwner(KeepUntilCheckEnds);
                    int pair = i / 2;
                    Vector3 from = new Vector3(pair, 2, 0);
                    Vector3 to = from + (pair == 2 ? Vector3.up : new Vector3(5, pair, 0));
                    views[i].StartFlight(from, to, null, pair == 1 ? GameSide.Player : GameSide.Enemy,
                        kinds[pair], i % 2 == 0 ? null : flights);
                }
                if (flights.Shared != 1 || views[1]._flight == null || views[1]._flight != views[3]._flight ||
                    views[5]._flight == null || views[5]._flight == views[1]._flight)
                {
                    throw new InvalidOperationException("等时弹道未合并或短程弹道被错误合并");
                }
                foreach (float phase in new[] { 0f, .2f, .55f, .92f })
                {
                    for (int i = 0; i < views.Length; i += 2)
                    {
                        BattleEffectView a = views[i];
                        BattleEffectView b = views[i + 1];
                        a._animation.Goto(phase * a._animation.Duration(false), false);
                        b._flight.SeekForCheck(phase);
                        CompareLayer(a.spriteRenderer, b.spriteRenderer, left, right);
                        CompareLayer(a.projectileOutline, b.projectileOutline, left, right);
                        CompareLayer(a.projectileTrail, b.projectileTrail, left, right);
                        comparisons += 3;
                    }
                }
                // 一枚提前退场，另一枚必须继续。旧时钟不得再动第一枚的 Transform。
                views[1].RetireFeedback();
                var stopped = views[1].transform.position;
                views[3]._flight.SeekForCheck(.6f);
                if (views[1].transform.position != stopped || views[1].HasActiveAnimation ||
                    !views[3].HasActiveAnimation || !Mathf.Approximately(views[3]._progress, .6f))
                {
                    throw new InvalidOperationException("提前退场的弹道干扰了同组其他对象");
                }
                return new Dictionary<string, object>
                {
                    ["layers"] = comparisons, ["shared"] = flights.Shared, ["retireIndependent"] = true
                };
            }
            finally
            {
                flights.Clear();
                foreach (BattleEffectView view in views)
                {
                    if (view != null)
                    {
                        RevPool.Return(view, 0);
                    }
                }
            }
        }

        /// <summary>临时持有检查对象，保证异常和正常结束使用同一个归还入口。</summary>
        private static bool KeepUntilCheckEnds(BattleEffectView effect) => true;

        /// <summary>同时核对位置、大小、朝向、颜色、排序、图集纹理和实际 UV，不能只比较进度值。</summary>
        private static void CompareLayer(SpriteRenderer a, SpriteRenderer b, MaterialPropertyBlock left, MaterialPropertyBlock right)
        {
            if (a == null || b == null || !a.enabled || !b.enabled || a.sprite == null || a.sprite != b.sprite ||
                a.sharedMaterial != b.sharedMaterial || a.color != b.color || a.sortingOrder != b.sortingOrder ||
                a.sortingLayerID != b.sortingLayerID || a.transform.position != b.transform.position ||
                a.transform.rotation != b.transform.rotation || a.transform.lossyScale != b.transform.lossyScale)
            {
                throw new InvalidOperationException("逐发与共享时钟的精灵、变换、颜色或排序不一致");
            }
            a.GetPropertyBlock(left);
            b.GetPropertyBlock(right);
            if (left.GetVector(SpriteUvId) != right.GetVector(SpriteUvId) ||
                left.GetTexture("_MainTex") != right.GetTexture("_MainTex"))
            {
                throw new InvalidOperationException("逐发与共享时钟的弹道图集页或 UV 不一致");
            }
        }
    }
}
#endif
