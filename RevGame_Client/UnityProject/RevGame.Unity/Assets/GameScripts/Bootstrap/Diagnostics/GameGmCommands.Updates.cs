#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using RevGame.Flow;
using Revolution;

namespace RevGame.Bootstrap
{
    /// <summary>逻辑和资源使用同一个更新会话。GM 只暴露可信的检查、确认、读回和恢复操作。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>每次执行都取得当前游戏流程的会话，退出 Play 后不再持有上次的下载对象。</summary>
        private static GameUpdates Updates => RevServices.GetRequired<GameFlow>().Updates;

        /// <summary>登记到宿主原有命令账本。跨帧请求先看接单结果，再用当前版本读到 busy=False。</summary>
        private static void RegisterUpdateCommands()
        {
            RegisterCommand("热更新/当前版本", "查看当前与目标版本、下载状态和最后结果", _ => Updates.Status());
            RegisterCommand("热更新/检查更新", "空闲大厅检查本渠道签名清单，不下载补丁", _ => Updates.Check());
            RegisterCommand("热更新/下载更新", "仅下载上次核对的完整版本，重启生效", _ => Updates.Download());
            RegisterCommand("热更新/取消下载", "撤销检查或下载，等待网络任务释放", _ => Updates.Cancel());
            RegisterCommand("热更新/取消待更新", "撤销已完成的待启用版本，保持本次活动版本", _ => Updates.CancelPending());
            RegisterCommand("热更新/补丁列表", "显示本版已知方法、签名和执行路径", _ => Updates.List());
            RegisterCommand("热更新/补丁详情", "方法编号，例如 Endless.OpeningOrder",
                args => RevPatch.Details(args.Str(0, "")), RevGMArg.Str("方法编号"));
            RegisterCommand("热更新/执行统计", "可选 1 开启计数或 0 关闭，无参数只读取当前统计", args =>
            {
                if (!args.IsEmpty)
                {
                    RevPatch.CollectMetrics = args.Bool(0, false);
                }
                return RevPatch.Status();
            }, RevGMArg.Int("开启", -1));
            RegisterCommand("热更新/性能对照", "空闲大厅比较原生、未命中与实际命中，参数为每批调用数 1024 到 65536",
                args => RevServices.GetRequired<GameFlow>().Screen == Core.GameScreen.Home && !Updates.Busy
                    ? RevPatchPerformance.Compare(args.Int(0, 8192)) : "请回到空闲大厅后测量。", RevGMArg.Int("次数", 8192));
            RegisterCommand("热更新/快速预览", "测试包在空闲大厅输入电脑私网 IPv4 和端口，例如 192.168.1.20 8765",
                args => Updates.QuickPreview(args.Str(0, ""), args.Int(1, 8765)), RevGMArg.Str("电脑IPv4"), RevGMArg.Int("端口", 8765));
            RegisterCommand("热更新/确认预览", "确认本次即时预览，未确认退出会回退", _ => Updates.ConfirmPreview());
            RegisterCommand("热更新/更新记录", "读取最近的版本操作和自动恢复记录", _ => Updates.History);
            RegisterCommand("热更新/回退版本", "下次启动恢复前一份已确认的代码和资源", _ => Updates.Rollback());
            RegisterCommand("热更新/恢复内置版本", "下次启动恢复原始程序和配套资源，不改玩家存档", _ => Updates.RestoreBuiltin());
        }
    }
}
#endif
