#if UNITY_EDITOR
using RevGame.UI;
using Revolution;

namespace RevGame.Bootstrap
{
    /// <summary>分包诊断只在编辑器注册，使用统一 GM 账本清理。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>操作组名与实际发布目录一致，跨帧结果通过下载详情读取。</summary>
        private static void RegisterDownloadCommands()
        {
            // 只复现额度提示，避免为了查看弹窗消耗真实下载预算。
            RegisterCommand("资源/分包限流提示", "在空闲大厅预览月度额度提示，关闭后恢复", _ => GameDownloads.PreviewBudgetNotice());
            RegisterCommand("资源/连接分包", "PC 或 Android，默认按当前预览设备选择，强制读取 GitHub",
                args => GameDownloads.StartEditor(args.Str(0, GameDownloads.DefaultPlatform)));
            RegisterCommand("资源/下载详情", "读取来源、实际字节、续传、错误与各组校验数量", _ => GameDownloads.EditorStatus());
            RegisterCommand("资源/下载分包", "组名 [中断KB]，如 Chapter02、Pvp、Endless、Cottage、Memories 或 All",
                args => GameDownloads.EditorCommand("download", args.Str(0, ""), args.Int(1, 0)), RevGMArg.Str("组名"), RevGMArg.Int("中断KB", 0));
            RegisterCommand("资源/模拟断网", "1 断网、0 恢复，仅影响预览下载", args =>
            {
                RevBundleGroups.PreviewOffline = args.Bool(0, false);
                return RevBundleGroups.PreviewOffline ? "分包已模拟断网" : "分包已恢复联网";
            }, RevGMArg.Int("断网", 0));
            RegisterCommand("资源/取消下载", "停止当前分包任务", _ => GameDownloads.EditorCommand("cancel"));
            RegisterCommand("资源/重置单组", "单个资源组名，清理预览缓存和断点，含共享文件",
                args => GameDownloads.EditorCommand("remove", args.Str(0, "")), RevGMArg.Str("组名"));
            RegisterCommand("资源/模拟损坏", "组名，如 Chapter02，仅改写编辑器隔离缓存的一个字节",
                args => GameDownloads.EditorCommand("damage", args.Str(0, "")), RevGMArg.Str("组名"));
            RegisterCommand("资源/检查更新", "使用正式签名和版本兼容检查", _ => GameDownloads.EditorCommand("update"));
            RegisterCommand("资源/退出分包", "退出本次预览，保留下次可复用的缓存", _ => GameDownloads.EditorCommand("exit"));
            RegisterCommand("资源/清空分包", "清除当前平台独立预览缓存并退出", _ => GameDownloads.EditorCommand("clear"));
        }
    }
}
#endif
