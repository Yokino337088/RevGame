// 编辑器的旁路心跳单独发布。任务回执、HTTP 身份和确认仍走原桥接路径。
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace Revolution.Editor
{
    /// <summary>每个 Editor 域拥有一个写者和一个待写槽。只有交接快照时短暂持锁，文件操作不持锁。</summary>
    internal sealed class RevEndpointPublisher
    {
        /// <summary>保护停机标记、待写文本及回执计数，等待期间释放锁。</summary>
        private readonly object _gate = new object();
        /// <summary>只有收到首次心跳才建立工作线程。</summary>
        private Thread _writer;
        /// <summary>该域固定的目标绝对路径。</summary>
        private string _path;
        /// <summary>尚未开始写的最新 JSON。已领取的内容由写者局部变量持有。</summary>
        private string _pending;
        /// <summary>停止后不再接单，禁止旧域在新域启动后继续替换端点。</summary>
        private bool _stopping;
        /// <summary>待写槽被更新状态覆盖的次数，仅统计尚未执行的心跳。</summary>
        private int _merged;
        /// <summary>后台已完成的替换次数。</summary>
        private int _committed;
        /// <summary>完整重试仍失败的次数。下一秒会再次发布最新状态。</summary>
        private int _failed;
        /// <summary>最近一次写入经过的时钟刻度，含后台重试。</summary>
        private long _lastIo;
        /// <summary>最近一次尚未在主线程报告的错误，不包含端点内容。</summary>
        private string _error;

        /// <summary>主线程交出不可变文本。即使磁盘正忙，下一次发布也只替换未领取的一份。</summary>
        internal void Publish(string path, string json, long started)
        {
            string error;
            lock (_gate)
            {
                if (_stopping)
                {
                    return;
                }
                if (_writer == null)
                {
                    _path = path;
                    var thread = new Thread(Consume) { IsBackground = true, Name = "Revolution endpoint" };
                    thread.Start();
                    _writer = thread;
                }
                if (_pending != null)
                {
                    _merged++;
                }
                _pending = json;
                Monitor.Pulse(_gate);
                error = _error;
                _error = null;
                RevFrameBudget.RecordHeartbeat(Stopwatch.GetTimestamp() - started, _lastIo, _committed, _merged, _failed);
            }
            if (error != null)
            {
                UnityEngine.Debug.LogWarning("Revolution 心跳未发布，保留上一份有效端点。原因为 " + error);
            }
        }

        /// <summary>在普通后台线程处理文件，不调用 Editor 或游戏 API。失败只影响这一个快照。</summary>
        private void Consume()
        {
            string temp = _path + ".tmp";
            var utf8 = new UTF8Encoding(false);
            while (true)
            {
                string json;
                lock (_gate)
                {
                    while (!_stopping && _pending == null)
                    {
                        Monitor.Wait(_gate);
                    }
                    if (_stopping)
                    {
                        return;
                    }
                    json = _pending;
                    _pending = null;
                }
                long started = Stopwatch.GetTimestamp();
                string failure = null;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path));
                    File.WriteAllText(temp, json, utf8);
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            if (File.Exists(_path))
                            {
                                File.Replace(temp, _path, null);
                            }
                            else
                            {
                                File.Move(temp, _path);
                            }
                            break;
                        }
                        catch (IOException) when (attempt < 7)
                        {
                            // 只让后台写者退避，停机可唤醒等待。已有新快照时也不必一直等满间隔。
                            lock (_gate)
                            {
                                if (!_stopping)
                                {
                                    Monitor.Wait(_gate, 10 * (attempt + 1));
                                }
                                if (_stopping)
                                {
                                    throw;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    failure = ex.GetType().Name;
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception cleanup)
                    {
                        failure += " / " + cleanup.GetType().Name;
                    }
                }
                lock (_gate)
                {
                    _lastIo = Stopwatch.GetTimestamp() - started;
                    if (failure == null)
                    {
                        _committed++;
                    }
                    else
                    {
                        _failed++;
                        _error = failure;
                    }
                }
            }
        }

        /// <summary>仅在域卸载和退出时交接。丢弃待写心跳，等占用临时文件的唯一写者离开后才能清理端点。</summary>
        internal void Stop()
        {
            Thread writer;
            lock (_gate)
            {
                _stopping = true;
                _pending = null;
                writer = _writer;
                Monitor.PulseAll(_gate);
            }
            writer?.Join();
        }
    }
}
