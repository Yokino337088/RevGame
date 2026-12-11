using System;

namespace RevGame.Pvp
{
    /// <summary>本部分集中实现对战服务中的教学相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class PvpService
    {
        /// <summary>当前教学的完成回调，只在实际走完最后一步时调用一次。</summary>
        private Action _tutorialCompleted;

        /// <summary>空闲围棋域内的教学会话，使用练习棋盘，生命周期由本服务管理。</summary>
        public PvpTutorial Tutorial { get; private set; }

        /// <summary>进入剧情前可查询的教学许可。对局、配对、邀请和已有练习均优先。</summary>
        public bool CanStartTutorial => !_disposed && Config != null && Tutorial == null && Core == null &&
            !Queued && !Connected && !_leaving && Lan == null && _server == null;

        /// <summary>九路场景加载后清理旧扩张表现并建立独立练习。已有对局或邀请时保持原会话。</summary>
        public bool StartTutorial(Action completed)
        {
            if (!CanStartTutorial)
            {
                return false;
            }
            ResetExpansionPresentation();
            Tutorial = new PvpTutorial(Config.komiHalfPoints);
            _tutorialCompleted = completed;
            Revision++;
            return true;
        }

        /// <summary>进入下一课。最后一步先移交完成凭据，再释放当前练习。</summary>
        public bool AdvanceTutorial()
        {
            if (Tutorial == null || !Tutorial.Continue())
            {
                return false;
            }
            if (Tutorial.Completed)
            {
                Action completed = _tutorialCompleted;
                ExitTutorial();
                completed?.Invoke();
            }
            else
            {
                Revision++;
            }
            return true;
        }

        /// <summary>由教学按钮执行普通停手或跳过扩张，棋盘随练习结果更新。</summary>
        public bool PassTutorial()
        {
            if (Tutorial == null)
            {
                return false;
            }
            bool accepted = Tutorial.Pass();
            Revision++;
            return accepted;
        }

        /// <summary>在教学数子阶段提交真实确认，保留最终盘面供玩家查看。</summary>
        public bool ConfirmTutorialScore()
        {
            if (Tutorial == null)
            {
                return false;
            }
            bool accepted = Tutorial.ConfirmScore();
            Revision++;
            return accepted;
        }

        /// <summary>从本课初始盘面重练并清掉旧动画，保持已经记录的首次选择。</summary>
        public bool RetryTutorial()
        {
            if (Tutorial == null || !Tutorial.Retry())
            {
                return false;
            }
            ResetExpansionPresentation();
            Revision++;
            return true;
        }

        /// <summary>退出或退域时释放练习、动画和回调，允许以后从头重看。</summary>
        public bool ExitTutorial()
        {
            if (Tutorial == null)
            {
                return false;
            }
            Tutorial = null;
            _tutorialCompleted = null;
            ResetExpansionPresentation();
            Revision++;
            return true;
        }
    }
}
