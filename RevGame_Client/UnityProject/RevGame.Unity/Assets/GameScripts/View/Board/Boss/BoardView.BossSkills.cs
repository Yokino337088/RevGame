// ============================================================
// BoardView.BossSkills.cs —— 棋盘对 Boss 技能事件的表现接线（BoardView 的 partial 片段）。
//
// 职责：收到 BossSkillTelegraph / BossSkillCast 事件 → 从对象池取一个 BossSkillFxView 播放 →
// 播完回池；瞬移命中时把 Boss 图像瞬间对齐到新位置；换回合 / 离开战斗时全部收回。
// 这里不做任何规则判断：伤害、瞬移落点都已经在服务里决定好，事件快照只是“通知画面”。
// ============================================================
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Data;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>本部分集中实现棋盘视图中的首领技能相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BoardView
    {
        /// <summary>正在播放的 Boss 技能特效；换回合/退出时逐个回池，避免旧技能残影留在新回合。</summary>
        private readonly HashSet<BossSkillFxView> _bossFx = new HashSet<BossSkillFxView>();
        /// <summary>表现预算含异步预约。最多八组，每组一张格面网格和固定容量的独立装饰。</summary>
        private const int MaxBossFxGroups = 8;
        /// <summary>过场预热容量，覆盖8组Boss和炸弹预警/落地重叠；不是减少技能或伤害数量的玩法参数。</summary>
        public const int BossFxWarmCount = MaxBossFxGroups + 2;
        /// <summary>保存待处理首领特效，供棋盘表现读取。</summary>
        private int _pendingBossFx;
        /// <summary>当前在场的 Boss 特效数量（编辑器验收读取）。</summary>
        public int ActiveBossFxCount => _bossFx.Count;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>从当前租约读取真实格面提交。退场后调用可检查有没有留下上个战场的网格。</summary>
        internal static Dictionary<string, object> ReadBossBoardEffects()
        {
            BoardView board = FindObjectOfType<BoardView>();
            int warnings = 0, impacts = 0, batches = 0, updated = 0, maxBatchCells = 0;
            if (board != null)
            {
                foreach (BossSkillFxView effect in board._bossFx)
                {
                    int count = effect == null ? 0 : effect.RenderedTileCount;
                    if (count == 0)
                    {
                        continue;
                    }

                    batches++;
                    maxBatchCells = Mathf.Max(maxBatchCells, count);
                    if (effect.IsTileWarning)
                    {
                        warnings += count;
                    }
                    else
                    {
                        impacts += count;
                    }
                    if (effect.HasBoardImpactShader)
                    {
                        updated++;
                    }
                }
            }
            return new Dictionary<string, object>
            {
                ["chapter"] = board == null ? 0 : board.BossArtChapter,
                ["groups"] = board == null ? 0 : board.ActiveBossFxCount,
                ["warningCells"] = warnings,
                ["impactCells"] = impacts,
                ["hazardCells"] = board == null ? 0 : board.ActiveHazardCellCount,
                ["tileBatches"] = batches,
                ["updatedShaderBatches"] = updated,
                ["maxBatchCells"] = maxBatchCells,
                ["hasWarning"] = warnings > 0,
                ["hasImpact"] = impacts > 0,
                ["renderingUpdatedShader"] = batches > 0 && batches == updated
            };
        }
#endif

        /// <summary>订阅 Boss 技能事件；在 OnEnable 里与其他事件一起注册，owner 释放时自动解绑。</summary>
        private void ListenBossSkills()
        {
            RevEvent.AddEventListener<int>(Events.BossStatusChanged, OnBossStatusChanged, owner: this);
            RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, OnBossTelegraph, owner: this);
            RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillCast, OnBossCast, owner: this);
        }
        /// <summary>蓄力预警：画危险区域；Boss 身体做一次“蓄力”姿态，让玩家知道是谁在出招。</summary>
        private void OnBossTelegraph(BossSkillInfo info)
        {
            if (_released)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            // 预警是由逻辑同步派发的视图工作。作为子区段从该次逻辑计时扣出。
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Campaign.Boss.Telegraph");
#endif
            if (_pieces.TryGetValue(info.BossId, out PieceView boss))
            {
                boss.PlayAttackPulse();
                boss.PlayBossCharge(info.Kind, info.Windup);
            }
            SpawnBossFx(info, true);
        }
        /// <summary>
        /// 技能命中：先处理 Boss 图像本身（瞬移要立刻对齐，不能平滑滑过去），再播放命中特效。
        /// 服务端瞬移时已经派发过 PieceMoved，BoardView 会开始平滑移动；这里用 SnapTo 覆盖成瞬间到位。
        /// </summary>
        private void OnBossCast(BossSkillInfo info)
        {
            if (_released)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            // 这里构造画面覆盖和波浪，伤害结算仍归服务层的逻辑计时。
            using var frameBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Campaign.Boss.Cast");
#endif
            if (_pieces.TryGetValue(info.BossId, out PieceView boss))
            {
                if (info.Kind == BossSkillKind.BlinkBlast)
                {
                    Vector3 position = info.A.ToWorldPosition(Consts.CellSize, Consts.BoardOriginOffset);
                    position += new Vector3(info.OriginSize - 1, info.OriginSize - 1, 0f) * (Consts.CellSize * 0.5f);
                    boss.SnapTo(position);
                }
                boss.PlayAttackPulse();
            }
            if (info.Index == 0 && boss != null)
            {
                boss.PlayBossCharge(info.Kind, .46f, windingUp: false);
            }

            // 几何招式的波浪和批量网格复用同一次覆盖。池回执可晚到，所以传不含引用的值快照。
            BossTileCoverage? coverage = info.Kind >= BossSkillKind.MeteorShower || BossSkillCatalog.IsSpecial(info.Kind)
                ? BossTileCoverageBuilder.Capture(info, false) : (BossTileCoverage?)null;
            PlayBossBoardWave(info, coverage);
            SpawnBossFx(info, false, coverage);
        }
        /// <summary>
        /// 全部主动通用技能也推动棋格。几何技能复用同一批命中网格的覆盖，近身和环绕沿用原视觉边界；
        /// 波浪只是已经施放后的动效，不增加伤害范围。最多81格、每格一条Tween，旧冲击不会叠加失控。
        /// </summary>
        private void PlayBossBoardWave(BossSkillInfo info, BossTileCoverage? coverage)
        {
            bool exclusive = BossSkillCatalog.IsSpecial(info.Kind);
            Color tint = exclusive ? BossSkillFxView.ExclusiveTint(info.Kind) : BossSkillFxView.SkillTint(info.Kind, info.Enraged);
            BoardPos focus = info.Kind == BossSkillKind.Bombard
                ? (info.Index % 3 == 0 ? info.A : info.Index % 3 == 1 ? info.B : info.C)
                : info.Kind == BossSkillKind.BlinkBlast || exclusive ? info.A : info.Origin;
            float started = Time.time;
            if (coverage.HasValue)
            {
                BossTileCoverage cells = coverage.Value;
                for (int y = 0; y < Consts.BoardSize; y++)
                {
                    int row = cells.Row(y);
                    while (row != 0)
                    {
                        int x = BossTileCoverage.TakeFirstColumn(ref row);
                        int index = y * Consts.BoardSize + x;
                        // 已加载的格子是按行排列的连续前缀。创建未完成时仍只播放已有格子。
                        if (index >= _cells.Count)
                        {
                            return;
                        }
                        QueueBossWaveTile(_cells[index], focus, tint, started);
                    }
                }
                return;
            }
            foreach (BoardCellView cell in _cells)
            {
                if (CommonBossTileAffected(info, focus, cell.Position))
                {
                    QueueBossWaveTile(cell, focus, tint, started);
                }
            }
        }
        /// <summary>给一个确认命中的格面登记表现。整招共用开始秒数，并保留按距离传播的相位。</summary>
        private void QueueBossWaveTile(BoardCellView cell, BoardPos focus, Color tint, float started)
        {
            BoardPos pos = cell.Position;
            float delay = Mathf.Min(.24f, (Mathf.Abs(pos.X - focus.X) + Mathf.Abs(pos.Y - focus.Y)) * .024f);
            QueueSkillTile(cell, tint, .88f, delay, started);
        }
        /// <summary>原始九招没有逐格Contains，此处只计算“震动落在哪些格”的视觉集合，不参与结算。</summary>
        private static bool CommonBossTileAffected(BossSkillInfo info, BoardPos focus, BoardPos pos)
        {
            if (info.Kind == BossSkillKind.BulletRing || info.Kind == BossSkillKind.Enrage)
            {
                return true;
            }
            if (info.Kind == BossSkillKind.Snipe)
            {
                return pos == info.A;
            }
            if (info.Kind == BossSkillKind.SoulDrain)
            {
                return pos == info.A || pos == info.B;
            }
            if (info.Kind == BossSkillKind.LaserSpin)
            {
                float halfBody = (info.OriginSize - 1) * .5f;
                float dx = pos.X - info.Origin.X - halfBody, dy = pos.Y - info.Origin.Y - halfBody;
                float radius = info.Radius + halfBody;
                return dx * dx + dy * dy <= radius * radius;
            }
            int size = info.Kind == BossSkillKind.Bombard ? 1 : info.OriginSize;
            int reach = info.Kind == BossSkillKind.Summon ? 1 : info.Radius;
            return pos.X >= focus.X - reach && pos.X < focus.X + size + reach
                && pos.Y >= focus.Y - reach && pos.Y < focus.Y + size + reach;
        }
        /// <summary>
        /// 从对象池取特效并传入本次命中的覆盖快照。异步加载回来时要核对“批次”：
        /// 期间如果换了回合（_effectGeneration 变化）或离开了战斗（_released），直接回池，不补播旧技能。
        /// </summary>
        private void SpawnBossFx(BossSkillInfo info, bool telegraph, BossTileCoverage? coverage = null)
        {
            // 预算只限制表现，不参与伤害或技能释放；格面波浪仍会按实际事件展示本次命中。
            if (_bossFx.Count + _pendingBossFx >= MaxBossFxGroups)
            {
                return;
            }
            int generation = _effectGeneration;
            // 只采事件发生时的武器挂点。异步池回调晚到时也不能把弹道起点拖到主将的新位置。
            Vector3? muzzle = null;
            if (!telegraph && info.Index == 0 && _pieces.TryGetValue(info.BossId, out PieceView caster))
            {
                muzzle = caster.BossWeaponPosition();
            }
            _pendingBossFx++;
            GamePoolRequests.GetAsync<BossSkillFxView>(fx =>
            {
                if (generation == _effectGeneration)
                {
                    _pendingBossFx = Mathf.Max(0, _pendingBossFx - 1);
                }
                if (fx == null)
                {
                    RevLog.Warn("Boss 技能特效加载失败：" + info.Kind, "RevGame");
                    return;
                }
                if (_released || this == null || generation != _effectGeneration)
                {
                    RevPool.Return(fx, 0);
                    return;
                }
                _bossFx.Add(fx);
                fx.Play(info, telegraph, OnBossFxFinished, coverage, chapter: BossArtChapter, muzzle: muzzle, sky: _bossArt == null ? null : _bossArt.DeathAuraMaterial);
            }, _viewRoot);
        }
        /// <summary>动画完整播完才会走到这里；中途回池用 Kill(false)，不会重复回池。</summary>
        private void OnBossFxFinished(BossSkillFxView fx)
        {
            if (_bossFx.Remove(fx))
            {
                RevPool.Return(fx, 0);
            }
        }

        /// <summary>换回合 / 结算 / 退出时立即收回所有 Boss 特效。</summary>
        private void OnBossStatusChanged(int id)
        {
            if (_released || !_pieces.TryGetValue(id, out PieceView view))
            {
                return;
            }
            var piece = FindPiece(id);

            if (piece != null)
            {
                view.SetBossStatus(piece.BossHidden, piece.BossFrozen, piece.BossAttackFactor < 1f || piece.BossSpeedFactor < 1f);
            }
        }

        /// <summary>清理首领特效，结束上一次操作留下的运行状态。</summary>
        private void ClearBossFx()
        {
            ClearSkillTileQueue();
            foreach (BossSkillFxView fx in _bossFx)
            {
                if (fx != null)
                {
                    RevPool.Return(fx, 0);
                }
            }
            _bossFx.Clear();
            _pendingBossFx = 0;
            foreach (BoardCellView cell in _cells)
            {
                cell.ClearBossTile();
            }
        }
    }
}
