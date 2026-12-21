#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.Services;
using Revolution;

namespace RevGame.Bootstrap
{
    /// <summary>本部分集中实现游戏 GM 指令中的鸦鸦收藏相关逻辑，和同名的其他部分一起使用。</summary>
    public static partial class GameGmCommands
    {
        /// <summary>收藏书测试使用同一套玩家按钮、拖页事件与业务存档。状态查询不会修改解锁。</summary>
        private static void RegisterYayaMemoryCommands()
        {
#if UNITY_EDITOR
            RegisterCommand("RevGame/鸦鸦点滴/解锁六章", "在当前 Editor Play 会话预览全部六章插画，不写入通关存档",
                _ =>
                {
                    var progress = RevServices.GetRequired<YayaMemoryProgress>();
                    progress.UnlockAllForPreview();
                    return "六章插画已解锁，unlocked=" + progress.Unlocked;
                });
#endif
            RegisterCommand("RevGame/鸦鸦点滴/打开", "从大厅左下角的与鸦鸦的点滴按钮打开收藏书",
                _ => ClickPlayerButton("HomePanel/btnMemories"));
            RegisterCommand("RevGame/鸦鸦点滴/翻页", "点击实际翻页按钮，方向1下一页、-1上一页；锁页保留提示",
                args =>
                {
                    int direction = args.Int(0, 1);
                    if (direction != -1 && direction != 1)
                    {
                        throw new RevGMUsageException("翻页方向只接受 -1 或 1");
                    }
                    return ClickPlayerButton(direction > 0 ? "YayaMemoryBookPanel/btnNext" : "YayaMemoryBookPanel/btnPrevious");
                }, RevGMArg.Int("方向", 1));
            RegisterCommand("RevGame/鸦鸦点滴/拖页", "隔离Play模拟书角拖拽，方向±1，幅度0～1；保持后可继续拖或松手",
                args =>
                {
                    var page = YayaMemoryAutomation.Drag(args.Int(0, 1), args.Float(1, .5f), args.Bool(2, true));
                    return "phase=" + page["phase"] + ",page=" + page["chapter"] + ",target=" + page["target"] + ",amount=" + page["amount"];
                }, RevGMArg.Int("方向", 1), RevGMArg.Float("幅度", .5f), RevGMArg.Bool("松手", true));
            RegisterCommand("RevGame/鸦鸦点滴/合上", "点击合上按钮并停留在收藏书封面",
                _ => ClickPlayerButton("YayaMemoryBookPanel/btnClose"));
            RegisterCommand("RevGame/鸦鸦点滴/重读", "点击封面展开原章节",
                _ => ClickPlayerButton("YayaMemoryBookPanel/Cover/ReadBook"));
            RegisterCommand("RevGame/鸦鸦点滴/关闭", "点击封面右上角关闭并淡出",
                _ => ClickPlayerButton("YayaMemoryBookPanel/Cover/ExitBook"));
            RegisterCommand("RevGame/开源书/赞助", "打开微信赞助弹层",
                _ => ClickPlayerButton("ProjectOpenSourcePanel/Pages/Overview/btnSponsor"));
#if UNITY_ANDROID || UNITY_EDITOR
            RegisterCommand("RevGame/开源书/前往微信", "点击赞助页的前往微信按钮，编辑器显示操作说明",
                _ => ClickPlayerButton("ProjectOpenSourcePanel/Sponsor/btnWeChat"));
#endif
            RegisterCommand("RevGame/开源书/关闭赞助", "关闭赞助弹层",
                _ => ClickPlayerButton("ProjectOpenSourcePanel/Sponsor/btnCloseSponsor"));
            RegisterCommand("RevGame/开源书/合上", "合上项目书并停在封面",
                _ => ClickPlayerButton("ProjectOpenSourcePanel/Navigation/btnClose"));
            RegisterCommand("RevGame/开源书/重读", "重新翻开项目书",
                _ => ClickPlayerButton("ProjectOpenSourcePanel/Cover/ReadBook"));
            RegisterCommand("RevGame/开源书/关闭", "从封面淡出项目书",
                _ => ClickPlayerButton("ProjectOpenSourcePanel/Cover/ExitBook"));
            RegisterCommand("RevGame/鸦鸦点滴/状态", "只读实际通关、已阅位图、大厅提示和活动书页",
                args =>
                {
                    var state = YayaMemoryAutomation.State();
                    var page = state["book"] as Dictionary<string, object>;
                    return "cleared=" + state["cleared"] + ",read=" + state["read"] + ",unread=" + state["unread"]
                        + ",unlocked=" + state["unlocked"] + ",badge=" + state["badge"] + ",speech=" + state["speech"]
                        + (page == null ? ",book=closed" : ",page=" + page["chapter"] + ",phase=" + page["phase"] + ",artReady=" + page["artReady"]
                            + ",photoScreenPixels=" + page["photoScreenPixels"] + ",photoTexture=" + page["photoTextureWidth"] + "x" + page["photoTextureHeight"]);
                });
        }
    }
}
#endif
