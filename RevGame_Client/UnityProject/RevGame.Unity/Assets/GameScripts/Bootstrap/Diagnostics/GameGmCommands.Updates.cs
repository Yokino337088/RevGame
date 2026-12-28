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
            RegisterResourceUpdateCommands();
        }

        /// <summary>目录查询只观察当前快照，计划明细只读本次检查结果。维护操作与玩家按钮走完全相同的大厅入口。</summary>
        private static void RegisterResourceUpdateCommands()
        {
            RegisterCommand("热更新/资源目录", "查看本机活动资源目录，每页十个包，传 0 查看全部",
                args => Updates.ResourceCatalog(false, false, args.Int(0, 1)), RevGMArg.Int("页码", 1));
            RegisterCommand("热更新/核心资源状态", "核心资源数量、大小和未就绪项，传 0 查看全部",
                args => Updates.ResourceCatalog(true, false, args.Int(0, 1)), RevGMArg.Int("页码", 1));
            RegisterCommand("热更新/资源覆盖列表", "当前挂载的外部资源，传 0 查看全部",
                args => Updates.ResourceCatalog(false, true, args.Int(0, 1)), RevGMArg.Int("页码", 1));
            RegisterCommand("热更新/资源详情", "输入物理包名，例如 ui_loading，查看摘要、字节和验证状态",
                args => Updates.ResourceInfo(args.Str(0, ""), false, false), RevGMArg.Str("物理包名"));
            RegisterCommand("热更新/资源来源", "输入物理包名，例如 ui_lobby，查看内置、离线或缓存来源",
                args => Updates.ResourceInfo(args.Str(0, ""), true, false), RevGMArg.Str("物理包名"));
            RegisterCommand("热更新/资源依赖", "输入物理包名，例如 ui_loading，查看直接及全部依赖",
                args => Updates.ResourceInfo(args.Str(0, ""), false, true), RevGMArg.Str("物理包名"));
            RegisterCommand("热更新/更新明细", "先检查更新，再按页查看候选方法、资源、组名和缺失字节，0 为全部",
                args => Updates.ChangeList(false, args.Int(0, 1)), RevGMArg.Int("页码", 1));
            RegisterCommand("热更新/缓存统计", "只读本机资源占用和断点，等当前版本 busy=False 后看统计结果", _ => Updates.InspectCache());
            RegisterCommand("热更新/检查修复", "本地检查当前核心和已安装玩法，不下载，结束后查看修复明细", _ => Updates.CheckRepair());
            RegisterCommand("热更新/修复明细", "查看已核验的当前版缺口，传 0 查看全部",
                args => Updates.ChangeList(true, args.Int(0, 1)), RevGMArg.Int("页码", 1));
            RegisterCommand("热更新/修复当前资源", "确认下载上次核验的缺口，仅补齐当前版必需资源", _ => Updates.RepairInstalled());
            RegisterCommand("热更新/清理历史缓存", "释放不再引用的资源缓存，保留核心、当前版、上版和断点", _ => Updates.ClearHistoryCache());
            RegisterCommand("热更新/清理可选资源", "精简包卸下非保护的已装可选文件，后续进入玩法可能需要重下", _ => Updates.ClearOptional());
        }
    }
}
#endif
