using System;
using System.Globalization;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>常驻积分存档。战斗服务决定新总量，RevModel 合并高频增长并在检查点写入旧键。</summary>
    public sealed class ScoreProgressStore : IScoreProgress, IDisposable
    {
        /// <summary>正式玩家总积分。长整数保持已有十进制字符串格式。</summary>
        private const string ProductionKey = "RevGame.Score.Total.v1";

        /// <summary>最新非负积分的权威运行时模型，随本服务释放。</summary>
        private readonly RevModelStore<long> _model;

        /// <summary>本次会话最新已提交的永久积分，包括还在合并窗口里的增长。</summary>
        public long Total => _model.Read();

        /// <summary>按正式键恢复并启用自动保存。启动根拥有本服务。</summary>
        public ScoreProgressStore() : this(ProductionKey)
        {
        }

        /// <summary>显式键供隔离持久化验收，2 秒非缩放窗口合并击杀、暴击等高频更新。</summary>
        public ScoreProgressStore(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("积分存档键不能为空", nameof(key));
            }
            _model = RevModel.CreatePersistent(
                () => ReadTotal(key), (in long total) => WriteTotal(key, in total), delaySeconds: 2f);
        }

        /// <summary>只接收增长后的总量。旧动画、重复和迟到结果不会覆盖最新积分。</summary>
        public void Record(long total)
        {
            if (total > Total)
            {
                _model.Set(total);
            }
        }

        /// <summary>结算、退出战斗和退出游戏等安全检查点立即提交已改变的总量。</summary>
        public void Flush()
        {
            _model.Flush();
        }

        /// <summary>读取旧格式。非法或负数按 0 展示，下一次真实增长时由模型重建。</summary>
        private static long ReadTotal(string key)
        {
            string saved = PlayerPrefs.GetString(key, "0");
            if (!long.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out long total) || total < 0)
            {
                RevLog.Warn("永久积分存档无效，按0显示；下一次真实得分后重建。", "RevGame");
                return 0;
            }
            return total;
        }

        /// <summary>仅在检查点转成字符串并落盘，击中时更新内存，保留旧档兼容。</summary>
        private static void WriteTotal(string key, in long total)
        {
            PlayerPrefs.SetString(key, total.ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
        }

        /// <summary>释放时提交一次待保存数据并释放框架检查点。</summary>
        public void Dispose()
        {
            _model.Dispose();
        }
    }
}
