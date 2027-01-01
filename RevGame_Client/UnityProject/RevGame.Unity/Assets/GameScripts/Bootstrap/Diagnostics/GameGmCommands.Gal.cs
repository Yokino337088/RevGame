#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using RevGame.Flow;
using Revolution;

namespace RevGame.Bootstrap
{
    /// <summary>本部分集中实现游戏 GM 指令中的互动剧情相关逻辑，和同名的其他部分一起使用。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>测试读本复用正式场景、下载门禁与按钮。测试入口只在内存里记书签，离场后丢弃。</summary>
        private static void RegisterGalCommands()
        {
            const string group = "小屋/";
            RegisterCommand(group + "打开", "从大厅或选关预览技术讲堂，等待状态 ready=True 后再操作", _ =>
            {
                var flow = RevServices.GetRequired<GameFlow>();
                if (!flow.TryOpenGalForTest(GameFlow.CottageStoryPath, false))
                {
                    throw new RevGMUsageException("请在大厅或选关空闲时打开小屋");
                }
                return "accepted";
            });

            RegisterCommand(group + "操作", "输入 next、prev、index、go0、back、note、zoom、bare、auto、ans0 等按钮动作，可核对节点", args =>
            {
                var flow = RevServices.GetRequired<GameFlow>();
                if (!flow.TryCottageAction(args.Str(0), args.Str(1, "")))
                {
                    throw new RevGMUsageException("当前页未就绪、动作不可用或节点已经变化");
                }
                return "accepted";
            }, RevGMArg.Str("动作"), RevGMArg.Str("当前节点ID", ""));

            RegisterCommand(group + "跳页", "从 1 开始指定讲和页，例如 6 9 进入画面实验", args =>
            {
                if (!RevServices.GetRequired<GameFlow>().TryCottagePage(args.Int(0), args.Int(1)))
                {
                    throw new RevGMUsageException("当前未打开读本、页面尚未就绪或讲页超出范围");
                }
                return "accepted";
            }, RevGMArg.Int("讲号"), RevGMArg.Int("页码"));

            RegisterCommand(group + "状态", "只读场景、讲页、讲板、示例档位、落屏与自动翻页状态", _ =>
            {
                var state = RevServices.GetRequired<GameFlow>().GalAutomationState();
                return "scene=" + state["scene"] + ", node=" + state["nodeId"] + ", ready=" + state["frameReady"]
                    + ", transitioning=" + state["transitioning"] + ", error=" + state["error"]
                    + (state.TryGetValue("reader", out var reader) ? ", " + reader : "");
            });

            RegisterCommand(group + "返回大厅", "取消正在加载的剧情，或按正式流程从剧情返回大厅", _ =>
            {
                if (!RevServices.GetRequired<GameFlow>().CloseGal())
                {
                    throw new RevGMUsageException("当前没有可关闭的剧情");
                }
                return "accepted";
            });
        }
    }
}
#endif
