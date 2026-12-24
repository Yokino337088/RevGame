using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace RevGame.Pvp.Duel
{
    /// <summary>每席一份双向认证状态。仅授权实时输入、探测和已持久化的帧，不接受登录或结算命令。</summary>
    public sealed class DuelWire : IDisposable
    {
        // Fantasy 的 KCP 首字节只有 1 至 7，独立版本字节防止误分流。
        public const byte Magic = 0xD6;
        // 最大载荷限定为三十二个定宽字段；头部携带方向、类型、路由号、包序号。
        public const int MaxBytes = 16 + 32 * 4 + 32;
        // 路由号只用于查找授权，不代替认证。
        public readonly long Id;
        // 密钥只在本席主会话就绪时取得，绝不写入录像或存档。
        private readonly HMACSHA256 _mac;
        // 主动方向由实例角色决定，避免把自己的报文反射回来。
        private readonly byte _side;
        // 每次重发分配新包号，逻辑按钮编号仍保持不变。
        private int _sent;
        // 接收窗口右沿。
        private int _highest;
        // 最近六十四个包号的去重位图。
        private ulong _seen;
        // 首次收到的较新包才能改变回程绑定。
        public bool Newest { get; private set; }
        // 经认证确认的缺口累计值，后续迟到包会修正最近窗口。
        public int Holes { get; private set; }
        // 到达顺序被打乱的包数。
        public int Reordered { get; private set; }

        // 解析由主会话发放的独立路由号和本席授权。
        public DuelWire(string grant, bool server)
        {
            byte[] raw = Convert.FromBase64String(grant);
            if (raw.Length != 40)
            {
                throw new ArgumentException("实时授权长度错误");
            }
            Id = BinaryPrimitives.ReadInt64LittleEndian(raw);
            var key = new byte[32];
            Array.Copy(raw, 8, key, 0, 32);
            _mac = new HMACSHA256(key);
            Array.Clear(raw, 0, raw.Length);
            Array.Clear(key, 0, key.Length);
            _side = server ? (byte)1 : (byte)0;
        }

        // 所有数字均使用小端。尾部覆盖完整头和正文，长度由实际数据报限定。
        public byte[] Seal(byte kind, ReadOnlySpan<int> words)
        {
            if (words.Length > 32 || _sent == int.MaxValue)
            {
                throw new InvalidOperationException("实时通道需要重新授权");
            }
            int length = 16 + words.Length * 4;
            byte[] data = new byte[length + 32];
            data[0] = Magic;
            data[1] = 1;
            data[2] = _side;
            data[3] = kind;
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(4), Id);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12), ++_sent);
            for (int i = 0; i < words.Length; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16 + i * 4), words[i]);
            }
            _mac.ComputeHash(data, 0, length).CopyTo(data, length);
            return data;
        }

        // 先认证再移动接收上界。允许不同包乱序进入帧窗口，不允许旧包重复执行。
        public bool Open(byte[] data, int size, Span<int> words, out byte kind, out int count)
        {
            kind = 0;
            count = 0;
            if (size < 48 || size > MaxBytes || size > data.Length || size % 4 != 0 ||
                data[0] != Magic || data[1] != 1 || data[2] != 1 - _side ||
                BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(4)) != Id || (size - 48) / 4 > words.Length)
            {
                return false;
            }
            int number = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
            int delta = number > 0 ? number - _highest : -64;
            if (delta <= -64 || (delta <= 0 && (_seen & (1UL << -delta)) != 0) ||
                !CryptographicOperations.FixedTimeEquals(_mac.ComputeHash(data, 0, size - 32), data.AsSpan(size - 32, 32)))
            {
                return false;
            }
            Newest = delta > 0;
            if (Newest)
            {
                Holes += delta - 1;
                _seen = delta >= 64 ? 1UL : (_seen << delta) | 1UL;
                _highest = number;
            }
            else
            {
                Reordered++;
                Holes = Math.Max(0, Holes - 1);
                _seen |= 1UL << -delta;
            }
            count = (size - 48) / 4;
            kind = data[3];
            for (int i = 0; i < count; i++)
            {
                words[i] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16 + i * 4));
            }
            return true;
        }

        // 换会话立即释放授权。
        public void Dispose()
        {
            _mac.Dispose();
        }
    }

    /// <summary>主线程持有的实时端点。双 KCP 对照与 UDP 共用相同的帧号、授权、按钮及回退状态机。</summary>
    public sealed class DuelRealtime : IDisposable
    {
        // 最近一秒的链路变化决定冗余，累计丢包不能让余下整局锁死在最高档。
        private long _gradeAt;
        // 分档时的累计缺口基线。
        private int _oldHoles;
        // 分档时的乱序基线。
        private int _oldReordered;
        // 连续稳定才逐级减少冗余。
        private int _stable;
        // 正常两帧，抖动四帧，高延迟或明显丢包六帧。
        public int Copies { get; private set; } = 3;

        // 探测和正式数据共享重放保护，探测包不带任何操作。
        private readonly DuelWire _wire;
        // 房间由主链绑定，数据包不能改写。
        private readonly string _room;
        // UDP 只连接 KCP 主链的公开地址。
        private readonly Socket _socket;
        // 双 KCP 实验由调用者提供第二条会话，避免绑定具体平台。
        private readonly Action<byte[]> _second;
        // 固定长度的读缓冲，超大包直接拒绝。
        private readonly byte[] _buffer = new byte[1024];
        // 只交付已认证的连续帧段。
        private readonly Action<DuelReply, int, int> _deliver;
        // 最近一次探测发送时间。
        private long _pingAt = -10000;
        // 最近通过双向探测的时刻。
        private long _pongAt = -10000;
        // 最近收到持续推进的实时帧的时刻。
        private long _frameAt = -10000;
        // 已见的最大实时尾帧。
        private int _tail;
        // 上传的选择性确认基线。
        private int _through;
        // 基线以后已经收到的帧，每位代表一个绝对帧。
        private int _mask;
        // 每次回退前已验证的最新探测号。
        private int _echo;
        // 回退后忽略网络里残留的旧探测响应。
        private int _floor;
        // 本轮发送的探测编号。
        private int _ping;
        // 通道只在双向可用时接管输入。
        public bool Active { get; private set; }
        // 累计接管次数。
        public int Activations { get; private set; }
        // 通道中断或超时次数。
        public int Fallbacks { get; private set; }
        // 已交付的下行实时包数。
        public int Packets { get; private set; }
        // 定向补洞交付的批次数。
        public int Repairs { get; private set; }
        // 估计当前往返，仅用于客户端调度。
        public double Rtt { get; private set; }
        // 已出现的序号缺口，不代表最终网络丢包率。
        public int Holes => _wire.Holes;
        // 迟到包数量。
        public int Reordered => _wire.Reordered;

        // 探测阶段仍让现有 KCP 正常工作，直到服务器完成回声。
        public DuelRealtime(string room, string grant, IPEndPoint endpoint, Action<DuelReply, int, int> deliver, Action<byte[]> second = null)
        {
            _room = room;
            _deliver = deliver;
            _second = second;
            _wire = new DuelWire(grant, false);
            if (second == null)
            {
                _socket = new Socket(endpoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                try
                {
                    _socket.Connect(endpoint);
                    _socket.Blocking = false;
                }
                catch
                {
                    _socket.Dispose();
                    _wire.Dispose();
                    throw;
                }
            }
        }

        // 用权威窗口真实连续上界和接收位图更新补洞请求。
        public void Observe(int through, int mask)
        {
            _through = through;
            _mask = mask;
        }

        // 检查活动超时和恢复探测。每次最多消费三十二包，避免追赶时占满渲染周期。
        public void Poll(long now)
        {
            try
            {
                for (int i = 0; i < 32 && _socket != null && _socket.Poll(0, SelectMode.SelectRead); i++)
                {
                    Receive(_buffer, _socket.Receive(_buffer), now);
                }
                if (Active && (now - _pongAt > Math.Max(900, Rtt * 2 + 300) || now - _frameAt > Math.Max(650, Rtt + 300)))
                {
                    FallBack();
                }
                if (now - _pingAt >= (Active ? 300 : 220))
                {
                    _pingAt = now;
                    Span<int> probe = stackalloc int[3] { ++_ping, (int)now, Active ? 1 : 0 };
                    Send(_wire.Seal(1, probe));
                }
            }
            catch (SocketException)
            {
                FallBack();
            }
        }

        // 只有普通实时输入可绕开 RPC。带对账、读段、恢复和结算的请求留在主连接。
        public bool TrySend(int stamp, int sequence, long first, long second, long now)
        {
            if (!Active)
            {
                return false;
            }
            try
            {
                if (now >= _gradeAt)
                {
                    int lost = Holes - _oldHoles;
                    int disorder = Reordered - _oldReordered;
                    int target = Rtt > 400 || lost > 1 ? 6 : Rtt > 150 || disorder > 1 || lost > 0 ? 4 : 2;
                    if (target >= Copies || ++_stable >= 3)
                    {
                        Copies = target;
                        _stable = 0;
                    }
                    _gradeAt = now + 1000;
                    _oldHoles = Holes;
                    _oldReordered = Reordered;
                }
                Span<int> input = stackalloc int[10] { stamp, sequence, (int)first, (int)(first >> 32),
                    (int)second, (int)(second >> 32), _through, _mask, Copies, (int)now };
                Send(_wire.Seal(2, input));
                return true;
            }
            catch (SocketException)
            {
                FallBack();
                return false;
            }
        }

        // 同一份报文只通过当前模式的一条链路上行。
        private void Send(byte[] data)
        {
            if (_second != null)
            {
                _second(data);
            }
            else
            {
                _socket.Send(data);
            }
        }

        // 下行分为探测、权威尾帧和选择性修复，补段永远不能伪造按钮回执。
        public void Receive(byte[] data, int size, long now)
        {
            Span<int> words = stackalloc int[32];
            if (!_wire.Open(data, size, words, out byte kind, out int count))
            {
                return;
            }
            if (kind == 1 && count == 2 && words[0] > _floor && words[0] > _echo && words[0] <= _ping)
            {
                uint age = unchecked((uint)((int)now - words[1]));
                if (age > 1800)
                {
                    return;
                }
                Rtt = Rtt == 0 ? age : Rtt + (age - Rtt) / 8;
                _echo = words[0];
                _pongAt = now;
                if (!Active)
                {
                    Active = true;
                    Activations++;
                    _frameAt = now;
                }
                return;
            }
            if ((kind != 3 && kind != 4) || count <= 10 || count > 16 || words[0] < count - 10)
            {
                return;
            }
            int end = words[0];
            bool repair = kind == 4;
            if (end > _tail && !repair)
            {
                _tail = end;
                _frameAt = now;
            }
            Packets++;
            if (repair)
            {
                Repairs++;
            }
            _deliver(new DuelReply { id = _room, readyMask = 3, afterFrame = end - count + 10,
                frames = words.Slice(10, count - 10).ToArray(), inputAckFrame = repair ? 0 : end,
                inputAckSequence = words[1], receivedSequence = words[2], pendingActionSequence = words[3],
                pendingActionUntil = words[4], motionStamp = words[5], motionFrame = words[6], commitMs = words[7] },
                words[8], words[9]);
        }

        // 禁用实时发送期间继续走原主链。重新探测成功也不重置按钮身份。
        public void FallBack()
        {
            if (Active)
            {
                Fallbacks++;
            }
            Active = false;
            _floor = _ping;
        }

        // 结束连接时同时关闭独立端口和授权。
        public void Dispose()
        {
            _socket?.Dispose();
            _wire.Dispose();
        }
    }
}
