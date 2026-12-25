using System;
using System.Net.Sockets;
using Revolution.Editor;

namespace RevGame.Editor
{
    /// <summary>仅开放固定PvP配方，不暴露任意脚本或反射入口。</summary>
    public static class GamePvpAutomation
    {
        // 诊断独占自己的回环 Socket，不接触玩家连接、服务器或 Fantasy 全局 Runtime。
        private static string _receiveCheck = "尚未执行";
        private static bool _receiveCheckRunning;

        [RevAutomationAction("game.pvp.socket-check", Environment = "edit", Keys = new string[0], Description = "固定字节对照Unity的Memory与ArraySegment TCP接收，结果用socket-check-state读取")]
        public static object CheckSocket(RevAutomationRequest request)
        {
            if (_receiveCheckRunning)
            {
                throw new InvalidOperationException("接收诊断正在运行");
            }
            _receiveCheckRunning = true;
            _receiveCheck = "运行中";
            RunReceiveCheck();
            return new Result { text = _receiveCheck };
        }

        [RevAutomationAction("game.pvp.socket-check-state", Environment = "edit", Keys = new string[0], Description = "读取固定字节TCP接收对照结果")]
        public static object SocketCheckState(RevAutomationRequest request)
        {
            return new Result { text = _receiveCheck };
        }

        // async void仅作Editor动作薄适配；所有异常在此收口，Socket和超时令牌必定释放。
        private static async void RunReceiveCheck()
        {
            try
            {
                string memory = await ReceiveFixedBytes(true);
                string array = await ReceiveFixedBytes(false);
                _receiveCheck = "Memory: " + memory + "; ArraySegment: " + array;
            }
            catch (Exception error)
            {
                _receiveCheck = "诊断失败：" + error;
            }
            finally
            {
                _receiveCheckRunning = false;
            }
        }

        private static async Revolution.RevTask<string> ReceiveFixedBytes(bool useMemory)
        {
            using var listener = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            listener.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            listener.Listen(1);
            using var sender = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            sender.Connect(listener.LocalEndPoint);
            using var receiver = listener.Accept();
            // 固定内容属于协议诊断输入，不是策划数值。发送端关闭写方向，防止失败路径无限等包。
            byte[] expected = { 0x13, 0x27, 0x00, 0x18, 0xFE, 0x80, 0x31, 0x42 };
            int sent = 0;
            while (sent < expected.Length)
            {
                sent += sender.Send(expected, sent, expected.Length - sent, System.Net.Sockets.SocketFlags.None);
            }
            sender.Shutdown(System.Net.Sockets.SocketShutdown.Send);
            byte[] actual = new byte[expected.Length];
            int count = 0;
            using var cancellation = new System.Threading.CancellationTokenSource(2000);
            while (count < actual.Length)
            {
                int received = useMemory
                    ? await receiver.ReceiveAsync(new Memory<byte>(actual, count, actual.Length - count), System.Net.Sockets.SocketFlags.None, cancellation.Token)
                    : await receiver.ReceiveAsync(new ArraySegment<byte>(actual, count, actual.Length - count), System.Net.Sockets.SocketFlags.None);
                if (received == 0)
                {
                    break;
                }
                count += received;
            }
            string hex = BitConverter.ToString(actual);
            bool passed = count == expected.Length && hex == BitConverter.ToString(expected);
            return (passed ? "PASS" : "FAIL") + " count=" + count + " bytes=" + hex;
        }

        [RevAutomationAction("game.pvp.build", Environment = "edit", Keys = new string[0], Description = "制作九路围棋场景、棋盘Shader材质和联机面板")]
        public static object Build(RevAutomationRequest request)
        {
            try
            {
                return new Result { text = (string)Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("Build").Invoke(null, null) };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.ToString() ?? error.ToString());
            }
        }
        /// <summary>只导入晨光棋院入口，保留其他对战页的布局与关联资源。</summary>
        [RevAutomationAction("game.pvp.day-entry", Environment = "edit", Keys = new string[0], Description = "切分并装配晨光棋院横版菜单")]
        public static object DayEntry(RevAutomationRequest request)
        {
            var builder = Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true);
            string result = (string)builder.GetMethod("ImportDayEntry").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            return new Result { text = result };
        }

        /// <summary>单独制作鲸海藏书阁并更新图集，不重写对局和大厅。</summary>
        [RevAutomationAction("game.pvp.agent-art", Environment = "edit", Keys = new string[0], Description = "制作鲸海藏书阁设置页")]
        public static object AgentArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("ImportAgentArt").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigureAgentAtlases();
            return new Result { text = "鲸海藏书阁已装配" };
        }

        /// <summary>只导入两张联机菜单的审定素材，再按预制体实际引用更新图集。</summary>
        [RevAutomationAction("game.pvp.network-art", Environment = "edit", Keys = new string[0], Description = "制作灯桥河谷和星塔雪岭联机菜单")]
        public static object NetworkArt(RevAutomationRequest request)
        {
            var builder = Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true);
            string result = (string)builder.GetMethod("ImportNetworkArt").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigurePvpEntryAtlas();
            return new Result { text = result };
        }

        /// <summary>从 RevCLI 调用菜单和回放档案配方，避免连带重建场景或对局 HUD。</summary>
        [RevAutomationAction("game.pvp.menus", Environment = "edit", Keys = new string[0], Description = "重制对战菜单与回放档案")]
        public static object Menus(RevAutomationRequest request)
        {
            return new Result { text = (string)Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("BuildMenus").Invoke(null, null) };
        }

        /// <summary>在原工程重制决斗回放档案与独立图集，保留宿主面板。</summary>
        [RevAutomationAction("game.pvp.replay-art", Environment = "edit", Keys = new string[0], Description = "制作溪谷回放矢量稿回放档案")]
        public static object ReplayArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("ImportReplayArt").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigureReplayAtlas();
            return new Result { text = "溪谷回放矢量稿已装配" };
        }

        /// <summary>只保存玩家对战入口和回放档案两张预制体，保留其余菜单和场景。</summary>
        [RevAutomationAction("game.pvp.replay-ui-assets", Environment = "edit", Keys = new string[0],
            Description = "保存围棋教学与回放入口、回放档案预制体")]
        public static object ReplayUiAssets(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("BuildReplayUiAssets").Invoke(null, null);
        }

        [RevAutomationAction("game.pvp.agent-assets", Environment = "edit", Keys = new string[0], Description = "制作Agent设置与对局开关，保留现有Prefab GUID")]
        public static object AgentAssets(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("BuildAgentAssets").Invoke(null, null);
        }
        [RevAutomationAction("game.pvp.duel-build", Environment = "edit", Keys = new string[0], Description = "迁移决斗切片并生成晴天擂台与 RevUI HUD")]
        // 编辑器自动化桥接入口，调用同一场景构建器，避免复制场景配方。
        public static object BuildDuel(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("BuildDuel").Invoke(null, null);
        }

        /// <summary>编辑态更新胜负结算和现有 HUD 图集，不切场景。</summary>
        [RevAutomationAction("game.pvp.duel-result-assets", Environment = "edit", Keys = new string[0],
            Description = "保存决斗结算、返回按钮和 HUD 图集")]
        public static object DuelResultAssets(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("UpdateDuelResultAssets").Invoke(null, null);
        }

        [RevAutomationAction("game.pvp.match-hud", Environment = "edit", Keys = new string[0], Description = "更新围棋对局HUD与双眼图集绑定，不修改场景")]
        public static object MatchHud(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true).GetMethod("BuildMatchHud").Invoke(null, null);
        }

        /// <summary>仅更新局内决斗和计分 UI，保留原有对局场景。</summary>
        [RevAutomationAction("game.pvp.duel-ui", Environment = "edit", Keys = new string[0], Description = "更新决斗 HUD 和局内计分挑战控件")]
        public static object RefreshDuelUi(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("RefreshDuelUi").Invoke(null, null);
        }

        /// <summary>调用固定的决斗准备面板制作配方，不接收任意脚本或保存路径。</summary>
        [RevAutomationAction("game.pvp.duel-prep", Environment = "edit", Keys = new string[0], Description = "保存决斗角色选择与双人加载预制体")]
        public static object BuildDuelPrep(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("BuildDuelPreparationPanels").Invoke(null, null);
        }

        /// <summary>将现有决斗场景的角色帧序列保存到场景组件。</summary>
        [RevAutomationAction("game.pvp.duel-sprites", Environment = "edit", Keys = new string[0], Description = "为现有决斗场景绑定两席的动画帧")]
        public static object BindDuelSprites(RevAutomationRequest request)
        {
            return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("BindExistingDuelSpriteSequences").Invoke(null, null);
        }

        /// <summary>只开放固定的鸦术离屏预览，输出到本工程的临时目录。</summary>
        [RevAutomationAction("game.pvp.raven-preview", Environment = "edit", Keys = new string[0], Description = "离屏预览鸦鸦三招与鸦印")]
        public static object PreviewRavenSkills(RevAutomationRequest request)
        {
            try
            {
                return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                    .GetMethod("PreviewRavenSkills").Invoke(null, null);
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.ToString() ?? error.ToString());
            }
        }

        /// <summary>校验决斗的真实切片和动画引用，打包并读回内置角色图集。</summary>
        [RevAutomationAction("game.pvp.duel-atlas", Environment = "edit", Keys = new string[0], Description = "构建内置决斗 Sprite Atlas V2 并核对两席动画切片")]
        public static object BuildDuelFighterAtlas(RevAutomationRequest request)
        {
            try
            {
                return Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                    .GetMethod("BuildDuelFighterAtlas").Invoke(null, null);
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.ToString() ?? error.ToString());
            }
        }

        /// <summary>给 RevCLI 的固定入口，只执行项目中已审查的双背景配方。</summary>
        /// <summary>只更新对战画境贴图及其直接消费者，保留关卡场景和棋局布局。</summary>
        [RevAutomationAction("game.pvp.themes", Environment = "edit", Keys = new string[0], Description = "导入九路棋盘与背景选择控件并绑定两套主题")]
        public static object BuildThemes(RevAutomationRequest request)
        {
            var builder = Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true);
            return new Result { text = (string)builder.GetMethod("BuildThemes").Invoke(null, null) };
        }

        [RevAutomationAction("game.pvp.arena-backgrounds", Environment = "edit", Keys = new string[0], Description = "更新决斗擂台与围棋无尽神殿的背景 Shader 绑定")]
        public static object ArenaBackgrounds(RevAutomationRequest request)
        {
            string result = (string)Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("BuildArenaBackgrounds").Invoke(null, null);
            return new Result { text = result };
        }

        /// <summary>调用安卓测试包装配入口，检查 ARMv7 原生插件和网络权限。</summary>
        [RevAutomationAction("game.pvp.android-duel-prepare", Environment = "edit", Keys = new string[0], Description = "装配安卓 Mono 决斗原生库和网络权限")]
        public static object PrepareAndroidDuel(RevAutomationRequest request)
        {
            string result = (string)Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("PrepareAndroidDuelTest").Invoke(null, null);
            return new Result { text = result };
        }

        /// <summary>通过内存桥发起平台切换，等待由 CLI 状态检查完成。</summary>
        [RevAutomationAction("game.pvp.android-duel-target", Environment = "edit", Keys = new string[0], Description = "异步切换到 Android")]
        public static object SelectAndroidDuelTarget(RevAutomationRequest request)
        {
            string result = (string)Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("SelectAndroidDuelTarget").Invoke(null, null);
            return new Result { text = result };
        }

        /// <summary>固定的 Android Mono 测试包构建入口，输出真实构建清单。</summary>
        [RevAutomationAction("game.pvp.android-duel-player", Environment = "edit", Keys = new[] { "path" }, Description = "构建 Android Mono 决斗开发 APK")]
        public static object BuildAndroidDuelPlayer(RevAutomationRequest request)
        {
            var options = UnityEngine.JsonUtility.FromJson<AndroidDuelPlayerOptions>(request.payloadJson);
            string result = (string)Type.GetType("RevGame.Editor.GamePvpBuild, Assembly-CSharp-Editor", true)
                .GetMethod("BuildAndroidDuelTest").Invoke(null, new object[] { options.path });
            return new Result { text = result };
        }

        [Serializable]
        private sealed class AndroidDuelPlayerOptions
        {
            public string path;
        }

        [Serializable]
        private sealed class Result
        {
            public string text;
        }
    }
}
