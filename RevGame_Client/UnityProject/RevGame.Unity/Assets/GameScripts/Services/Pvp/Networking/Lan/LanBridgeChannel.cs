using System;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#else
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Threading;
using Revolution;
#endif

namespace RevGame.Pvp.Networking
{
    /// <summary>一轮发现持有一条桥接连接。网页调用浏览器 WebSocket，原生客户端通过系统 WebSocket 接入同一协议。</summary>
    internal sealed class LanBridgeChannel : IDisposable
    {
        /// <summary>与中转和游戏信封一致的单条字节上限。</summary>
        internal const int Capacity = 16384;
        /// <summary>握手与发包只在连接正常时推进。</summary>
        internal bool Open { get; private set; }
        /// <summary>关闭后的回调不能再把连接改成已就绪。</summary>
        internal bool Closed { get; private set; }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>网页端独立连接编号，晚到的旧事件只作用于旧连接。</summary>
        private readonly int _handle;
        /// <summary>浏览器一次最多拷贝一个完整的游戏信封。</summary>
        private readonly byte[] _buffer = new byte[Capacity];

        /// <summary>宿主页是否提供 WebSocket 和局域网桥所需的浏览器接口。</summary>
        internal static bool BrowserSupported => RevLanSupported() != 0;

        /// <summary>查询浏览器接口，查询期间没有网络请求。</summary>
        [DllImport("__Internal")] private static extern int RevLanSupported();
        /// <summary>浏览器按当前页面或局域网入口中的私网地址连接固定服务。</summary>
        [DllImport("__Internal")] private static extern int RevLanOpen();
        /// <summary>读取下一条数据的长度。负值表示等待、已连接或已关闭。</summary>
        [DllImport("__Internal")] private static extern int RevLanRead(int handle, byte[] data, int capacity);
        /// <summary>尝试把一条完整信封放入浏览器写队列。</summary>
        [DllImport("__Internal")] private static extern int RevLanSend(int handle, byte[] data, int length);
        /// <summary>撤销浏览器回调并关闭这次连接。</summary>
        [DllImport("__Internal")] private static extern void RevLanClose(int handle);
#else
        /// <summary>原生端每个会话只开一个 WebSocket，关闭时会取消未完成的收发。</summary>
        private readonly ClientWebSocket _socket = new ClientWebSocket();
        /// <summary>主线程轮询前暂存的完整消息，控制峰值与队列积压。</summary>
        private readonly Queue<byte[]> _inbox = new Queue<byte[]>();
        /// <summary>顺序写队列，当前消息写完才会发下一条。</summary>
        private readonly Queue<byte[]> _sending = new Queue<byte[]>();
        /// <summary>限制读写积压的条数，满时交给断线收尾，避免漏掉单条棋步。</summary>
        private const int QueueLimit = 64;
#endif

        /// <summary>显式开始连接。原生地址取自同网信标的实际来源，网页只读取自己的入口地址。</summary>
        internal LanBridgeChannel(string host)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            _handle = RevLanOpen();
            Closed = _handle <= 0;
#else
            _socket.Options.Proxy = null;
            _socket.Options.AddSubProtocol("revgame-lan-v1");
            ConnectAndReadAsync(host).Forget();
#endif
        }

        /// <summary>取出一条完整消息。本次没有可读数据时返回空，由外部按截止时间判断是否继续。</summary>
        internal byte[] Read()
        {
            if (Closed)
            {
                return null;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            int length = RevLanRead(_handle, _buffer, _buffer.Length);
            if (length == -1)
            {
                Dispose();
                return null;
            }
            Open = length >= 0;
            if (length <= 0)
            {
                return null;
            }
            var bytes = new byte[length];
            Array.Copy(_buffer, bytes, length);
            return bytes;
#else
            return _inbox.Count == 0 ? null : _inbox.Dequeue();
#endif
        }

        /// <summary>提交一条完整的二进制信封。写入失败时中止会话，禁止下一条消息越过失败的消息。</summary>
        internal bool Send(byte[] bytes)
        {
            if (!Open || Closed || bytes.Length > Capacity)
            {
                return false;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            if (RevLanSend(_handle, bytes, bytes.Length) != 1)
            {
                Dispose();
                return false;
            }
#else
            if (_sending.Count >= QueueLimit)
            {
                Dispose();
                return false;
            }
            _sending.Enqueue(bytes);
            if (_sending.Count == 1)
            {
                WriteAsync().Forget();
            }
#endif
            return !Closed;
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        /// <summary>接入桥后按完整消息读取。使用 Unity 的同步上下文回到主线程，跨帧只持有本连接的缓冲。</summary>
        private async RevTask ConnectAndReadAsync(string host)
        {
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6)))
                {
                    await _socket.ConnectAsync(new Uri("ws://" + host + ":47780/revgame/lan/v1"), timeout.Token);
                }
                if (Closed)
                {
                    return;
                }
                Open = true;
                var buffer = new byte[Capacity];
                while (!Closed)
                {
                    int count = 0;
                    WebSocketReceiveResult frame;
                    do
                    {
                        if (count >= Capacity)
                        {
                            return;
                        }
                        frame = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer, count, Capacity - count), CancellationToken.None);
                        if (Closed || frame.MessageType != WebSocketMessageType.Binary)
                        {
                            return;
                        }
                        count += frame.Count;
                    } while (!frame.EndOfMessage);
                    if (count == 0 || _inbox.Count >= QueueLimit)
                    {
                        return;
                    }
                    var bytes = new byte[count];
                    Array.Copy(buffer, bytes, count);
                    _inbox.Enqueue(bytes);
                }
            }
            catch (Exception error) when (IsSocketFailure(error))
            {
                // 由传输器在下一次 Poll 处理连接断开及邀请回收。
            }
            finally
            {
                Dispose();
            }
        }

        /// <summary>串行发送。队首在等待期间仍留在队列里，后续提交无需另起第二个发送协程。</summary>
        private async RevTask WriteAsync()
        {
            try
            {
                while (!Closed && _sending.Count > 0)
                {
                    await _socket.SendAsync(new ArraySegment<byte>(_sending.Peek()), WebSocketMessageType.Binary, true, CancellationToken.None);
                    if (!Closed)
                    {
                        _sending.Dequeue();
                    }
                }
            }
            catch (Exception error) when (IsSocketFailure(error))
            {
                Dispose();
            }
        }

        /// <summary>系统网络故障、连接已关闭和取消都由会话收尾。</summary>
        private static bool IsSocketFailure(Exception error)
        {
            return error is WebSocketException || error is OperationCanceledException || error is InvalidOperationException ||
                error is System.IO.IOException || error is System.Net.Sockets.SocketException || error is NotSupportedException;
        }
#endif

        /// <summary>回收本代连接并释放待处理数据，重复关闭安全。</summary>
        public void Dispose()
        {
            if (Closed)
            {
                return;
            }
            Closed = true;
            Open = false;
#if UNITY_WEBGL && !UNITY_EDITOR
            RevLanClose(_handle);
#else
            _socket.Dispose();
            _inbox.Clear();
            _sending.Clear();
#endif
        }
    }
}
