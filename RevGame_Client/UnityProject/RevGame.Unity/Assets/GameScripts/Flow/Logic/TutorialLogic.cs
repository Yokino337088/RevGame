using System;
using RevGame.Board;
using RevGame.Core;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEngine;
using static RevGame.Core.TutorialBoardLayout;

namespace RevGame.Flow
{
    /// <summary>实操的五步顺序。正式业务成功且满足后置条件才前进。</summary>
    public enum TutorialStep
    {
        /// <summary>选中指定的第一张手牌。</summary>
        SelectCard,
        /// <summary>落子封住敌方最后一口气。</summary>
        SealLiberty,
        /// <summary>选定指定己方棋子。</summary>
        SelectAlly,
        /// <summary>移动己方棋子到目标位置。</summary>
        MoveAlly,
        /// <summary>实操完成，进入自动开战倒计时。</summary>
        Ready
    }

    /// <summary>与战斗共用域和唯一棋盘。此 Logic 约束教学顺序，教学状态随本次战斗域自动回收。</summary>
    [RevLogic(GameDomain.Battle)]
    public sealed class TutorialLogic : RevLogicBase
    {
        /// <summary>一次教学状态提交。步骤与拒绝提示同批更新，消费者只看到一份一致状态。</summary>
        private readonly struct Progress : IEquatable<Progress>
        {
            /// <summary>当前允许玩家进行的教学步骤。</summary>
            public readonly TutorialStep Step;

            /// <summary>本次步骤收到过错误输入，需要显示纠正提示。</summary>
            public readonly bool Rejected;

            /// <summary>建立一份当前步骤和提示状态。</summary>
            public Progress(TutorialStep step, bool rejected = false)
            {
                Step = step;
                Rejected = rejected;
            }

            /// <summary>步骤与提示都相同的写入无需刷新。</summary>
            public bool Equals(Progress other)
            {
                return Step == other.Step && Rejected == other.Rejected;
            }
        }

        /// <summary>域内教学状态的唯一写侧，开始实操时创建。</summary>
        private RevModelStore<Progress> _progress;
        /// <summary>最后一个实操动作成功的实际秒数，负值表示未进入倒计时。</summary>
        private double _readyAt = -1d;

        /// <summary>至少等满教学倒计时后才允许走正常开战入口，提前点击或测试调用都使用相同门禁。</summary>
        internal bool CanAutoStart => _readyAt >= 0d &&
            Time.realtimeSinceStartupAsDouble - _readyAt >= AutoStartDelaySeconds;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>正常开战完成后的实际秒数，负值表示尚未开战。</summary>
        private double _startedAt = -1d;
        /// <summary>记录完成最后一步到正式开战的实测秒数，等待中返回负值。</summary>
        internal double AutoStartElapsed => _startedAt < 0d ? -1d : _startedAt - _readyAt;
#endif

        /// <summary>交给输入门禁、提示界面和自动化读取的当前步骤。</summary>
        public TutorialStep Step => _progress.Read().Step;

        /// <summary>最近一次拒绝对应的提示文案。正式动作推进后清除。</summary>
        public string LastError
        {
            get
            {
                Progress state = _progress.Read();
                return state.Rejected ? HintFor(state.Step) : string.Empty;
            }
        }

        /// <summary>按现有规则入口取得战斗服务及真实棋盘。</summary>
        private IBattleService Battle => RevServices.GetRequired<IBattleService>();

        /// <summary>教学使用本次战斗的棋盘，移动和落子始终走原规则。</summary>
        public BoardModel Board => Battle.Board;

        /// <summary>教学门禁只在 GameFlow 的正式实操阶段生效。</summary>
        public bool Active => RevServices.GetRequired<GameFlow>().IsTutorialActive;

        /// <summary>实际敌棋剩余气数，棋子已离场时返回 -1。</summary>
        public int EnemyLiberties => Board.GetPiece(EnemyPosition)?.Liberties ?? -1;

        /// <summary>读真实棋盘判断指定敌子是否被围锁。</summary>
        public bool EnemyLocked => Board.GetPiece(EnemyPosition)?.IsLocked == true;

        /// <summary>落子、选中及移动步骤的合法目标格，由教程布局给出。</summary>
        public BoardPos Target
        {
            get
            {
                return Step == TutorialStep.SealLiberty ? SealPosition : Step == TutorialStep.SelectAlly ? AllyPosition : MovePosition;
            }
        }

        /// <summary>进局时在实际战斗域内创建步骤模型。同名域重入会从选牌重新开始。</summary>
        protected override void OnStart()
        {
            _progress = RevModel.CreateScoped(new Progress(TutorialStep.SelectCard), RevScope.Get(GameDomain.Battle));
        }

        /// <summary>退出棋局或重进教学时撤销本局的开战定时器。</summary>
        protected override void OnStop()
        {
            RevTimer.CancelAllOf(this);
        }

        /// <summary>选牌时唯一允许的手牌编号，其他步骤或空手牌返回 0，面板和输入门禁共用。</summary>
        internal int SelectableCardId => Step == TutorialStep.SelectCard && Battle.Hand.Count > 0 ? Battle.Hand[0].Id : 0;

        /// <summary>检查真实手牌编号。非法动作保留当前步骤并发布提示。</summary>
        public bool AllowCard(int id)
        {
            if (!Active)
            {
                return true;
            }
            return id != 0 && id == SelectableCardId || Reject();
        }

        /// <summary>只在当前步骤有棋盘动作时接受目标格。其它操作交给正常战斗流程。</summary>
        public bool AllowCell(BoardPos pos)
        {
            if (!Active)
            {
                return true;
            }
            return Step != TutorialStep.SelectCard && Step != TutorialStep.Ready && pos.Equals(Target) || Reject();
        }

        /// <summary>登记本步错误提示，重复点错时不产生多余重绘。</summary>
        private bool Reject()
        {
            if (_progress.Set(new Progress(Step, rejected: true)))
            {
                RevUI.Get<TutorialPanel>()?.RefreshView();
            }
            return false;
        }

        /// <summary>根据当前步骤选择固定提示，不为失败动作生成新的字符串。</summary>
        private static string HintFor(TutorialStep step)
        {
            return step switch
            {
                TutorialStep.SelectCard => "先点最左边高亮的剑士牌。",
                TutorialStep.SealLiberty => "把剑士放到敌人下方高亮的空格。",
                TutorialStep.SelectAlly => "点一下高亮的己方棋子。",
                TutorialStep.MoveAlly => "再点高亮空格，把选中的棋子移过去。",
                _ => "教学完成，1 秒后自动开战。"
            };
        }

        /// <summary>正式动作结束后读取真实棋面并提交教学步骤。选中事件在提交后发布给其它战斗界面。</summary>
        public void Observe()
        {
            if (!Active)
            {
                return;
            }

            TutorialStep next = Step;
            if (next == TutorialStep.SelectCard && Battle.SelectedCardId != 0)
            {
                next = TutorialStep.SealLiberty;
            }
            else if (next == TutorialStep.SealLiberty && EnemyLocked && Board.GetPiece(SealPosition)?.Side == GameSide.Player)
            {
                next = TutorialStep.SelectAlly;
            }
            else if (next == TutorialStep.SelectAlly && Battle.SelectedPieceId == Board.GetPiece(AllyPosition)?.Id)
            {
                next = TutorialStep.MoveAlly;
            }
            else if (next == TutorialStep.MoveAlly && Board.GetPiece(AllyPosition) == null &&
                Board.GetPiece(MovePosition)?.Side == GameSide.Player && EnemyLiberties == 1)
            {
                next = TutorialStep.Ready;
                _readyAt = Time.realtimeSinceStartupAsDouble;
                RevTimer.After(AutoStartDelaySeconds, TryAutoStart, domain: RevTimeDomain.Unscaled, owner: this);
            }

            // 先一起交付新步骤和清空后的提示，再沿旧顺序刷新选中态和引导层。
            _progress.Set(new Progress(next));
            RevEvent.DispatchEvent(Events.SelectionChanged);
            RevUI.Get<TutorialPanel>()?.RefreshView();
        }

        /// <summary>倒计时结束后走正式开战入口。设置或退场确认暂时占用输入时，等其关闭再试。</summary>
        private void TryAutoStart()
        {
            if (!Active || Step != TutorialStep.Ready || Battle.Phase != GamePhase.Prepare)
            {
                return;
            }
            if (RevServices.GetRequired<GameFlow>().CompleteTutorial())
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                _startedAt = Time.realtimeSinceStartupAsDouble;
#endif
                return;
            }
            RevTimer.After(.05f, TryAutoStart, domain: RevTimeDomain.Unscaled, owner: this);
        }

        /// <summary>自动化和玩家共用 BattleLogic 选牌。没有真实手牌时拒绝。</summary>
        public bool SelectCard()
        {
            return Battle.Hand.Count > 0 && RevLogic.Get<BattleLogic>().SelectCard(Battle.Hand[0].Id);
        }

        /// <summary>把坐标交给玩家共用的棋盘点击入口，返回实际执行结果。</summary>
        public bool ClickCell(int x, int y)
        {
            return RevLogic.Get<BattleLogic>().ClickBoard(new BoardPos(x, y));
        }
    }
}
