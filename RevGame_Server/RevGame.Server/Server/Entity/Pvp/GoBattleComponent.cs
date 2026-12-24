using Fantasy.Entitas;
using Fantasy.Async;
using RevGame.Pvp;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>一个 Battle 根场景的规则状态。只有该场景线程读写，Gate 通过 Address 提交操作。</summary>
public sealed class GoBattleComponent : Entity
{
    /// <summary>按大厅分配的房间编号保存权威棋局，收到关房通知或场景销毁时删除。</summary>
    public readonly Dictionary<string, GoBattleRoom> Rooms = new(StringComparer.Ordinal);
    /// <summary>按房间保存决斗权威和席位代际，只在所属 Battle 线程读写。</summary>
    public readonly Dictionary<string, GoBattleDuel> Duels = new(StringComparer.Ordinal);
    /// <summary>本场景正在封帧的房间，单席断线或终局时摘除。</summary>
    public readonly List<GoBattleDuel> ActiveDuels = new();
    /// <summary>每个 Battle 至多一个封帧调度器，无活跃决斗时休眠。</summary>
    public long DuelTimer;
    // 仅含当前还有待刷盘数据的房间，暂停的房间也可能在这里等待。
    internal readonly List<GoBattleDuel> PendingCommits = new();
    // 每个场景只创建一次唤醒委托，完成线程不直接访问房间或网络连接。
    internal Action? NotifyCommit;
}

/// <summary>Battle 拥有的单局决斗。终局保留权威历史，关房时随原生实例一并释放。</summary>
public sealed class GoBattleDuel : Entity
{
    /// <summary>本房唯一原生实例及封帧历史，由销毁系统统一释放。</summary>
    public DuelAuthority Authority = null!;
    // 由受信任的内网请求登记推送目的地。
    public long PushGate;
    // 每席仅在最近一次报告健康后的短时间内允许减少冗余。
    public readonly long[] CompactUntil = new long[2];
    // 单调时钟只用于统计，不进入原生模拟。
    public long LastSealAt;
    // 已封口未落盘的两席快照，受日志最大积压帧数约束。
    public readonly Queue<(long Revision, long SealedAt, B2G_DuelPush Message)> Pushes = new();
    /// <summary>各席最近收到的 Gate 连接代际，用于拒绝迟到的旧连接输入。</summary>
    public readonly long[] SeatEpochs = new long[2];
    /// <summary>原生执行失败后停止推进，关房时仍需清理本局资源。</summary>
    public bool Failed;
    /// <summary>本局的独占日志，关房和场景退出时释放。</summary>
    internal DuelCommitGroup? Commits;
    // 回包的边界和专属等待句柄。由 Battle 线程发布成功或拒绝。
    internal readonly List<(long Revision, FTask<bool> Completion)> CommitWaiters = new();
    /// <summary>进程恢复后仍需重新验证的座位掩码。</summary>
    public int RecoveryMask;
}

/// <summary>由所属 Battle 场景维护的单房状态。关房后两块棋盘跟随同一条索引释放。</summary>
public sealed class GoBattleRoom
{
    /// <summary>当前确认的棋盘。只有结果指纹也通过后才交换为新棋盘。</summary>
    public required GoCore Board
    {
        get;
        set;
    }
    /// <summary>本局独占的验证草稿，第二手按需创建。失败后下一次从权威棋盘填入完整状态。</summary>
    public GoCore? Scratch;
    /// <summary>最近一次提交成功的操作，供 RPC 超时重发时返回同一结果。</summary>
    public GoBattleStep LastStep;
}

/// <summary>网络对象可能回池，工作场景只保留操作值，不能持有 RPC 请求。</summary>
/// <param name="Sequence">从 1 开始递增的棋谱序号。</param>
/// <param name="Side">执子方，1 黑方、2 白方。</param>
/// <param name="Kind">GoAction 的数值，用于确定具体棋规操作。</param>
/// <param name="X">横向交叉点坐标，九路棋盘范围为 0 到 8。</param>
/// <param name="Y">纵向交叉点坐标，九路棋盘范围为 0 到 8。</param>
/// <param name="ElapsedMs">客户端随操作报告的用时，单位毫秒。</param>
/// <param name="Payload">请求附带的扩展文本，参与重发内容比较。</param>
/// <param name="PreviousHash">执行前局面指纹。</param>
/// <param name="ResultHash">执行后预期的局面指纹。</param>
public readonly record struct GoBattleStep(int Sequence, int Side, int Kind, int X, int Y, long ElapsedMs, string Payload, string PreviousHash, string ResultHash);

/// <summary>Gate 等待中的单手。批量 RPC 回包会回池，FTask 只交还结果值。</summary>
/// <param name="Input">本手的跨场景校验输入，提交时加入对应 Battle 的批次。</param>
/// <param name="Completion">等待者使用的完成信号，空结果代表节点未返回有效响应。</param>
public readonly record struct GoPendingBattleStep(GoBattleStepInput Input, FTask<GoBattleOutcome?> Completion);

/// <summary>从回包提取的结果值，回包归池后 Gate 仍可用它更新状态。</summary>
/// <param name="Reason">非空内容表示棋规校验拒绝的原因。</param>
/// <param name="Finished">棋盘是否到达终局阶段。</param>
/// <param name="Winner">胜方的 GoSide 编号，0 表示无胜方。</param>
/// <param name="EndReason">GoEndReason 编号，表示终局原因。</param>
/// <param name="DifferenceHalfPoints">黑白计分差，单位半目。</param>
public readonly record struct GoBattleOutcome(string? Reason, bool Finished, int Winner, int EndReason, int DifferenceHalfPoints);
