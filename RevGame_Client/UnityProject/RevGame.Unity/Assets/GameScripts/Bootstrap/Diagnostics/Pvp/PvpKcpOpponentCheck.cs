#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Revolution;

namespace RevGame.Pvp
{
    /// <summary>独立Scene/Session的真实KCP对手，只通过服务器操作，不共享玩家棋盘或Runtime.Session。</summary>
    internal sealed class PvpKcpOpponentCheck : IDisposable
    {
        /// <summary>保存规则，供诊断用例读取。</summary>
        private readonly string _rules;
        /// <summary>保存贴目，供诊断用例读取。</summary>
        private readonly int _komi;
        /// <summary>跟踪诊断用例的长游戏是否成立。</summary>
        private readonly bool _longGame;
        /// <summary>保存场景，供诊断用例读取。</summary>
        private Scene _scene;
        /// <summary>保存会话，供诊断用例读取。</summary>
        private Session _session;
        /// <summary>跟踪诊断用例的已释放是否成立。</summary>
        private bool _disposed;
        /// <summary>跟踪诊断用例的已连接是否成立。</summary>
        private bool _connected;
        /// <summary>保存错误，供诊断用例读取。</summary>
        private string _error = "";
        /// <summary>保存时序，供诊断用例读取。</summary>
        private int _sequence;
        /// <summary>保存哈希，供诊断用例读取。</summary>
        private string _hash = "";
        /// <summary>保存房间，供诊断用例读取。</summary>
        private string _room = "";

        /// <summary>用给定的规则、贴目、否建立对战 KCP 对手检查的初始状态。</summary>
        internal PvpKcpOpponentCheck(string rules, int komi, bool longGame = false)
        {
            _rules = rules;
            _komi = komi;
            _longGame = longGame;
        }

        /// <summary>启动当前诊断用例。</summary>
        internal void Start()
        {
            Run().Coroutine();
        }

        /// <summary>汇总诊断用例当前可观察的状态，供诊断或显示读取。</summary>
        internal object State()
        {
            return new Dictionary<string, object>
            {
                ["matchesPlayer"] = _sequence == RevServices.GetRequired<PvpService>().Core?.Sequence && _hash == RevServices.GetRequired<PvpService>().Core?.StateHash.ToString(),
                ["running"] = !_disposed, ["connected"] = _connected, ["error"] = _error,
                ["sequence"] = _sequence, ["stateHash"] = _hash, ["roomId"] = _room, ["transport"] = "Fantasy.KCP"
            };
        }

        /// <summary>执行当前诊断用例，等待该异步操作结束后交付结果。</summary>
        private async FTask Run()
        {
            try
            {
                // 主客户端已初始化Fantasy；独立Scene的销毁只收走测试对手，不关闭全局Runtime。
                _scene = await Scene.Create();
                if (_disposed)
                {
                    _scene.Dispose();
                    return;
                }
                _session = _scene.Connect("127.0.0.1:20000", NetworkProtocolType.KCP,
                    () => _connected = true, () => _error = "KCP连接失败", () => _connected = false, false);
                float deadline = UnityEngine.Time.realtimeSinceStartup + 300;
                while (!_connected && !_disposed && _error.Length == 0 && UnityEngine.Time.realtimeSinceStartup < deadline)
                {
                    await RevTask.Delay(100);
                }
                if (_disposed || !_connected)
                {
                    return;
                }
                // 围棋兼容探针刻意声明不支持决斗；真实决斗的 KCP 验证走单独的探针。
                using (var hello = await _session.C2G_GoHelloRequest(GoCore.MatchProtocolVersion, "KCP验收对手", "", _rules, "rookie", supportsDelta: false, duelFingerprint: 0))
                {
                    Require(hello.ErrorCode == 0, hello.Reason);
                }
                using (var match = await _session.C2G_GoMatchRequest(false, localRating: 0))
                {
                    Require(match.ErrorCode == 0, match.Reason);
                }
                while (!_disposed && _connected && UnityEngine.Time.realtimeSinceStartup < deadline)
                {
                    using var sync = await _session.C2G_GoSyncRequest();
                    Require(sync.ErrorCode == 0, sync.Reason);
                    var state = sync.State;
                    if (state != null && state.RoomId.Length > 0)
                    {
                        var core = GoCore.CreateMatch(_komi);
                        foreach (var move in state.Commands)
                        {
                            Require(core.StateHash.ToString() == move.PreviousHash, "重放前指纹不一致");
                            Require(core.TryApply((GoAction)move.Kind, (GoSide)move.Side, move.X, move.Y, out _), "规则重放拒绝");
                            Require(core.StateHash.ToString() == move.ResultHash, "重放后指纹不一致");
                        }
                        _sequence = core.Sequence;
                        _hash = core.StateHash.ToString();
                        _room = state.RoomId;
                        GoSide side = (GoSide)state.MySide;
                        bool expansion = core.Phase == GoPhase.Expanding;
                        bool turn = state.Phase == "playing" && (core.Phase == GoPhase.Playing || expansion) && core.Turn == side;
                        if (turn)
                        {
                            string before = core.StateHash.ToString();
                            GoAction action = expansion ? GoAction.SkipExpansion : GoAction.Pass;
                            int x = -1, y = -1;
                            if (_longGame && !expansion)
                            {
                                for (int point = 0; point < GoCore.PointCount; point++)
                                {
                                    if (core.Clone().TryPlay(side, point % 9, point / 9, out _))
                                    {
                                        action = GoAction.Play;
                                        x = point % 9;
                                        y = point / 9;
                                        break;
                                    }
                                }
                            }
                            Require(core.TryApply(action, side, x, y, out _), "对手动作拒绝");
                            var command = new GoRelayCommand { Sequence = core.Sequence, Side = (int)side, Kind = (int)action,
                                X = x, Y = y, ElapsedMs = 0, Payload = "", PreviousHash = before, ResultHash = core.StateHash.ToString() };
                            using var response = await _session.C2G_GoCommandRequest(_room, command);
                            Require(response.ErrorCode == 0, response.Reason);
                        }
                    }
                    // 只调度开发态对手轮询，不改变生产计时配置；失败/退出由Dispose令旧循环失效。
                    await RevTask.Delay(300);
                }
            }
            catch (Exception error)
            {
                if (!_disposed)
                {
                    _error = error.Message;
                    RevLog.Warn("KCP对手检查失败：" + _error, "Pvp");
                }
            }
            finally
            {
                Dispose();
            }
        }

        /// <summary>执行要求，处理本次诊断用例操作。</summary>
        private static void Require(bool value, string reason)
        {
            if (!value)
            {
                throw new InvalidOperationException(reason);
            }
        }

        /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
        public void Dispose()
        {
            _disposed = true;
            _connected = false;
            _scene?.Dispose();
            _scene = null;
            _session = null;
        }
    }
}
#endif
