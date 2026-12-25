using System;
using RevGame.Core;
using Revolution;
using UnityEngine;

namespace RevGame.Flow
{
    /// <summary>每个远征域只持有一个下一章任务，战斗开始前先撤销并等待下载器归还文件。</summary>
    public sealed partial class BattleLogic
    {
        /// <summary>备战稳定时间和失败重试的最早时刻。</summary>
        private float _nextDownloadTime;
        /// <summary>额度不足时暂停本局自动预取至下月，主动下载仍由服务端实时判断。</summary>
        private DateTime _quotaRetryUtc;
        /// <summary>正在准备的章号，零表示没有后台请求。</summary>
        private int _fetching;
        /// <summary>停止本次下载的信号，在新任务开始前才重置。</summary>
        private bool _stopDownload;
        /// <summary>记住玩家的一次开始点击，等待下载退出后再正式开战。</summary>
        private bool _startAfterDownload;
        /// <summary>开战意图只属于点击时的章回，跳过或换章后失效。</summary>
        private int _requestedRound, _requestedChapter;
        /// <summary>只在章节或回合改变时重新计时。</summary>
        private int _observedChapter, _observedRound;
        /// <summary>已收到的本次传输进度。</summary>
        private int _downloadPercent;

        /// <summary>诊断只读取内存，不触发补包。</summary>
        internal string DownloadStatus => $"当前章={_observedChapter} 预取章={_fetching} 进度={_downloadPercent}% 等待停机={_startAfterDownload}";

        /// <summary>只允许前台、非蜂窝网络且玩家处在可操作的准备阶段。</summary>
        private bool AllowDownload(GameFlow flow)
        {
#if UNITY_EDITOR
            if (RevBundleGroups.PreviewOffline)
            {
                return false;
            }
#endif
            return IsRunning && !flow.IsGameplayBlocked && !flow.IsTutorialActive && flow.Screen == GameScreen.Battle
                && Battle.Phase == GamePhase.Prepare && Application.isFocused
                && Application.internetReachability == NetworkReachability.ReachableViaLocalAreaNetwork;
        }

        /// <summary>准备期每帧只看状态和时钟。调度前先处理玩家的开战意图。</summary>
        private void TickChapterDownload()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (_observedChapter != Battle.Chapter || _observedRound != Battle.Round)
            {
                _observedChapter = Battle.Chapter;
                _observedRound = Battle.Round;
                _nextDownloadTime = Time.unscaledTime + 1.5f;
            }
            if (_startAfterDownload)
            {
                if (!RevBundleGroups.Busy && _fetching == 0)
                {
                    _startAfterDownload = false;
                    _nextDownloadTime = Time.unscaledTime + 1.5f;
                    if (Battle.Chapter == _requestedChapter && Battle.Round == _requestedRound)
                    {
                        BeginBattle();
                    }
                }
                return;
            }
            int next = _observedChapter + 1;
            if (_fetching != 0 || RevBundleGroups.Busy || next > Consts.ChapterCount || flow.PreparedChapter == next ||
                Time.unscaledTime < _nextDownloadTime)
            {
                return;
            }
            // 空闲条件不符合时降频探测，避免每帧读取网络类型。
            _nextDownloadTime = Time.unscaledTime + 1f;
            if (DateTime.UtcNow >= _quotaRetryUtc && AllowDownload(flow) && flow.NeedsChapter(next))
            {
                PrefetchAsync(flow, next).Forget();
            }
        }

        /// <summary>仅把下一章写入本地并登记路径，不提前创建战斗视图或切换音乐。</summary>
        private async RevTask PrefetchAsync(GameFlow flow, int next)
        {
            _fetching = next;
            _stopDownload = false;
            _downloadPercent = 0;
            bool Cancelled() => _stopDownload || !AllowDownload(flow) || Battle.Chapter + 1 != next;
            try
            {
                await RevBundleGroups.EnsureGroupAsync(GameFlow.ChapterGroup(next),
                    (done, total) => _downloadPercent = total > 0 ? (int)(100 * done / total) : 100, Cancelled);
                if (!Cancelled())
                {
                    flow.PreparedChapter = next;
                }
            }
            catch (OperationCanceledException)
            {
                // 暂停、开战或切场均可中止，保留已经校验的内容。
            }
            catch (Exception error)
            {
                RevLog.Warn("下一章预取暂停：" + error.Message, "RevGame");
                // 后台任务不弹窗，也不在每个备战回合反复请求已耗尽的月度额度。
                if (RevGame.UI.GameDownloads.IsBudgetDenied(error))
                {
                    DateTime now = DateTime.UtcNow;
                    _quotaRetryUtc = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
                }
                _nextDownloadTime = Time.unscaledTime + 30f;
            }
            finally
            {
                _fetching = 0;
            }
        }

        /// <summary>退出后迟到的回调不能向下一局提交完成标记。</summary>
        private void StopChapterDownload()
        {
            _stopDownload = true;
            _startAfterDownload = false;
            var flow = RevServices.Get<GameFlow>();
            if (flow != null)
            {
                flow.PreparedChapter = 0;
            }
        }
    }
}
