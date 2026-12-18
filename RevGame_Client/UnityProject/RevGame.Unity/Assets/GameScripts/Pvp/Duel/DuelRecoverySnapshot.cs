using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace RevGame.Pvp.Duel
{
    /// <summary>服务器只保留一个完整原生检查点，恢复请求到达时拼上后续命令。数据不经过实时帧窗口。</summary>
    internal sealed class DuelRecoverySnapshot
    {
        // 每八步覆盖一次，尾段最多七步，落在一轮追帧的步数上限内。
        internal const int Interval = 8;
        // 独立格式编号，避免把普通输入数组解成恢复数据。
        private const int Magic = 0x44525301;
        // 包头依次记录版本、起止帧和指纹、末步输入、检查点长度及两项序号。
        private const int Header = 10;
        // SHA-256 覆盖全部小端整数和检查点，末尾保留八个字。
        internal const int DigestWords = 8;
        // 每局固定复用原生输出空间，不随对局长度增长。
        private readonly byte[] _bytes = new byte[DuelCorePipe.MaxCheckpointBytes];
        // 最近一次有效写入的字节数，零表示没有可发布的检查点。
        private int _size;
        // 检查点是这一帧完成结算后的状态。
        private int _frame;

        // 只从成功封帧的权威实例取得完整世界，不读取预测副本。
        internal void Capture(DuelCorePipe core)
        {
            _size = 0;
            try
            {
                _size = core.SaveCheckpoint(_bytes);
                _frame = core.Snapshot.Frame;
            }
            catch (InvalidOperationException)
            {
                // 可选快照不可用不能中止已成功的封帧。恢复请求还可以从完整历史重建。
                _size = 0;
            }
        }

        // 从上次全量之后的第一步开始写入，每一步都带原始命令和执行后指纹。
        internal int[] Encode(DuelCorePipe core, List<DuelReplayFrame> history, int confirmed, int received)
        {
            int end = core.Snapshot.Frame;
            if (end == 0)
            {
                return Array.Empty<int>();
            }
            if (_size == 0 || _frame > end || end - _frame >= Interval)
            {
                Capture(core);
                if (_size == 0)
                {
                    return Array.Empty<int>();
                }
            }
            int start = Header + (_size + 3) / 4;
            var data = new int[start + (end - _frame) * 2 + DigestWords];
            data[0] = Magic;
            data[1] = DuelAuthority.NetworkFingerprint;
            data[2] = _frame;
            data[3] = history[_frame - 1].Hash;
            data[4] = end;
            data[5] = core.Snapshot.Hash;
            data[6] = history[end - 1].Packed;
            data[7] = _size;
            data[8] = confirmed;
            data[9] = received;
            for (int i = 0; i < _size; i++)
            {
                data[Header + i / 4] |= _bytes[i] << (8 * (i % 4));
            }
            for (int i = _frame; i < end; i++)
            {
                data[start++] = history[i].Packed;
                data[start++] = history[i].Hash;
            }
            WriteDigest(data);
            return data;
        }

        // 末尾固定预留八个字，快照和录像页使用同一种校验格式。
        internal static void WriteDigest(int[] data)
        {
            Digest(data).CopyTo(data, data.Length - DigestWords);
        }

        // 调用者已检查消息大小，再逐字核对摘要。
        internal static bool ValidDigest(int[] data)
        {
            int[] digest = Digest(data);
            for (int i = 0; i < DigestWords; i++)
            {
                if (digest[i] != data[data.Length - DigestWords + i])
                {
                    return false;
                }
            }
            return true;
        }

        // 传输按整数序列编码，计算摘要时显式还原小端顺序，避免依赖宿主内存布局。
        private static int[] Digest(int[] data)
        {
            var bytes = new byte[(data.Length - DigestWords) * 4];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(data[i / 4] >> (8 * (i % 4)));
            }
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(bytes);
            var result = new int[DigestWords];
            for (int i = 0; i < hash.Length; i++)
            {
                result[i / 4] |= hash[i] << (8 * (i % 4));
            }
            return result;
        }

        // 调用方独占返回的候选世界。任何一步失败都释放候选，现场仍停在原基线。
        internal static DuelCorePipe Restore(DuelReply reply, out int anchor, out int lastPacked)
        {
            int[] data = reply.frames;
            if (data == null || data.Length < Header + DigestWords || data[0] != Magic ||
                data[1] != DuelAuthority.NetworkFingerprint || data[2] <= 0 || data[4] < data[2] ||
                data[4] - data[2] >= Interval || data[7] <= 0 || data[7] > DuelCorePipe.MaxCheckpointBytes ||
                data[8] != reply.inputAckSequence || data[9] != reply.pendingActionSequence ||
                data[8] < 0 || data[9] < data[8] || data[9] - data[8] > DuelInputStream.Width ||
                reply.preparation == null || reply.preparation.phase != DuelPrepPhase.Released)
            {
                throw new InvalidDataException("决斗快照头无效");
            }
            anchor = data[2];
            lastPacked = data[6];
            int offset = Header + (data[7] + 3) / 4;
            if (data.Length != offset + (data[4] - anchor) * 2 + DigestWords ||
                !DuelCorePipe.ValidInput(lastPacked & DuelCorePipe.InputMask) ||
                !DuelCorePipe.ValidInput(lastPacked >> DuelCorePipe.InputBits))
            {
                throw new InvalidDataException("决斗快照边界无效");
            }
            if (!ValidDigest(data))
            {
                throw new InvalidDataException("决斗快照校验失败");
            }
            var bytes = new byte[data[7]];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(data[Header + i / 4] >> (8 * (i % 4)));
            }
            var core = new DuelCorePipe(reply.id, reply.preparation.black, reply.preparation.white);
            try
            {
                if (!core.TryRestoreCheckpoint(bytes) || core.Snapshot.Frame != anchor ||
                    core.Snapshot.Hash != data[3] || core.Snapshot.Result != 0)
                {
                    throw new InvalidDataException("决斗检查点与原局不一致");
                }
                while (core.Snapshot.Frame < data[4])
                {
                    int packed = data[offset++];
                    if (!DuelCorePipe.ValidInput(packed & DuelCorePipe.InputMask) ||
                        !DuelCorePipe.ValidInput(packed >> DuelCorePipe.InputBits))
                    {
                        throw new InvalidDataException("决斗增量包含非法输入");
                    }
                    core.Append(core.Snapshot.Frame + 1, packed);
                    if (core.Snapshot.Hash != data[offset++] || core.Snapshot.Result != 0)
                    {
                        throw new InvalidDataException("决斗增量复算分歧");
                    }
                }
                if (core.Snapshot.Hash != data[5])
                {
                    throw new InvalidDataException("决斗冻结帧不一致");
                }
                return core;
            }
            catch
            {
                core.Dispose();
                throw;
            }
        }
    }
}
