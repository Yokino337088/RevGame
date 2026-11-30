using System;
using System.IO;

namespace RevGame.Pvp.Duel
{
    /// <summary>离线播放拥有自己的原生实例和显示环。固定逻辑步来自文件，时钟只决定何时送下一帧。</summary>
    internal sealed class DuelReplayPlayer : IDisposable
    {
        /// <summary>只读帧源和结算信息。</summary>
        private readonly DuelReplayArchive _archive;
        /// <summary>独立原生模拟，和真人房间、电脑输入及预测实例无共享。</summary>
        private readonly DuelCorePipe _core;
        /// <summary>尚未消费的非缩放秒数。</summary>
        private double _elapsed;
        /// <summary>每个原生步的时间长度，单位为秒。</summary>
        private const double StepSeconds = DuelConfig.FrameMs / 1000d;
        /// <summary>只写入已校验帧的显示环，复用实战插值。</summary>
        internal DuelPlayback Display { get; } = new DuelPlayback();
        /// <summary>保存者的结算视角和两席名称。</summary>
        internal DuelReplayInfo Info => _archive.Info;
        /// <summary>首个不一致的帧或规则错误。错误后停止执行，允许退出。</summary>
        internal string Error { get; private set; } = "";
        /// <summary>对账成功并已发布给显示环的快照。</summary>
        internal DuelSnapshot VerifiedSnapshot { get; private set; }

        /// <summary>用录像中的编号和角色建立帧零，等待画面就绪后才开始走时钟。</summary>
        internal DuelReplayPlayer(DuelReplayArchive archive)
        {
            _archive = archive;
            var replay = archive.Replay;
            _core = new DuelCorePipe(replay.DuelId, replay.FirstRole, replay.SecondRole);
            VerifiedSnapshot = _core.Snapshot;
            Display.Record(VerifiedSnapshot);
        }

        /// <summary>按显示帧预算推进连续命令。后台恢复最多追赶有限步，下一帧继续。</summary>
        internal void Tick(float delta)
        {
            if (Error.Length != 0 || _core.Snapshot.Frame >= Info.frames)
            {
                return;
            }
            _elapsed += Math.Min(.25, Math.Max(0, delta));
            try
            {
                while (_elapsed >= StepSeconds && _core.Snapshot.Frame < Info.frames)
                {
                    _elapsed -= StepSeconds;
                    _archive.Replay.Step(_core);
                    DuelSnapshot snapshot = _core.Snapshot;
                    if ((snapshot.Frame == Info.frames && snapshot.Result != Info.result) ||
                        (snapshot.Frame < Info.frames && snapshot.Result != 0))
                    {
                        throw new InvalidDataException("回放终局与记录不一致");
                    }
                    VerifiedSnapshot = snapshot;
                    Display.Record(snapshot);
                }
            }
            catch (Exception error)
            {
                Error = error.Message;
            }
        }

        /// <summary>回放域退出时归还原生实例。</summary>
        public void Dispose()
        {
            _core.Dispose();
        }
    }
}
