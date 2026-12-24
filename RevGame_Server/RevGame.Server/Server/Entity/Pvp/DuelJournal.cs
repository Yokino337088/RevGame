#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RevGame.Pvp.Duel;

// 服务器独有的输入存档。已封邮箱保留招式等待期限，重启时清掉持续方向。
internal partial struct DuelInputMailbox
{
    // 只写入已经执行的水位和仍待释放的招式，跳跃不从已封帧重复生成。
    internal void WriteSealed(BinaryWriter writer)
    {
        writer.Write(Sequence);
        writer.Write(ActionSequence);
        writer.Write(_action);
        writer.Write(ActionUntil);
    }

    // 校验后恢复冻结邮箱，期限仍按原逻辑帧计算。
    internal static DuelInputMailbox ReadSealed(BinaryReader reader)
    {
        var box = new DuelInputMailbox { Sequence = reader.ReadInt32() };
        int actionId = reader.ReadInt32();
        int action = reader.ReadInt32();
        int until = reader.ReadInt32();
        if (box.Sequence < 0 || actionId < 0 || actionId > box.Sequence || action < 0 ||
            action > DuelCorePipe.MaxActionInput || (actionId == 0) != (action == 0) || until < 0)
        {
            throw new InvalidDataException("决斗邮箱损坏");
        }
        box.RestoreAction(actionId, action, until);
        return box;
    }
}

// 冻结队列只保存尚未交给邮箱的连续部分。
internal sealed partial class DuelOrderedInputs
{
    // 输入按序写入，旧探针的单字模式没有冗余队尾。
    internal void WriteTail(BinaryWriter writer, int confirmed)
    {
        int count = _ordered ? _received - confirmed : 0;
        writer.Write(count);
        for (int i = 1; i <= count; i++)
        {
            writer.Write(_words[(confirmed + i) % _words.Length]);
        }
    }

    // 只在校验过整条记录后重建待执行槽位，不重复提交已封口序号。
    internal static DuelOrderedInputs ReadTail(BinaryReader reader, int confirmed)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > DuelInputStream.Width || confirmed >= int.MaxValue - count)
        {
            throw new InvalidDataException("决斗输入范围无效");
        }
        var inputs = new DuelOrderedInputs();
        inputs.Resume(confirmed + count);
        for (int i = 1; i <= count; i++)
        {
            int word = reader.ReadInt32();
            if (word != DuelInputStream.Skip && !DuelCorePipe.ValidInput(word))
            {
                throw new InvalidDataException("决斗输入字无效");
            }
            inputs._words[(confirmed + i) % inputs._words.Length] = word;
        }
        return inputs;
    }
}

// 日志只从正式开战后开始，恢复阵容不重新跑选角计时。
internal sealed partial class DuelPreparation
{
    // 场景就绪位由新会话重新提交，不能从磁盘直接放行。
    internal void RestoreReleased(DuelRole black, DuelRole white)
    {
        _state.black = black;
        _state.white = white;
        _state.locked = _present = BothSeats;
        _state.blackLoad = _state.whiteLoad = 100;
        Change(DuelPrepPhase.Released, 0);
    }
}

// 服务器持久化部分只编入服务端和独立验证工程，Unity 不持有文件句柄。
public sealed partial class DuelAuthority
{
    /// <summary>单房单写者。追加记录涵盖新帧、输入水位和检查点，刷盘成功后才能发送回复。</summary>
    public sealed class Journal : IDisposable
    {
        // 文件格式版本；规则指纹和局号在每条记录中独立核对。
        private const int Magic = 0x44574C01;
        // 每次最多追加当前追帧预算内的帧和一个完整原生检查点。
        private const int MaxBytes = 8192;
        // 持久卷上的独占写入流，生命周期与战斗实体一致。
        private readonly FileStream _file;
        // 每个房间复用编码缓冲，避免输入高峰反复创建大数组。
        private readonly MemoryStream _buffer = new MemoryStream(MaxBytes);
        // 全进程共享磁盘并发上限。同一个日志始终只有一份写盘任务。
        private static readonly SemaphoreSlim DiskSlots = new SemaphoreSlim(4);
        // 分组提交最多包含十六个连续逻辑帧，旧的单轮提交记录仍可读取。
        internal const int MaxFramesPerRecord = 16;
        // 文件内连续提交序号，阻止记录缺失或重复。
        private long _serial;
        // 已发布的最后一帧。
        private int _through;
        // 上一个完整检查点的位置。
        private int _anchor = -1;
        // 前一条摘要将输入变更与已落盘历史关联。
        private byte[] _previous = new byte[32];

        // 新对局不得覆盖同名旧日志；恢复必须打开已有文件。
        private Journal(string path, FileMode mode)
        {
            _file = new FileStream(path, mode, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
        }

        // 线上在首次就绪时打开新文件，实际内容交给后台提交。
        internal static Journal Start(string path)
        {
            return new Journal(path, FileMode.CreateNew);
        }

        /// <summary>离线验证使用的同步入口。首次双就绪后写入完整基线。</summary>
        public static Journal Create(string path, DuelAuthority world, long[] epochs)
        {
            var journal = new Journal(path, FileMode.CreateNew);
            try
            {
                journal.Commit(world, epochs);
                return journal;
            }
            catch
            {
                journal.Dispose();
                throw;
            }
        }

        /// <summary>原生执行完成或输入入窗后提交。任何写入失败由调用方冻结房间。</summary>
        public void Commit(DuelAuthority world, long[] epochs)
        {
            Write(Stage(world, epochs));
        }

        /// <summary>所属 Battle 线程生成不可变记录。原生句柄和输入邮箱留在原线程。</summary>
        internal byte[] Stage(DuelAuthority world, long[] epochs)
        {
            int count = world.Frame - _through;
            if (count < 0 || count > MaxFramesPerRecord)
            {
                throw new InvalidDataException("帧日志提交不连续");
            }
            _buffer.SetLength(0);
            using var w = new BinaryWriter(_buffer, Encoding.UTF8, true);
            w.Write(Magic);
            w.Write(NetworkFingerprint);
            w.Write(world.Id);
            w.Write(_serial + 1);
            w.Write(_previous);
            w.Write((int)world._judge.FirstRole);
            w.Write((int)world._judge.SecondRole);
            w.Write(_through);
            w.Write(count);
            for (int i = _through; i < world.Frame; i++)
            {
                var row = world._frames[i];
                w.Write(row.Packed);
                w.Write(row.Hash);
                w.Write(row.FirstHit);
                w.Write(row.SecondHit);
            }
            bool full = _anchor < 0 || world.Frame - _anchor >= DuelRecoverySnapshot.Interval;
            byte[] checkpoint = full ? world.SaveCheckpoint() : Array.Empty<byte>();
            w.Write(checkpoint.Length);
            w.Write(checkpoint);
            w.Write(world._hashMismatchFrame);
            for (int i = 0; i < 2; i++)
            {
                w.Write(epochs[i]);
                w.Write(world._hashAccepted[i]);
                w.Write(world._sampleBase[i]);
                w.Write(world._offered[i]);
                bool frozen = world._frozen[i] != null;
                var box = frozen ? world._resumeInputs[i] : world._sealedInputs[i];
                box.WriteSealed(w);
                (world._frozen[i] ?? world._ordered[i]).WriteTail(w, box.Sequence);
            }
            w.Flush();
            int length = checked((int)_buffer.Length);
            if (length > MaxBytes)
            {
                throw new InvalidDataException("决斗日志记录过大");
            }
            var body = _buffer.GetBuffer().AsSpan(0, length);
            byte[] digest = SHA256.HashData(body);
            // 写线程只持有完整字节，不读可变世界。沿用现有文件布局与摘要链。
            var record = new byte[8 + length + digest.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(0, 4), length);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(4, 4), ~length);
            body.CopyTo(record.AsSpan(8));
            digest.CopyTo(record, 8 + length);
            _previous = digest;
            _serial++;
            _through = world.Frame;
            if (full)
            {
                _anchor = _through;
            }
            return record;
        }

        // 每份提交只刷一次盘。失败的任务由场景观察，不能再向该文件排入后续记录。
        private void Write(byte[] record)
        {
            _file.Write(record);
            _file.Flush(true);
        }

        // 只在后台等待磁盘名额。每房间的顺序由调用方保证。
        internal Task WriteAsync(byte[] record)
        {
            return Task.Run(async () =>
            {
                await DiskSlots.WaitAsync().ConfigureAwait(false);
                try
                {
                    Write(record);
                }
                finally
                {
                    DiskSlots.Release();
                }
            });
        }

        /// <summary>扫描摘要链建立历史，只从最近完整快照执行后续增量。失败不向场景发布候选实例。</summary>
        public static Journal Open(string path, string id, long[] epochs, out DuelAuthority world)
        {
            var journal = new Journal(path, FileMode.Open);
            DuelAuthority? candidate = null;
            try
            {
                candidate = new DuelAuthority(id);
                long[] restored = new long[2];
                journal.Load(candidate, restored);
                restored.CopyTo(epochs, 0);
                world = candidate;
                return journal;
            }
            catch
            {
                candidate?.Dispose();
                journal.Dispose();
                throw;
            }
        }

        // 只允许文件末尾存在一次未写完的追加。完整记录校验失败时不能静默跳过。
        private void Load(DuelAuthority world, long[] epochs)
        {
            using var input = new BinaryReader(_file, Encoding.UTF8, true);
            byte[] checkpoint = Array.Empty<byte>();
            long valid = 0;
            while (_file.Length - valid >= 8)
            {
                int length = input.ReadInt32();
                if (input.ReadInt32() != ~length || length <= 0 || length > MaxBytes)
                {
                    throw new InvalidDataException("决斗日志长度损坏");
                }
                if (_file.Length - _file.Position < length + 32)
                {
                    break;
                }
                byte[] body = input.ReadBytes(length);
                byte[] digest = input.ReadBytes(32);
                if (!SHA256.HashData(body).AsSpan().SequenceEqual(digest))
                {
                    throw new InvalidDataException("决斗日志摘要不一致");
                }
                using var r = new BinaryReader(new MemoryStream(body));
                if (r.ReadInt32() != Magic || r.ReadInt32() != NetworkFingerprint || r.ReadString() != world.Id ||
                    r.ReadInt64() != ++_serial || !r.ReadBytes(32).AsSpan().SequenceEqual(_previous))
                {
                    throw new InvalidDataException("决斗日志版本、房间或顺序不符");
                }
                _previous = digest;
                var black = (DuelRole)r.ReadInt32();
                var white = (DuelRole)r.ReadInt32();
                if (_serial == 1)
                {
                    world._preparation.RestoreReleased(black, white);
                    world.PrepareRoster(world._preparation.Read(0));
                }
                if (world._judge.FirstRole != black || world._judge.SecondRole != white || r.ReadInt32() != world.Frame)
                {
                    throw new InvalidDataException("决斗阵容或帧序错误");
                }
                int count = r.ReadInt32();
                if (count < 0 || count > MaxFramesPerRecord)
                {
                    throw new InvalidDataException("决斗增量数量错误");
                }
                for (int i = 0; i < count; i++)
                {
                    world._frames.Add(new DuelReplayFrame(world.Frame + 1, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                }
                int bytes = r.ReadInt32();
                if (bytes < 0 || bytes > DuelCorePipe.MaxCheckpointBytes)
                {
                    throw new InvalidDataException("原生检查点长度错误");
                }
                if (bytes > 0)
                {
                    _anchor = world.Frame;
                    checkpoint = r.ReadBytes(bytes);
                }
                world._hashMismatchFrame = r.ReadInt32();
                for (int seat = 0; seat < 2; seat++)
                {
                    epochs[seat] = r.ReadInt64();
                    world._hashAccepted[seat] = r.ReadInt32();
                    world._sampleBase[seat] = r.ReadInt32();
                    world._offered[seat] = r.ReadInt32();
                    world._resumeInputs[seat] = DuelInputMailbox.ReadSealed(r);
                    world._frozen[seat] = DuelOrderedInputs.ReadTail(r, world._resumeInputs[seat].Sequence);
                }
                if (r.BaseStream.Position != length)
                {
                    throw new InvalidDataException("决斗日志存在额外字段");
                }
                valid = _file.Position;
            }
            if (_anchor < 0 || world.Frame - _anchor >= DuelRecoverySnapshot.Interval ||
                !world._judge.TryRestoreCheckpoint(checkpoint) || world.Snapshot.Frame != _anchor ||
                (_anchor > 0 && world.Snapshot.Hash != world._frames[_anchor - 1].Hash))
            {
                throw new InvalidDataException("决斗完整快照不可恢复");
            }
            for (int i = _anchor; i < world.Frame; i++)
            {
                var row = world._frames[i];
                world._judge.Append(row.Frame, row.Packed);
                if (world.Snapshot.Hash != row.Hash || world.Snapshot.FirstHit != row.FirstHit || world.Snapshot.SecondHit != row.SecondHit)
                {
                    throw new InvalidDataException("决斗增量复算分歧");
                }
            }
            _through = world.Frame;
            if (_file.Length != valid)
            {
                _file.SetLength(valid);
                _file.Flush(true);
            }
            _file.Position = valid;
        }

        // 未提交的内存状态不得在销毁时补写。
        public void Dispose()
        {
            _file.Dispose();
            _buffer.Dispose();
        }
    }
}

/// <summary>同一房间最多一份写盘任务和一组待合并的状态。只在 Battle 线程更新可见提交序号。</summary>
internal sealed class DuelCommitGroup : IDisposable
{
    // 相近的接收、封帧与对账合并，避免每个包各等一次刷盘。
    internal const int DelayMs = 15;
    // 盘慢时只限制本房间。附加一次调度最多三帧，仍在日志单记录上限内。
    internal const int FrameLimit = 8;
    // 每房间的单一 WAL，释放前等待已交给后台的任务归还句柄。
    private readonly DuelAuthority.Journal _journal;
    // 生产写入器负责并发限制，回归可依次放行不同批次。
    private readonly Func<byte[], Task> _write;
    // 当前唯一的后台任务。
    private Task? _inFlight;
    // 后台任务涵盖的最后一个序号及帧号。
    private long _writing;
    // 后台任务已经编码到的执行帧。
    private int _writingFrame;
    // 当前收集组最早可开始写入的单调毫秒。
    private long _due;
    // 最近一组已接纳的内存修改，回复用它作为发布条件。
    internal long Latest { get; private set; }
    // 只有后台完整写入并刷盘后由场景前移。
    internal long Durable { get; private set; }
    // 已确认持久化的逻辑帧号。
    internal int DurableFrame { get; private set; }
    // 只在有等待写入或正在写入时保留轮询。
    internal bool Pending => Latest != Durable;

    // Open 从已验证历史进入，Start 从帧零创建。
    internal DuelCommitGroup(DuelAuthority.Journal journal, int frame, Func<byte[], Task>? write = null)
    {
        _journal = journal;
        _write = write ?? journal.WriteAsync;
        DurableFrame = frame;
    }

    // 所有还没有编码的修改共享一个序号。编码后的新输入自然进入下一组。
    internal void Dirty(long now, int delayMs = DelayMs)
    {
        if (Latest == _writing)
        {
            Latest++;
            _due = now + Math.Clamp(delayMs, 0, DelayMs);
        }
    }

    // 检查后台结果和下一批是否到期。抛出时业务冻结并拒绝所有未发布结果。
    internal void Poll(DuelAuthority world, long[] epochs, long now, Action? notify = null)
    {
        if (_inFlight != null)
        {
            if (!_inFlight.IsCompleted)
            {
                return;
            }
            _inFlight.GetAwaiter().GetResult();
            _inFlight = null;
            Durable = _writing;
            DurableFrame = _writingFrame;
        }
        if (Latest != _writing && now >= _due)
        {
            byte[] record = _journal.Stage(world, epochs);
            _writing = Latest;
            _writingFrame = world.Frame;
            _inFlight = _write(record);
            // 只通知所属场景回来检查，结果和异常仍由下一次 Poll 统一接收。
            if (notify != null)
            {
                _ = _inFlight.ContinueWith(static (_, state) => ((Action)state!).Invoke(), notify,
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    // 已交给后台的任务只拥有字节和日志。退出时无须等待磁盘，也不会关闭正在使用的句柄。
    public void Dispose()
    {
        if (_inFlight == null)
        {
            _journal.Dispose();
            return;
        }
        _ = _inFlight.ContinueWith(completed =>
        {
            _ = completed.Exception;
            _journal.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
