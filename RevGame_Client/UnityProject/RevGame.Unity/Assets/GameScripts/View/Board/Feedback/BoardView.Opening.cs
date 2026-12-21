using System;
using System.Collections.Generic;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Pieces;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>首战前只做可丢弃的显示准备与只读几何查询。任何真实命中都会立即停止后续准备。</summary>
    public sealed partial class BoardView : IRevFrameWork
    {
        /// <summary>每次启用棋盘重新开始，永远不延迟玩家开始战斗。</summary>
        private readonly RevDeadlineSlice _opening = new RevDeadlineSlice();
        /// <summary>只用来试算一次几何，绝不把预热名单提交给战斗。</summary>
        private readonly List<Piece> _openingHits = new List<Piece>(16);
        /// <summary>下一个显示配方编号，负数表示已经交火或取消。</summary>
        private int _openingStep;
        /// <summary>本次出现第一枚玩家棋的帧号。</summary>
        private int _openingAt;
#if UNITY_EDITOR
        /// <summary>轮流给编辑器首次执行和跨平台显示准备各一次机会。</summary>
        private bool _editorTurn;
#endif

        /// <summary>整备时只允许准备数字和颜色。缓存有效性委托，不把相机或租约跨帧保存在调度器。</summary>
        private Func<bool> _canPrepareText;
        /// <summary>布阵期独立的块成本，不能用它预测正式动画。</summary>
        private readonly RevSliceCost _textCost = new RevSliceCost();
        /// <summary>申报时的视图租用代次，退场重进不能继续旧请求。</summary>
        private int _textGeneration;

        /// <summary>即使本帧已经点了开战，也不能把布阵期申请变成一次额外的动画试播。</summary>
        private bool CanPrepareText()
        {
            if (this == null || !isActiveAndEnabled || _released || _generation != _textGeneration || !IsReady ||
                StoryPresentationHidden || _openingStep < 0 || _openingStep >= BattleEffectView.TextPreparationSteps || _textEffects.Count != 0)
            {
                return false;
            }
            var battle = RevServices.Get<IBattleService>();
            return battle != null && battle.Chapter == 1 && battle.Round == 1 && battle.Phase == GamePhase.Prepare &&
                battle.PlayerPieces.Count > 0 && RevServices.Get<Flow.GameFlow>()?.IsGameplayBlocked == false;
        }

        /// <summary>布阵期只准备静态文字，开战后沿原期限推进余下配方。首击随时可以中断准备。</summary>
        private void PumpOpening()
        {
            if (_openingStep < 0 || _released || !IsReady || _textEffects.Count != 0)
            {
                return;
            }
            var battle = RevServices.Get<IBattleService>();
            if (battle == null)
            {
                return;
            }
            if (battle.Chapter != 1 || battle.Round != 1)
            {
                _openingStep = -1;
                return;
            }
            if (battle.Phase == GamePhase.Prepare && battle.PlayerPieces.Count > 0 && _openingStep < BattleEffectView.TextPreparationSteps)
            {
                _textGeneration = _generation;
                _canPrepareText ??= CanPrepareText;
                RevFrameScheduler.Shared.Offer(Time.frameCount, this, _textCost, RevFramePriority.Preparation, 3,
                    BattleEffectView.TextPreparationSteps - _openingStep, 1, .25, _canPrepareText);
                return;
            }
            if (battle.Phase != GamePhase.Battle || battle.PlayerPieces.Count == 0)
            {
                return;
            }
            if (_openingAt < 0)
            {
                _openingAt = Time.frameCount;
            }
            // 估计首次攻击前的机会，不改变模型时钟。每帧至多一个不可分割的准备步骤。
            _opening.Pump(Time.frameCount, this, 12 - _openingStep, _openingAt + 30 - Time.frameCount, 1, .35);
#if UNITY_EDITOR
            OpeningTrace.Work(_openingStep, _opening.PeakMs, _opening.TotalMs, _opening.MissedFrames);
#endif
        }

        /// <summary>每个准备块用完立即交还租约。真实事件只从原通道发出，缺少资源就留给下一帧。</summary>
        bool IRevFrameWork.Step()
        {
            try
            {
                var battle = RevServices.GetRequired<IBattleService>();
                if (battle.Phase == GamePhase.Prepare)
                {
                    // 只借已加载的表现对象，取不到便保留配方游标。这里绝不调用 Show 或创建动画。
                    if (GamePoolRequests.TryGetReady<BattleEffectView>(out var idle, _viewRoot) && idle != null)
                    {
                        try
                        {
                            if (idle.PrepareTextData(_openingStep, battle.PlayerPieces[0].Def.Kind))
                            {
                                _openingStep++;
                            }
                        }
                        finally
                        {
                            RevPool.Return(idle, 0);
                        }
                    }
                    return true;
                }
#if UNITY_EDITOR
                _editorTurn = !_editorTurn;
                if (_editorTurn && OpeningEditorMethods.Next(false))
                {
                    return true;
                }
#endif
                Piece actor = battle.PlayerPieces[0];
                if (_openingStep < BattleEffectView.OpeningSteps)
                {
                    if (!GamePoolRequests.TryGetReady<BattleEffectView>(out var effect, _viewRoot) || effect == null)
                    {
                        return true;
                    }
                    int order = _textOrder;
                    try
                    {
                        if (effect.PrepareOpening(_openingStep, actor.Def.Kind, _arrangeTextCallback, null))
                        {
                            _openingStep++;
                        }
                    }
                    finally
                    {
                        // 试排不会消耗真实文字的顺序，也不登记为活动文字。
                        _textOrder = order;
                        RevPool.Return(effect, 0);
                    }
                    return true;
                }
                if (_openingStep == BattleEffectView.OpeningSteps)
                {
                    // 只调用只读候选计算，独立列表立即清空，不访问随机源或修改单位。
                    Piece target = battle.EnemyPieces.Count > 0 ? battle.EnemyPieces[0] : null;
                    PieceAttackRules.CollectHits(battle.Board, actor, target, _openingHits);
                    _openingHits.Clear();
                    _openingStep++;
                    return true;
                }
                if (_openingStep == BattleEffectView.OpeningSteps + 1)
                {
                    if (GamePoolRequests.TryGetReady<ScoreSparkView>(out var spark) && spark != null)
                    {
                        try
                        {
                            spark.Fly(Vector2.zero, Vector2.one, false, 0, null);
                        }
                        finally
                        {
                            RevPool.Return(spark, 0);
                        }
                    }
                    _openingStep++;
                    return true;
                }
#if UNITY_EDITOR
                if (OpeningEditorMethods.Next(false))
                {
                    return true;
                }
#endif
                _openingStep = -1;
            }
            catch (Exception error)
            {
                // 可选准备失败不能挡住正式出手；本局停用，避免每帧重试同一个失败步骤。
                _openingHits.Clear();
                _openingStep = -1;
                RevLog.Warn("首击准备已停止 " + error.Message, "RevGame");
            }
            return true;
        }
    }
}
