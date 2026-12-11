// 双向 FIFO 传递完整帧和结果，排空后可用检查点恢复同局实例。桥接不触碰 Unity、网络或墙钟。
#include "GameCoreExport.h"
#include "DuelWorld.h"
#include "DuelProtocol.Generated.h"
#include "WireWords.h"
#include <array>
#include <cstddef>
#include <new>

namespace
{
    // 用无符号字读取版本、操作号、整帧输入和种子位模式。
    using RevGameCore::ReadWord;
    // 输出整数统一以四字节小端表示，和宿主解析保持一致。
    using RevGameCore::WriteWord;
    // 每个 FIFO 的固定容量。队列满时保留内容，等待宿主消费后重试。
    constexpr int Capacity = 128;
    // 单条输出消息的字节数，每个整数占 4 字节。
    constexpr int OutputBytes = RevGameCore::SnapshotWords * 4;

    // 一条已接纳的完整帧，以值拷贝入队，不持有托管数组地址。
    struct InputPacket
    {
        // 该整帧的连续编号，首帧为 1。
        int32_t Frame = 0;
        // 黑方位打包意图，0 为明确空操作。
        int32_t First = 0;
        // 白方位打包意图，与黑方一起进入同一帧。
        int32_t Second = 0;
    };

    // 每局一份，由调用方在同一线程拥有，管理世界与双向 FIFO。
    struct Pipe
    {
        // 该句柄自己的原生世界。权威、副本、预测均通过 Drain 执行，各自拥有独立内存。
        RevGameCore::DuelWorld World;
        // 已接纳但尚未执行的输入环。
        std::array<InputPacket, Capacity> Input{};
        // 已执行但尚未被宿主取走的输出环。
        std::array<RevGameCore::Snapshot, Capacity> Output{};
        // 下一条待执行输入的槽位，而非逻辑帧号。
        int32_t ReadInput = 0;
        // 输入环有效条数，配合读槽计算追加位置。
        int32_t InputCount = 0;
        // 下一条应返回给宿主的结果槽位。
        int32_t ReadOutput = 0;
        // 等待消费的结果条数，满时暂停执行下一帧。
        int32_t OutputCount = 0;
        // 已接纳的最大连续帧号，可领先于世界的已执行帧。
        int32_t LastSealed = 0;
        // 配置通过后才允许接受整帧命令。
        bool Open = false;
        // 原生步进已失败；后续读写明确返回错误，由宿主销毁该实例。
        bool Fault = false;
    };

    // 普通帧输出和恢复基线共用相同字段编码，调用方需提供完整输出缓冲。
    void WriteSnapshot(uint8_t* bytes, const RevGameCore::Snapshot& snapshot)
    {
        // 依序将每个整数槽写成四字节，宿主可按固定偏移读取。
        for (std::size_t i = 0; i < snapshot.size(); ++i)
        {
            // 负的坐标和朝向转换为无符号后保留补码位模式。
            WriteWord(bytes + i * 4, static_cast<uint32_t>(snapshot[i]));
        }
    }

    // 有输出容量才执行下一帧，确保背压下仍保留每条结果。
    void Drain(Pipe& pipe)
    {
        // C++ 根据队列中的完整帧自行推进。输出队列满则停在下一帧前，绝不跳过离散命中。
        while (pipe.InputCount > 0 && pipe.OutputCount < Capacity)
        {
            // 取输入环头部，即最老的已接纳整帧。
            const auto& input = pipe.Input[pipe.ReadInput];
            // 用输出环头部加条数定位尾槽，取模允许绕回数组开头。
            auto& output = pipe.Output[(pipe.ReadOutput + pipe.OutputCount) % Capacity];
            // 使用同一个包内的黑白输入调用世界，输出暂放在尾槽。
            if (!pipe.World.Advance(input.Frame, input.First, input.Second, output))
            {
                // 意外步进失败记入故障位，后续宿主读写可收到明确错误。
                pipe.Fault = true;
                // 不移动输入头，也不把失败的输出纳入结果队列。
                return;
            }
            // 步进完成后，将输入环头推进到下一条已接纳帧。
            pipe.ReadInput = (pipe.ReadInput + 1) % Capacity;
            // 这条输入已执行，可以腾出一个输入槽。
            --pipe.InputCount;
            // 才把刚生成的完整结果记入输出环有效范围。
            ++pipe.OutputCount;
        }
    }
}

// 创建独立实例，内存不足时返回空指针，避免异常跨越 ABI。
void* GameCore_Create(void)
{
    // 分配过程用不抛异常的形式调用 new，失败由空句柄报告给宿主。
    return new (std::nothrow) Pipe();
}

// 释放整局状态；托管端通过 SafeHandle 确保只释放一次。
void GameCore_Destroy(void* handle)
{
    // 不透明指针转换回原来分配的类型，再整局释放；空指针可安全传入。
    delete static_cast<Pipe*>(handle);
}

// 检查配置或完整帧。返回 1 接纳、0 背压、-1 非法，失败时保留原上界。
int32_t GameCore_Write(void* handle, const uint8_t* data, int32_t size)
{
    // 将宿主句柄还原为每局的 Pipe，随后才检查是否可使用。
    auto* pipe = static_cast<Pipe*>(handle);
    // 先验指针、头部的八字节、故障位和协议号，避免越界读取。
    if (!pipe || !data || size < 8 || pipe->Fault || ReadWord(data) != RevGameCore::WireVersion)
    {
        // 返回 -1 表示包非法或实例不可用，此时未入队。
        return -1;
    }
    // 从第二个字区分开局配置与后续完整帧。
    const auto operation = ReadWord(data + 4);
    // 开局包一次读完版本、配置、种子后才打开队列。旧局不能用新的开局包覆盖。
    // 开局包由版本、操作、固定配置区和两字种子组成，要求精确长度。
    if (operation == 1 && size == (4 + RevGameCore::ConfigWords) * 4)
    {
        // 用局部数组接住配置，验证前不写本局世界。
        RevGameCore::Settings settings{};
        // 依序读出所有规则字。
        for (std::size_t i = 0; i < settings.size(); ++i)
        {
            // 跳过版本和操作号，按每字四字节定位规则。
            const auto word = ReadWord(data + 8 + i * 4);
            // 拒绝无法作为非负 int32 读取的位模式。
            if (word > INT32_MAX)
            {
                // 非法配置在开启世界前报错。
                return -1;
            }
            // 通过范围检查后才转为有符号配置值。
            settings[i] = static_cast<int32_t>(word);
        }
        // 末尾两个字分别是种子的低位和高位。按无符号位拼接，允许完整 64 位取值。
        const auto* seedBytes = data + (2 + RevGameCore::ConfigWords) * 4;
        // 先扩宽高字再移位，保证种子的高 32 位能够保留。
        const uint64_t seed = ReadWord(seedBytes) | (static_cast<uint64_t>(ReadWord(seedBytes + 4)) << 32);
        // 交由世界检查规则范围及是否已经开局。
        if (!pipe->World.Start(settings, seed))
        {
            // 开局失败时保持原来的 FIFO 状态。
            return -1;
        }
        // 只有世界成功初始化后才允许接纳整帧。
        pipe->Open = true;
        // 开局包已完成处理，宿主可以发送首帧。
        return 1;
    }
    // 普通写入只接受已开局的五字整帧包，并防止连续帧号加一溢出。
    if (operation != 2 || size != 20 || !pipe->Open || pipe->LastSealed == INT32_MAX)
    {
        // 返回非法包状态，输入环和最大封帧号不变。
        return -1;
    }
    // 顺序字段的第一个是这条整帧的编号。
    const auto frame = ReadWord(data + 8);
    // 第二个是黑方意图字，也可能携带免伤位。
    const auto first = ReadWord(data + 12);
    // 第三个是白方意图，只包含席位输入。
    const auto second = ReadWord(data + 16);
    // 帧号必须紧跟已接纳上界；两个完整输入也都要通过槽位与方向校验。
    if (frame != static_cast<uint32_t>(pipe->LastSealed + 1) ||
        first > (RevGameCore::InputMask | RevGameCore::NoDamageFrameBit) || second > RevGameCore::InputMask ||
        !RevGameCore::ValidSeatInput(static_cast<int>(first) & RevGameCore::InputMask) ||
        !RevGameCore::ValidSeatInput(static_cast<int>(second)))
    {
        // 校验失败直接返回，宿主可以修正后重新提交这一帧。
        return -1;
    }
    // 通过数据校验后才判断容量，避免把坏包误报成可以重试的背压。
    if (pipe->InputCount == Capacity)
    {
        // 尚未接纳本包。保留旧的 LastSealed，调用者能用相同帧号安全重试。
        return 0;
    }
    // 只有全包校验通过，才能把该帧放入 FIFO 并提升连续上界。
    // 用读端下标加现有条数定位尾槽，并在固定数组内回绕。
    pipe->Input[(pipe->ReadInput + pipe->InputCount) % Capacity] =
        // 把整帧按值复制，调用返回后托管输入缓冲就可复用。
        InputPacket{static_cast<int32_t>(frame), static_cast<int32_t>(first), static_cast<int32_t>(second)};
    // 增加输入环有效条数，标记刚写的槽可供执行。
    ++pipe->InputCount;
    // 上界前推一帧，下一次写入需接着这个帧号。
    ++pipe->LastSealed;
    // 返回 1 表示队列已接纳，真正步进由读出入口推动。
    return 1;
}

// 读取最老输出，返回字节数、0 无结果或 -1 失败。短缓冲不会消费结果。
int32_t GameCore_Read(void* handle, uint8_t* data, int32_t capacity)
{
    // 通过句柄寻找本局输入与输出队列。
    auto* pipe = static_cast<Pipe*>(handle);
    // 先确认能容纳一条完整快照，缓冲太小时连步进都不会触发。
    if (!pipe || !data || capacity < OutputBytes || pipe->Fault)
    {
        // 宿主收到错误后仍可用足够大的缓冲重试。
        return -1;
    }
    // 在输出环仍有空位时，尽可能执行已经排队的整帧。
    Drain(*pipe);
    // 内核在刚才的步进中可能进入故障，输出前需要重新检查。
    if (pipe->Fault)
    {
        // 读出错误由宿主处理，保留当前输出环内容。
        return -1;
    }
    // 输入尚未到达且输出环为空时，没有可读帧。
    if (pipe->OutputCount == 0)
    {
        // 用零字节报告暂无结果，宿主稍后可以再读。
        return 0;
    }
    // 先完整复制最旧快照，确保宿主成功取得后才释放槽。
    WriteSnapshot(data, pipe->Output[pipe->ReadOutput]);
    // 移动输出环头部并处理回绕。
    pipe->ReadOutput = (pipe->ReadOutput + 1) % Capacity;
    // 将刚交付的结果从等待消费的计数里移除。
    --pipe->OutputCount;
    // 返回真正写给宿主的字节数。
    return OutputBytes;
}

// 检查点只包含已执行的世界，拒绝在任何队列有未消费材料时保存。
int32_t GameCore_SaveCheckpoint(void* handle, uint8_t* data, int32_t capacity)
{
    // 将不透明句柄取回本局数据。
    auto* pipe = static_cast<Pipe*>(handle);
    // 保存和长度查询都以同一固定布局大小为准。
    constexpr int32_t bytes = RevGameCore::DuelWorld::CheckpointBytes;
    // 校验已开局及缓冲约定；空缓冲仅接受容量 0 的长度查询。
    if (!pipe || !pipe->Open || pipe->Fault || (data ? capacity < bytes : capacity != 0))
    {
        // 参数非法或世界不可用，不写入调用方缓冲。
        return -1;
    }
    // 输入或结果仍在 FIFO 时拒绝保存，等待宿主先消费完。
    if (pipe->InputCount != 0 || pipe->OutputCount != 0)
    {
        // 已接纳上界与已消费上界必须一致，不能保存一半未执行或未读回的阶段。
        return 0;
    }
    // 非空缓冲才写入检查点，其中包含普通表现快照未提供的运行状态。
    if (data)
    {
        // 将当前世界序列化到宿主提供的缓冲。
        pipe->World.SaveCheckpoint(data);
    }
    // 返回固定长度，供宿主分配或确认实际写入量。
    return bytes;
}

// 只在完整验证后更新输入游标与基线，确保重试和跨帧接续都以恢复帧为准。
int32_t GameCore_RestoreCheckpoint(void* handle, const uint8_t* data, int32_t size, uint8_t* snapshot, int32_t capacity)
{
    // 用宿主提供的句柄定位要恢复的实例。
    auto* pipe = static_cast<Pipe*>(handle);
    // 恢复要求已开局且收发缓冲都满足固定长度，避免部分读写。
    if (!pipe || !pipe->Open || pipe->Fault || !data || size != RevGameCore::DuelWorld::CheckpointBytes ||
        !snapshot || capacity < OutputBytes)
    {
        // 参数非法，此时世界、游标和宿主基线无变化。
        return -1;
    }
    // 与保存相同，两个队列都必须消费到同一帧边界。
    if (pipe->InputCount != 0 || pipe->OutputCount != 0)
    {
        // 返回忙，让宿主先完成原有消息消费再重试。
        return 0;
    }
    // 暂存恢复后的快照，坏存档不能直接改宿主缓冲。
    RevGameCore::Snapshot baseline{};
    // 由世界完整验证文件，并在通过后恢复角色、时钟与随机状态。
    if (!pipe->World.RestoreCheckpoint(data, baseline))
    {
        // 内容不合法，直接保留当前世界和宿主基线。
        return -1;
    }
    // 恢复基线的第 0 字是已执行帧号，下一输入按它加一。
    pipe->LastSealed = baseline[0];
    // 输入环已空，从数组开头重用槽位。
    pipe->ReadInput = 0;
    // 同样重置已空的输出环槽位。
    pipe->ReadOutput = 0;
    // 将完整的恢复基线直接复制给宿主，无需额外排入输出 FIFO。
    WriteSnapshot(snapshot, baseline);
    // 返回 1 表示世界和宿主基线已同步恢复。
    return 1;
}
