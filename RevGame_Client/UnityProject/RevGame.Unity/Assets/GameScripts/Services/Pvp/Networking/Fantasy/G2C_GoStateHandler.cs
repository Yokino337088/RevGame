using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using RevGame.Pvp.Networking;

namespace Fantasy
{
    /// <summary>独立 KCP 数据在场景归还消息池前完成认证和解码。</summary>
    public sealed class G2C_DuelStreamHandler : Message<G2C_DuelStream>
    {
        // 只接收当前第二会话的回包。
        protected override async FTask Run(Session session, G2C_DuelStream message)
        {
            FantasyGoTransport.Active?.ReceiveSecond(session, message.Data);
            await FTask.CompletedTask;
        }
    }

    /// <summary>实时帧由主会话接收，统一走业务窗口。</summary>
    public sealed class G2C_DuelPushHandler : Message<G2C_DuelPush>
    {
        // 场景线程上同步复制，消息返回池前完成交接。
        protected override async FTask Run(Session session, G2C_DuelPush message)
        {
            FantasyGoTransport.Active?.ReceiveFrames(session, message);
            await FTask.CompletedTask;
        }
    }

    /// <summary>SourceGenerator 自动注册的推送入口；只转交快照，不在 Handler 中修改棋盘或 UI。</summary>
    // 当前安装的 Fantasy 2026.1.2003 两端统一使用 Message<T>；旧技能中的双泛型签名不适用。
    public sealed class G2C_GoStateHandler : Message<G2C_GoState>
    {
        /// <summary>执行当前对战会话，等待该异步操作结束后交付结果。</summary>
        protected override async FTask Run(Session session, G2C_GoState message)
        {
            FantasyGoTransport.Active?.Receive(session, message.State);
            await FTask.CompletedTask;
        }
    }
}
