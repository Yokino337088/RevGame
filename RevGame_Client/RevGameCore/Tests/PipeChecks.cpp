// Release 也执行断言，验证双实例回放、缺帧拒绝与整包背压。
#include "GameCoreExport.h"
#include "DuelWorld.h"
#include "DuelProtocol.Generated.h"
#include "Fnv1a.h"
#include "WireWords.h"
#include <algorithm>
#include <array>
#include <cstdlib>
#include <cstdio>
#include <limits>

// 直接使用原生协议类型和字节工具，测试输入仍通过对外 C ABI 提交。
using namespace RevGameCore;

// Release 也执行的断言；失败用非零退出码通知 CTest。
void CheckAt(bool result, int line)
{
    // 只在条件为假时报告错误并终止检查进程。
    if (!result)
    {
        // 输出触发调用处的源码行号，方便 CI 日志定位失败的断言。
        std::fprintf(stderr, "PipeChecks.cpp:%d failed\n", line);
        // 立即以失败状态退出，Release 优化也无法关闭这条检查。
        std::abort();
    }
}

// 用宏传入调用点行号，方便从日志找到实际断言。
#define Check(result) CheckAt((result), __LINE__)

// 以生产端的固定小端布局编测试包，模板参数表示整数项数。
template <std::size_t Size>
auto Encode(const std::array<int32_t, Size>& words)
{
    // 根据整数个数分配字节数组，协议中每个整数固定四字节。
    std::array<uint8_t, Size * 4> packet{};
    // 按输入字序依次转换各字段。
    for (std::size_t i = 0; i < Size; ++i)
    {
        // 同一个整数按字节 0 至 3 的次序写出。
        for (int j = 0; j < 4; ++j)
        {
            // 先转为无符号再移位，保证负数也按补码小端编码。
            packet[i * 4 + j] = static_cast<uint8_t>(static_cast<uint32_t>(words[i]) >> (8 * j));
        }
    }
    // 把独立测试缓冲按值返回，调用者可把它交给 C ABI。
    return packet;
}

// 用独立计算得到的随机黄金值、负数舍入与溢出边界固定数值语义。
void CheckMathAndRandom()
{
    // 固定一组已知字符字节，用于核对 FNV-1a 的标准结果。
    constexpr uint8_t knownBytes[]{'h', 'e', 'l', 'l', 'o'};
    // 在编译时验证逐字节混合的黄金值。
    static_assert(Fnv1aBytes(knownBytes, sizeof(knownBytes)) == 0x4f9f2cabu);
    // 预先列出带最高位的 32 位整数的小端字节。
    constexpr uint8_t littleEndian[]{0x04, 0x03, 0x02, 0x81};
    // 同一整数按字混合和手写小端字节混合必须得到相同结果。
    static_assert(Fnv1aWord(Fnv1aOffsetBasis, 0x81020304u) == Fnv1aBytes(littleEndian, sizeof(littleEndian)));
    // 构造 0.5 格的定点因子，原始值为 500。
    const auto half = FixedPoint::FromRaw(500);
    // 检查负数乘法向零截断，避免跨平台出现一单位偏差。
    Check((FixedPoint::FromRaw(-1235) * half).RawValue() == -617);
    // 保存 int32 最小值供减法与绝对值边界断言使用。
    const int32_t minimum = std::numeric_limits<int32_t>::min();
    // 保存 int32 最大值作为所有上边界结果。
    const int32_t maximum = std::numeric_limits<int32_t>::max();
    // 上界继续加正数，只能饱和到最大原始值。
    Check((FixedPoint::FromRaw(maximum) + half).RawValue() == maximum);
    // 下界继续减正数，只能饱和到最小原始值。
    Check((FixedPoint::FromRaw(minimum) - half).RawValue() == minimum);
    // 最小负数的绝对值超出正侧范围，应饱和到最大值。
    Check(FixedPoint::FromRaw(minimum).Abs().RawValue() == maximum);
    // 输入的是整数格，缩放后超界同样要饱和。
    Check(FixedPoint::FromInt(maximum).RawValue() == maximum);

    // 建立两个同种子的实例和一个异种子的实例。
    DeterministicRandom first(42), replay(42), separate(43);
    // 保存初始随机状态副本，以便确认空抽样不推进序列。
    const auto initial = first.StateWords();
    // 同种子对应相同双字，异种子应从不同状态开始。
    Check(initial == replay.StateWords() && initial != separate.StateWords());
    // 空范围返回零，并保留下一次抽样的位置。
    Check(first.NextBelow(0) == 0 && first.StateWords() == initial);
    // 用提前计算的前三个完整输出锁定随机算法及抽样顺序。
    for (const uint64_t expected : {0xaf1f56fc41a4d2d2ULL, 0xbd496f01ee605cebULL, 0x8c8b2271e69fdbf6ULL})
    {
        // 两个同种子实例每一次都要命中同一个黄金值。
        Check(first.NextUInt64() == expected && replay.NextUInt64() == expected);
    }
    // 多抽一些次，让候选被拒绝和继续抽样的路径都得到覆盖。
    for (int i = 0; i < 1024; ++i)
    {
        // 选择略大于 2³¹ 的上界，使有偏前缀有明显机会被拒绝。
        const uint32_t value = first.NextBelow(0x80000001u);
        // 每个有效结果必须落在区间内，且重播实例给出同值。
        Check(value < 0x80000001u && value == replay.NextBelow(0x80000001u));
    }
    // 同种子仍应对齐，另一个实例不会因它们抽样而同步推进。
    Check(first.StateWords() == replay.StateWords() && separate.StateWords() != first.StateWords());
    // 隐藏随机状态恢复后，后续随机序列也必须完全相同。全零恢复失败不能改变序列。
    // 把当前完整随机状态交给原来不同种子的实例。
    Check(separate.RestoreState(first.StateWords()));
    // 全零状态必须被拒绝。
    Check(!separate.RestoreState({0, 0}));
    // 拒绝后仍应从刚恢复的有效位置继续抽样。
    Check(first.NextUInt64() == separate.NextUInt64());
}

// 测试开局包含两个头字、配置字和两个种子字。
using StartWords = std::array<int32_t, ConfigWords + 4>;
// 检查点按完整序列化字节数分配，不使用 C++ 结构体大小。
using Checkpoint = std::array<uint8_t, DuelWorld::CheckpointBytes>;
// 表现缓冲只容纳一条快照，每个字段四字节。
using DisplayBytes = std::array<uint8_t, SnapshotWords * 4>;

// 为篡改后的测试包重算校验值，用于覆盖语义校验，而非只测文件损坏。
void Recheck(Checkpoint& checkpoint)
{
    // 采用该文件格式规定的 32 位 FNV-1a 初值。
    uint32_t hash = 2166136261u;
    // 除尾部校验字之外，其他字节全部参与校验。
    for (std::size_t i = 0; i < checkpoint.size() - 4; ++i)
    {
        // 用独立写法混入每个字节，给内容已改动的负例产生合法校验值。
        hash = (hash ^ checkpoint[i]) * 16777619u;
    }
    // 写回最后四个字节，让恢复走到后续的语义校验。
    WriteWord(checkpoint.data() + checkpoint.size() - 4, hash);
}

// 固定输入覆盖空中恢复、互击、命中帧无旧事件、移动、锁帧和双实例长后缀。
void CheckCheckpoint(const StartWords& settings)
{
    // 源实例负责正向执行，提供后续检查点。
    auto source = GameCore_Create();
    // 目标实例用来恢复并执行同一后缀。
    auto target = GameCore_Create();
    // 额外实例专门测试未开局与对局身份不匹配的拒绝路径。
    auto alien = GameCore_Create();
    // 把调用者提供的开局字组转换成协议字节。
    const auto start = Encode(settings);
    // 未开局时连检查点大小查询也应拒绝。
    Check(GameCore_SaveCheckpoint(source, nullptr, 0) == -1);
    // 先用原始配置开启源局。
    Check(GameCore_Write(source, start.data(), int(start.size())) == 1);
    // 正常目标也必须先用完全相同的配置和种子开局。
    Check(GameCore_Write(target, start.data(), int(start.size())) == 1);

    // 分别存初始、空中和临时保存的检查点。
    Checkpoint initial{}, air{}, saved{};
    // 两个输出缓冲用于比对，第三个保存哨兵字节。
    DisplayBytes first{}, second{}, unchanged{};
    // 将哨兵填为非零值，便于确认失败时完全没有覆盖。
    unchanged.fill(0xa5);
    // 空指针配容量零时应返回检查点所需长度。
    Check(GameCore_SaveCheckpoint(source, nullptr, 0) == int(initial.size()));
    // 即使只少一个字节也不能部分写入。
    Check(GameCore_SaveCheckpoint(source, initial.data(), int(initial.size()) - 1) == -1);
    // 将成功保存的帧 0 检查点留作后续比对。
    Check(GameCore_SaveCheckpoint(source, initial.data(), int(initial.size())) == int(initial.size()));
    // 未开局的实例不能直接从检查点建立新局。
    Check(GameCore_RestoreCheckpoint(alien, initial.data(), int(initial.size()), first.data(), int(first.size())) == -1);
    // 已开局的同配置目标可以恢复到帧 0。
    Check(GameCore_RestoreCheckpoint(target, initial.data(), int(initial.size()), first.data(), int(first.size())) == 1);
    // 输出基线的第一字应是 0。
    Check(ReadWord(first.data()) == 0);
    // v11 开局指纹锁定 92 个规则字、高位非零的种子和两席初始状态。
    Check(ReadWord(first.data() + 64) == 0x1b8cb7aeu);
    // 生产存档是 schema 4 和 v11。旧 schema 即使补齐长度与校验也不得恢复。
    Check(initial.size() == 520 && ReadWord(initial.data() + 4) == 4 && ReadWord(initial.data() + 8) == 11);
    auto oldSchema = initial;
    WriteWord(oldSchema.data() + 4, 3);
    Recheck(oldSchema);
    Check(GameCore_RestoreCheckpoint(target, oldSchema.data(), int(oldSchema.size()), second.data(), int(second.size())) == -1);

    // 复制开局字，准备造出一个不同对局。
    auto foreign = settings;
    // 改动最后的种子高字，其他配置保持相同。
    ++foreign.back();
    // 编码不同种子的开局包。
    auto foreignPacket = Encode(foreign);
    // 在额外实例开启这场不同种子的对局。
    Check(GameCore_Write(alien, foreignPacket.data(), int(foreignPacket.size())) == 1);
    // 即使其余规则相同，也不能恢复其他种子的检查点。
    Check(GameCore_RestoreCheckpoint(alien, initial.data(), int(initial.size()), first.data(), int(first.size())) == -1);
    // 释放第一场异种子测试局。
    GameCore_Destroy(alien);
    // 换一个空实例，避免第二次开局因已打开而失败。
    alien = GameCore_Create();
    // 恢复原始开局字，用同样种子隔离配置差异。
    foreign = settings;
    ++foreign[2]; // 保持种子相同，改变初始生命配置。
    // 重新编码改过初始血量的配置。
    foreignPacket = Encode(foreign);
    // 确认变更后的配置本身仍可开局。
    Check(GameCore_Write(alien, foreignPacket.data(), int(foreignPacket.size())) == 1);
    // 同种子但规则不同也必须拒绝恢复。
    Check(GameCore_RestoreCheckpoint(alien, initial.data(), int(initial.size()), first.data(), int(first.size())) == -1);
    // 释放额外实例，后续只对比同配置的两场原生世界。
    GameCore_Destroy(alien);

    // 逐帧驱动源实例，覆盖空中、命中和之后较长的静置后缀。
    for (int frame = 1; frame <= 310; ++frame)
    {
        // 黑方首帧跳并右移，前十帧继续靠近，20 帧普攻。
        const int firstIntent = frame == 1 ? (JumpInput | 2) : frame <= 10 ? 2 : frame == 20 ? 4 : 0;
        // 白方前十帧左移，同样在 20 帧开始普攻。
        const int secondIntent = frame <= 10 ? 1 : frame == 20 ? 4 : 0;
        // 以真实五字线格式将两席意图封成一帧。
        const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, firstIntent, secondIntent});
        // 验证源实例接纳这一帧，随后通过 Read 步进。
        Check(GameCore_Write(source, packet.data(), int(packet.size())) == 1);
        // 第 4 帧先检查已有输入排队但还没有消费的情况。
        if (frame == 4)
        {
            // 用哨兵初始化目标输出，方便检测不该发生的写入。
            second = unchanged;
            // 保存长度查询也应报告忙，不能跨过待执行输入。
            Check(GameCore_SaveCheckpoint(source, nullptr, 0) == 0);
            // 恢复同样返回忙，不能覆盖还未执行的状态。
            Check(GameCore_RestoreCheckpoint(source, initial.data(), int(initial.size()), second.data(), int(second.size())) == 0);
            // 忙时必须保留调用者的整个缓冲。
            Check(second == unchanged);
        }
        // 从源局取出完整表现快照，此时刚提交的帧已经执行。
        Check(GameCore_Read(source, first.data(), int(first.size())) == int(first.size()));
        // 第 4 帧仍处于空中，用它验证隐藏速度可随检查点恢复。
        if (frame == 4)
        {
            // 从黑方高度槽确认该帧确实离地。
            Check(ReadSignedWord(first.data() + 68) > 0);
            // 两个队列排空后应成功保存空中检查点。
            Check(GameCore_SaveCheckpoint(source, air.data(), int(air.size())) == int(air.size()));

            // 错帧、截断、短输出和多个语义错误都不得移动目标游标或覆盖输出。
            // 重放无效检查点前重置输出哨兵。
            second = unchanged;
            // 复制一份文件做故障注入，保留原样本以便之后正常恢复。
            auto bad = air;
            // 翻转配置区的一个字节，故意保留原校验值。
            bad[39] ^= 1;
            // 内容损坏应在校验和检查阶段被拒绝。
            Check(GameCore_RestoreCheckpoint(target, bad.data(), int(bad.size()), second.data(), int(second.size())) == -1);
            // 文件少一字节时拒绝，不能读取残缺的末尾。
            Check(GameCore_RestoreCheckpoint(target, air.data(), int(air.size()) - 1, second.data(), int(second.size())) == -1);
            // 输出空间少一字节时同样拒绝，不能部分写入基线。
            Check(GameCore_RestoreCheckpoint(target, air.data(), int(air.size()), second.data(), int(second.size()) - 1) == -1);
            // 依次破坏格式、协议、帧号、胜负、首席动作号和垂直速度。
            for (const int offset : {4, 8, 12, 16, (7 + ConfigWords) * 4 + 12, (7 + ConfigWords) * 4 + 28})
            {
                // 每个负例都从同一个有效的空中检查点起步。
                bad = air;
                // 将被测字段改为极端值，保证偏离该字段正常的约束。
                WriteWord(bad.data() + offset, 0x7fffffffu);
                // 重算尾部校验，使错误能到达内容验证阶段。
                Recheck(bad);
                // 每个语义错误仍须被拒绝。
                Check(GameCore_RestoreCheckpoint(target, bad.data(), int(bad.size()), second.data(), int(second.size())) == -1);
            }
            // 恢复原始文件，开始单独验证随机状态全零。
            bad = air;
            // 末尾校验字前四个整数正好存放两个随机状态字。
            for (int offset = DuelWorld::CheckpointBytes - 20; offset < DuelWorld::CheckpointBytes - 4; offset += 4)
            {
                // 将每一字清成零，构造无效的随机序列。
                WriteWord(bad.data() + offset, 0);
            }
            // 刷新校验，使唯一错误是随机状态全零。
            Recheck(bad);
            // 全零随机状态不允许恢复。
            Check(GameCore_RestoreCheckpoint(target, bad.data(), int(bad.size()), second.data(), int(second.size())) == -1);
            // 所有失败路径都必须保留宿主输出原字节。
            Check(second == unchanged);
            // 重新保存目标局，证明其世界仍与初始检查点逐字节一致。
            Check(GameCore_SaveCheckpoint(target, saved.data(), int(saved.size())) == int(saved.size()) && saved == initial);

            // 改写一个有效的隐藏随机状态后，恢复必须原样保存，并生成不同状态指纹。
            // 再以有效空中检查点为起点，替换其中的随机状态。
            bad = air;
            // 翻转随机区第一个字节，保留有效的非零双字。
            bad[DuelWorld::CheckpointBytes - 20] ^= 1;
            // 更新尾部校验以反映有效修改。
            Recheck(bad);
            // 变更后的隐藏状态仍是本局合法检查点，应成功恢复。
            Check(GameCore_RestoreCheckpoint(target, bad.data(), int(bad.size()), second.data(), int(second.size())) == 1);
            // 世界指纹包含随机状态，因此同一帧的指纹必须不同。
            Check(ReadWord(second.data() + 64) != ReadWord(first.data() + 64));
            // 立即重新保存，确认隐藏状态逐字节保存了输入的新值。
            Check(GameCore_SaveCheckpoint(target, saved.data(), int(saved.size())) == int(saved.size()) && saved == bad);
            // 恢复未经篡改的空中检查点，准备继续相同帧流。
            Check(GameCore_RestoreCheckpoint(target, air.data(), int(air.size()), second.data(), int(second.size())) == 1);
            // 两局的恢复基线与原帧输出应完全相同。
            Check(first == second);
            // 第 4 帧已包含在恢复中，重提这帧必须因帧号重复被拒绝。
            Check(GameCore_Write(target, packet.data(), int(packet.size())) == -1);
        }
        // 空中恢复之后，将后续每一帧复制给目标例。
        else if (frame > 4)
        {
            // 写入与源实例完全相同的封口帧。
            Check(GameCore_Write(target, packet.data(), int(packet.size())) == 1);
            // 从目标读回完整输出，推动同一帧模拟。
            Check(GameCore_Read(target, second.data(), int(second.size())) == int(second.size()));
            // 每帧比较完整快照，包括隐藏状态生成的指纹。
            Check(first == second);
        }
        // 第 23 帧双方普攻同帧命中，用它核对恢复的事件语义。
        if (frame == 23)
        {
            // 先确认黑白本帧打出的伤害都是 9。
            Check(ReadWord(first.data() + 56) == 9 && ReadWord(first.data() + 60) == 9);
            // 在真实命中结算后保存源实例。
            Check(GameCore_SaveCheckpoint(source, saved.data(), int(saved.size())) == int(saved.size()));
            // 恢复该帧到目标实例，取得恢复基线。
            Check(GameCore_RestoreCheckpoint(target, saved.data(), int(saved.size()), second.data(), int(second.size())) == 1);
            // 将源快照的黑方旧命中清零，模拟检查点基线。
            WriteWord(first.data() + 56, 0);
            // 白方旧命中也清零。
            WriteWord(first.data() + 60, 0);
            // 除旧命中事件外，恢复基线应等于同帧原快照。
            Check(first == second);
        }
    }

    // Read 会将两个输入都执行到输出队列。只读出第一条时，仍禁止检查点覆盖第二条。
    for (const int frame : {311, 312})
    {
        // 造出两帧无操作输入，延续已执行的 310 帧。
        const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, 0, 0});
        // 先入队两条，再通过读操作一起推进。
        Check(GameCore_Write(target, packet.data(), int(packet.size())) == 1);
    }
    // 只取走第一条结果，让后一条留在输出环。
    Check(GameCore_Read(target, second.data(), int(second.size())) == int(second.size()));
    // 第一条是 311；输出未排空时保存应该返回忙。
    Check(ReadWord(second.data()) == 311 && GameCore_SaveCheckpoint(target, nullptr, 0) == 0);
    // 同一场景的恢复也应该返回忙。
    Check(GameCore_RestoreCheckpoint(target, air.data(), int(air.size()), second.data(), int(second.size())) == 0);
    // 失败后调用方仍持有 311 帧的原快照。
    Check(ReadWord(second.data()) == 311);
    // 继续读取，消费最后一条结果。
    Check(GameCore_Read(target, second.data(), int(second.size())) == int(second.size()));
    // 第二条必须仍然是 312，证明没有被失败的恢复吞掉。
    Check(ReadWord(second.data()) == 312);
    // 排空后可以恢复到之前保存的空中时刻。
    Check(GameCore_RestoreCheckpoint(target, air.data(), int(air.size()), second.data(), int(second.size())) == 1);
    // 基线回到存档中的第 4 帧。
    Check(ReadWord(second.data()) == 4);
    // 恢复基线已经同步返回，输出队列里不应多出一条。
    Check(GameCore_Read(target, second.data(), int(second.size())) == 0);
    // 销毁正向执行的源局。
    GameCore_Destroy(source);
    // 销毁已回到帧 4 的目标局。
    GameCore_Destroy(target);
}

// 超过旧的 60 秒上限时仍可恢复同一局，继续靠实际伤害决出胜负。
void CheckUnlimitedDuel(const StartWords& settings)
{
    // 复制标准开局字，本用例单独改变血量和时限。
    auto config = settings;
    config[2] = 9; // 用真实普攻击倒对方，便于只测试一次命中。
    config[5] = 0; // 跳过两个协议头字后，第四个配置字是可选的决斗帧上限。
    // 编码可真实打出击倒的不限时配置。
    const auto start = Encode(config);
    // 创建负责向前跑完整对局的实例。
    auto source = GameCore_Create();
    // 创建从超时后位置恢复的对照实例。
    auto recovered = GameCore_Create();
    // 用修改后的规则开启源局。
    Check(GameCore_Write(source, start.data(), int(start.size())) == 1);
    // 对照局必须使用同样的配置和种子。
    Check(GameCore_Write(recovered, start.data(), int(start.size())) == 1);

    // 分别接收源局和恢复后实例的完整输出。
    DisplayBytes first{}, second{};
    // 旧上限对应 20 Hz 下的 60 秒。
    constexpr int32_t OldTimeLimit = 1200;
    // 检查点故意保存在越过旧帧上限后。
    constexpr int32_t SaveFrame = OldTimeLimit + 1;
    // 留十帧给双方走近，再让黑方起手。
    constexpr int32_t AttackFrame = SaveFrame + 11;
    // 普攻在起手后的第三个逻辑帧命中。
    constexpr int32_t HitFrame = AttackFrame + 3;
    // 从第一帧走到命中帧，先经历一大段无输入时间。
    for (int32_t frame = 1; frame <= HitFrame; ++frame)
    {
        // 只在存档后的前十帧，让双方相向移动。
        const bool approach = frame > SaveFrame && frame < AttackFrame;
        // 黑方靠近时向右，到起手帧按普攻，其余帧输入 0。
        const int firstIntent = approach ? 2 : frame == AttackFrame ? 4 : 0;
        // 白方只在靠近阶段左移，将双方意图放进同一个包。
        const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, firstIntent, approach ? 1 : 0});
        // 源实例持续接受连续帧，即使过了旧时限也是如此。
        Check(GameCore_Write(source, packet.data(), int(packet.size())) == 1);
        // 读出该帧，要求输出仍具有完整快照大小。
        Check(GameCore_Read(source, first.data(), int(first.size())) == int(first.size()));
        // 快照帧号应与当前输入一致。
        Check(ReadWord(first.data()) == static_cast<uint32_t>(frame));
        // 击倒前对局必须继续，真实命中后黑方才获胜。
        Check(ReadWord(first.data() + 4) == (frame == HitFrame ? 1u : 0u));
        // 越过旧时限的第一帧验证检查点可正常存取。
        if (frame == SaveFrame)
        {
            // 为该帧分配一份固定长度的检查点缓冲。
            Checkpoint saved{};
            // 保存这个仍未结束的世界。
            Check(GameCore_SaveCheckpoint(source, saved.data(), int(saved.size())) == int(saved.size()));
            // 用同局对照实例恢复并读取基线。
            Check(GameCore_RestoreCheckpoint(recovered, saved.data(), int(saved.size()), second.data(), int(second.size())) == 1);
            // 基线应与源实例在这一帧的完整输出吻合。
            Check(first == second);
        }
        // 恢复之后两局继续走同一后缀。
        else if (frame > SaveFrame)
        {
            // 把同样的封帧数据发送给恢复实例。
            Check(GameCore_Write(recovered, packet.data(), int(packet.size())) == 1);
            // 取得恢复实例的逐帧输出。
            Check(GameCore_Read(recovered, second.data(), int(second.size())) == int(second.size()));
            // 比较包括最终命中在内的每一帧完整快照。
            Check(first == second);
        }
    }
    // 检查黑方保留 9 生命，白方归零。
    Check(ReadWord(first.data() + 12) == 9 && ReadWord(first.data() + 36) == 0);
    // 只有黑方打出 9 点伤害，白方命中值为 0。
    Check(ReadWord(first.data() + 56) == 9 && ReadWord(first.data() + 60) == 0);
    // 释放跑完整段的源局。
    GameCore_Destroy(source);
    // 释放由检查点恢复的对照局。
    GameCore_Destroy(recovered);
}

// 黑白分别验证可中立起手的招式距离。开招位移计入站位，命中仍由真实 FIFO 结算。
void CheckSeatReach(const StartWords& settings)
{
    // 两名角色的横向范围独立配置，两边都要执行同一组边界条件。
    for (const Seat seat : SeatOrder)
    {
        // 沉踢不是中立请求，二、三段也只能从普攻派生。挑羽请求和动作分别解析。
        for (const int request : {1, 2, 3, 4, RisingFeatherRequest})
        {
            const int action = request == RisingFeatherRequest ? RisingFeatherAction : request;
            // 取招式基础规则块的位置。
            const int attack = AttackOffset(action);
            // 跳过开局两字头，从对应席位读取横向命中上限。
            const int reach = settings[2 + HitRangeOffset(seat, action)];
            // 读取此招到命中帧为止的整段前冲量。
            const int lunge = settings[2 + ChainOffset(action) + 2];
            // 用耗能值决定起手前的等待帧数，保证默认的每帧回能足够。
            const int startFrame = settings[2 + attack + 4] + 1;
            // 命中发生在起手帧加上配置的命中年龄。
            const int hitFrame = startFrame + settings[2 + attack + 2];
            // 一次构造恰好上限，一次构造上限之外。
            for (const int beyond : {0, 1})
            {
                // 双方在场地中心对称出生。多放一个单位的出生间隔，双方之间就多两个单位。
                // 每次修改独立开局副本，互不串用出生点。
                auto config = settings;
                // 将所需起手距离除以二，用于两席的对称出生点。
                config[2 + 4] = (reach + lunge) / 2 + beyond;
                // 奇数距离不能由对称出生点单独构造，起手用一单位步进校正奇偶。
                // 保留整段距离是否为奇数，以便起手那一帧补一单位。
                const int parity = (reach + lunge) % 2;
                // 把普通迈步改成一原始单位，使起手可精确校正距离。
                config[2 + 2] = 1;
                // 以独立世界运行这个座位、招式与距离的组合。
                auto core = GameCore_Create();
                // 将为此边界定制的规则编成开局字节。
                const auto start = Encode(config);
                // 确认调整后的站位和步长能通过生产配置校验。
                Check(GameCore_Write(core, start.data(), int(start.size())) == 1);
                // 保存每一帧的完整生产快照。
                DisplayBytes frameOutput{};
                // 保存上帧横坐标，以测量每一步前冲。
                int previousX = 0;
                // 保存起手帧横坐标，用于计算累计位移。
                int launchX = 0;
                // 驱动世界到该招的命中帧，覆盖完整前冲。
                for (int frame = 1; frame <= hitFrame; ++frame)
                {
                    // 仅在起手帧发招；奇数距离时也让这一席朝远离对手的方向走一个原始单位。
                    const int intent = frame == startFrame ? (request << 2) | (parity == 0 ? 0 : seat == Black ? 1 : 2) : 0;
                    // 生成连续的双席输入帧。
                    const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame,
                        // 只给测试席位发送意图，对席始终保持空操作。
                        seat == Black ? intent : 0, seat == White ? intent : 0});
                    // 将帧提交到真实输入 FIFO。
                    Check(GameCore_Write(core, packet.data(), int(packet.size())) == 1);
                    // 消费完整结果，推进到当前测试帧。
                    Check(GameCore_Read(core, frameOutput.data(), int(frameOutput.size())) == int(frameOutput.size()));
                    // 按席位计算横坐标的字节偏移，保留坐标正负号。
                    const int x = ReadSignedWord(frameOutput.data() + (2 + seat * 6) * 4);
                    // 起手帧用于记录还未开始前冲时的位置。
                    if (frame == startFrame)
                    {
                        // 将当前横坐标作为累计位移的起点。
                        launchX = x;
                        // 验证起手只包含用于修正奇偶的普通位移，且动作号已与请求槽正确区分。
                        Check(std::abs(x) == config[2 + 4] + parity);
                        Check(ReadSignedWord(frameOutput.data() + (5 + seat * 6) * 4) == action);
                    }
                    // 已起手且招式有前冲时，才检查两个相邻坐标。
                    if (frame > startFrame && lunge > 0)
                    {
                        // 前冲持续至命中，每帧只走全程的一部分；双方分别用同一边界用例验证。
                        // 用攻击方向修正符号，使黑白前冲都表示为正数。
                        const int step = (x - previousX) * (seat == Black ? 1 : -1);
                        // 每帧向前移动一部分；单步不能走完整段。
                        Check(step > 0 && step < lunge);
                    }
                    // 记录此帧位置，供下一帧算位移差。
                    previousX = x;
                }
                // 命中时，起手点到当前点的总位移必须恰好等于配置前冲。
                Check(std::abs(previousX - launchX) == lunge);
                // 从该席打出的伤害槽读出命中结果。
                const auto damage = ReadSignedWord(frameOutput.data() + (14 + seat) * 4);
                // 恰好在边缘要得到完整伤害，超过边缘则为零。
                Check(damage == (beyond == 0 ? config[2 + attack] : 0));
                // 销毁本次边界组合的实例。
                GameCore_Destroy(core);
            }
        }
    }
}

// 先由真实命中打开连招取消窗口，再让免伤的对手后退一步，把二三段放在各自的距离边缘。
void CheckDerivedSeatReach(const StartWords& settings)
{
    // 一段在帧 1 起手，加取消年龄得二段最早起手帧。
    const int secondStart = 1 + settings[2 + ChainOffset(1)];
    // 二段最早起手帧再加其取消年龄，得到三段起手帧。
    const int thirdStart = secondStart + settings[2 + ChainOffset(5)];
    // 先记下二段的完整前冲，计算三段用例的初始距离时扣掉。
    const int secondAdvance = settings[2 + ChainOffset(5) + 2];
    // 黑白使用不同命中距离，因此两席都要测。
    for (const Seat seat : SeatOrder)
    {
        // 一段的开局距离放在自身范围内，并向下取偶数以便对称设置出生。
        const int openingDistance = (settings[2 + HitRangeOffset(seat, 1)] - 100) & ~1;
        // 分别选择派生二段和三段作为实际被测招式。
        for (const int action : {5, 6})
        {
            // 找到被测段的基础规则位置。
            const int attack = AttackOffset(action);
            // 取该段由原生内核接出的起手帧。
            const int startFrame = action == 5 ? secondStart : thirdStart;
            // 从起手帧加命中年龄得到采样伤害的末帧。
            const int hitFrame = startFrame + settings[2 + attack + 2];
            // 读取当前角色、当前派生段自己的横向上限。
            const int reach = settings[2 + HitRangeOffset(seat, action)];
            // 提前扣算该招命中时应走完的前冲量。
            const int advance = settings[2 + ChainOffset(action) + 2];
            // 三段用例此前已经走了二段前冲，两人间距更短。
            const int previousDistance = openingDistance - (action == 6 ? secondAdvance : 0);
            // 分别测试恰好命中和比上限多两个原始单位。
            for (const int beyond : {0, 2})
            {
                // 复制配置以为当前边界场景单独设置出生和步长。
                auto config = settings;
                // 将偶数开场间距均摊给黑白两侧。
                config[2 + 4] = openingDistance / 2;
                // 令对手一步后退量刚好抵消原距离、前冲和测试边界的差值。
                config[2 + 2] = reach + advance + beyond - previousDistance;
                // 每个场景创建一个独立实例，避免连段与能量串场。
                auto core = GameCore_Create();
                // 把该场景开局参数构造成真实字节包。
                const auto start = Encode(config);
                // 确认改过出生点和步长后仍能开局。
                Check(GameCore_Write(core, start.data(), int(start.size())) == 1);
                // 给当前帧准备固定长度的表现缓冲。
                DisplayBytes frameOutput{};
                // 从一段起手推进到被测派生段命中帧。
                for (int frame = 1; frame <= hitFrame; ++frame)
                {
                    // 输入始终使用普攻键，由内核选择一、二或三段。
                    const int jab = frame == 1 || frame == secondStart || frame == startFrame ? 1 << 2 : 0;
                    // 在目标段起手前一帧令防守方朝场地外侧退一步。
                    const int retreat = frame == startFrame - 1 ? (seat == Black ? 2 : 1) : 0;
                    // 黑方字总带免伤位，避免硬直阻止后退或连段。
                    const int black = (seat == Black ? jab : retreat) | NoDamageFrameBit;
                    // 白方字仅携带该席的普攻或后退指令。
                    const int white = seat == White ? jab : retreat;
                    // 把两席意图及免伤标记封入同一个连续帧。
                    const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, black, white});
                    // 将完整帧提交给实际 C ABI。
                    Check(GameCore_Write(core, packet.data(), int(packet.size())) == 1);
                    // 逐帧消费输出，最终停在被测段的命中年龄。
                    Check(GameCore_Read(core, frameOutput.data(), int(frameOutput.size())) == int(frameOutput.size()));
                }
                // 读黑白横坐标的有符号值，取绝对差得到实际间距。
                const int actualGap = std::abs(ReadSignedWord(frameOutput.data() + 8) - ReadSignedWord(frameOutput.data() + 32));
                // 从该席的动作槽验证内核选出的实际派生段。
                const int actualAction = ReadSignedWord(frameOutput.data() + (5 + seat * 6) * 4);
                // 从出招者的命中槽读取它打出的原始伤害。
                const int damage = ReadSignedWord(frameOutput.data() + (14 + seat) * 4);
                // 同时验证站位、派生动作号及边界命中，避免断言通过在错误的布置上。
                Check(actualGap == reach + beyond && actualAction == action &&
                    damage == (beyond == 0 ? config[2 + attack] : 0));
                // 释放当前边界场景的原生对象。
                GameCore_Destroy(core);
            }
        }
    }
}

// 双方都留在出生点。先尝试空挥取消到技能，再按普攻接到第三段并核对真实伤害与回放状态。
void CheckWhiffCombo(const StartWords& settings)
{
    // 复制原始配置，隔离用于断言取消规则的回能修改。
    auto config = settings;
    config[2 + 6] = config[2 + 5]; // 第一帧即回满能量，确保技能拒绝来自取消规则。
    // 按调整后的规则编开局包。
    const auto start = Encode(config);
    // 建立正向执行空挥连段的实例。
    auto live = GameCore_Create();
    // 建立从空挥后的取消窗口恢复的对照实例。
    auto restored = GameCore_Create();
    // 开启正向实例并验证配置可用。
    Check(GameCore_Write(live, start.data(), int(start.size())) == 1);
    // 对照实例先用相同种子和规则开局，才能恢复检查点。
    Check(GameCore_Write(restored, start.data(), int(start.size())) == 1);
    // 一段在帧 1 起手，到了取消窗口先按技能一。
    const int skillFrame = 1 + config[2 + ChainOffset(1)];
    // 紧接着按普攻尝试接二段。
    const int secondStart = skillFrame + 1;
    // 从二段起手走到它的取消窗口，再按一次普攻接三段。
    const int thirdStart = secondStart + config[2 + ChainOffset(5)];
    // 在三段的命中时刻结束检查，包含其最后一次空挥判定。
    const int end = thirdStart + config[2 + AttackOffset(6) + 2];
    // 逐帧驱动两个角色，覆盖每次尝试取消或起手。
    for (int frame = 1; frame <= end; ++frame)
    {
        // 取消窗口先发技能一，其余三个指定帧发普攻，其他帧输入为空。
        const int intent = frame == skillFrame ? 2 << 2 :
            (frame == 1 || frame == secondStart || frame == thirdStart) ? 1 << 2 : 0;
        // 两席输入完全相同，测试双方以同一规则空挥续段。
        const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, intent, intent});
        // 分别存原实例和恢复实例在该帧的输出。
        DisplayBytes output{}, resumed{};
        // 先向正向实例投递整帧。
        Check(GameCore_Write(live, packet.data(), int(packet.size())) == 1);
        // 读返回的完整结果，使正向世界推进一帧。
        Check(GameCore_Read(live, output.data(), int(output.size())) == int(output.size()));
        // 已空挥的一段恢复到取消窗口时，两个座位都只开放普攻续段。
        // 在技能尝试前一帧保存状态，正好可观察下一帧可用槽。
        if (frame == skillFrame - 1)
        {
            // 两席许可掩码都必须是 1，只允许普攻续段。
            Check(ReadWord(output.data() + 19 * 4) == 1 && ReadWord(output.data() + 20 * 4) == 1);
            // 分配容纳完整世界的检查点缓冲。
            Checkpoint checkpoint{};
            // 保存当前未命中、但可普攻续段的世界。
            Check(GameCore_SaveCheckpoint(live, checkpoint.data(), int(checkpoint.size())) == int(checkpoint.size()));
            // 恢复到对照实例并取同一帧的基线。
            Check(GameCore_RestoreCheckpoint(restored, checkpoint.data(), int(checkpoint.size()), resumed.data(), int(resumed.size())) == 1);
            // 恢复后的完整基线必须保持空挥时的所有状态。
            Check(output == resumed);
        }
        // 技能或普攻输入到了之后，两局都输入同一后缀。
        else if (frame >= skillFrame)
        {
            // 对照实例接纳相同的完整输入帧。
            Check(GameCore_Write(restored, packet.data(), int(packet.size())) == 1);
            // 取回恢复实例的这一帧结果。
            Check(GameCore_Read(restored, resumed.data(), int(resumed.size())) == int(resumed.size()));
            // 检查动作与其余世界状态在重播中一致。
            Check(output == resumed);
        }
        // 在二段起手前一直是 1，含技能被拒绝的帧；后续依次为动作 5 和 6。
        const uint32_t expected = frame >= thirdStart ? 6u : frame >= secondStart ? 5u : 1u;
        // 对两席分别核对动作、血量和连击反馈。
        for (const Seat seat : SeatOrder)
        {
            // 验证实际动作编号，覆盖拒绝技能和成功接二、三段。
            Check(ReadWord(output.data() + (5 + seat * 6) * 4) == expected);
            // 站位下所有招式都空挥，所以双方血量一直是开局值。
            Check(ReadSignedWord(output.data() + (3 + seat * 6) * 4) == config[2]);
            // 一次实际伤害与确认命中都不应产生。
            Check(ReadWord(output.data() + (14 + seat) * 4) == 0 && ReadWord(output.data() + (21 + seat) * 4) == 0);
        }
    }
    // 销毁正向世界。
    GameCore_Destroy(live);
    // 销毁从取消窗口复现的世界。
    GameCore_Destroy(restored);
}

// 用生产 C ABI 封口一帧，读取完整快照，保证原生负例也推进合法输入帧。
void StepDuel(void* core, int frame, int first, int second, DisplayBytes& output)
{
    const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, first, second});
    Check(GameCore_Write(core, packet.data(), int(packet.size())) == 1);
    Check(GameCore_Read(core, output.data(), int(output.size())) == int(output.size()));
    Check(ReadSignedWord(output.data()) == frame);
}

// 单个动作的权威起手帧、封帧请求、执行动作与命中结果。与实际手势识别相互独立。
struct BranchBeat
{
    // 提交一次请求的逻辑帧，后续无重复输入。
    int start;
    // 已封帧的请求槽，普攻前缀始终为 1。
    int request;
    // 生产快照应出现的动作号。
    int action;
    // 预先锁定的接触帧。
    int hit;
    // 此帧对对方完整结算的伤害值。
    int damage;
};

// 两席逐帧运行同一条招式路线，从新招起手检查点复算完整后缀并并入跨平台回放指纹。
template <std::size_t Size>
uint32_t CheckBranch(const StartWords& settings, const std::array<BranchBeat, Size>& route,
    int branchStart, int endHealth, int endMark, uint32_t fingerprint)
{
    // 按所有角色都选鸦鸦处理，把黑席范围换成相同配套值，镜像用例共用开局包。
    auto config = settings;
    for (int action = 1; action <= ActionCount; ++action)
    {
        config[2 + HitRangeOffset(Black, action)] = config[2 + HitRangeOffset(White, action)];
    }
    const auto start = Encode(config);
    for (const Seat seat : SeatOrder)
    {
        auto core = GameCore_Create();
        auto replay = GameCore_Create();
        Check(GameCore_Write(core, start.data(), int(start.size())) == 1);
        Check(GameCore_Write(replay, start.data(), int(start.size())) == 1);
        DisplayBytes output{}, recovered{};
        std::size_t next = 0, contact = 0;
        const Seat target = Opponent(seat);
        for (int frame = 1; frame <= route.back().hit; ++frame)
        {
            // 双席先相向走十帧，停在可命中的距离。路线按固定逻辑帧出招。
            int black = frame <= 10 ? 2 : 0, white = frame <= 10 ? 1 : 0;
            const bool casting = next < route.size() && route[next].start == frame;
            if (casting)
            {
                (seat == Black ? black : white) = route[next].request << 2;
            }
            StepDuel(core, frame, black, white, output);
            // 起手是新的实际动作，不能把沉踢槽 5 当二段踢或把挑羽槽 6 当旋踢。
            if (casting)
            {
                Check(ReadSignedWord(output.data() + (5 + seat * 6) * 4) == route[next].action);
                Check(ReadSignedWord(output.data() + (6 + seat * 6) * 4) == 0);
                ++next;
            }
            // 受击席不出招，攻击席每招仅在指定接触帧结算一次真实命中。
            const bool lands = contact < route.size() && route[contact].hit == frame;
            Check(ReadSignedWord(output.data() + (14 + seat) * 4) == (lands ? route[contact].damage : 0));
            Check(ReadSignedWord(output.data() + (14 + target) * 4) == 0);
            if (lands)
            {
                // 沉踢命中后只能取消到掠羽。挑羽命中时仍须完成一帧才开放鸦宴。
                if (route[contact].action == LowKickAction || route[contact].action == RisingFeatherAction)
                {
                    const int options = route[contact].action == LowKickAction ? RequestBit(SweepRequest) : 0;
                    Check(ReadSignedWord(output.data() + (19 + seat) * 4) == options);
                }
                ++contact;
                Check(ReadSignedWord(output.data() + (21 + seat) * 4) == int(contact));
            }
            if (frame == branchStart)
            {
                // 新动作龄为 0、尚未接触时恢复一次。检查从下一帧执行的位移、伤害与能量。
                Checkpoint branch{};
                Check(GameCore_SaveCheckpoint(core, branch.data(), int(branch.size())) == int(branch.size()));
                Check(GameCore_RestoreCheckpoint(replay, branch.data(), int(branch.size()), recovered.data(),
                    int(recovered.size())) == 1 && output == recovered);
            }
            else if (frame > branchStart)
            {
                StepDuel(replay, frame, black, white, recovered);
                Check(output == recovered);
            }
            for (uint8_t byte : output)
            {
                fingerprint = Fnv1aByte(fingerprint, byte);
            }
        }
        Check(next == route.size() && contact == route.size());
        Check(ReadSignedWord(output.data() + (3 + target * 6) * 4) == endHealth);
        Check(ReadSignedWord(output.data() + (25 + target) * 4) == endMark);
        GameCore_Destroy(core);
        GameCore_Destroy(replay);
    }
    return fingerprint;
}

// 主动覆盖 v11 的输入边界、旧分段不变及挑羽的地面与能量许可。
void CheckBranchGates(const StartWords& settings)
{
    static_assert(WireVersion == 11 && ConfigWords == 92 && SnapshotWords == 27);
    static_assert(ValidSeatInput(20) && ValidSeatInput(24) && ValidSeatInput(56));
    static_assert(!ValidSeatInput(3) && !ValidSeatInput(28) && !ValidSeatInput(63));
    const auto start = Encode(settings);
    auto core = GameCore_Create();
    DisplayBytes output{};
    Check(GameCore_Write(core, start.data(), int(start.size())) == 1);
    // 沉踢不能从中立起手。地面初始掩码只增加挑羽请求。
    StepDuel(core, 1, LowKickRequest << 2, 0, output);
    Check(ReadWord(output.data() + 5 * 4) == 0 && ReadWord(output.data() + 19 * 4) == GroundedNeutralOptions);
    // 不移动时前两段都空挥。第二段开了 J 的窗口也不能接沉踢。
    for (int frame = 2; frame <= 14; ++frame)
    {
        const int request = frame == 2 || frame == 6 ? JabRequest : frame == 10 ? LowKickRequest : 0;
        StepDuel(core, frame, request << 2, 0, output);
        if (frame == 10)
        {
            Check(ReadWord(output.data() + 5 * 4) == SecondJabAction);
            Check(ReadWord(output.data() + 19 * 4) == RequestBit(JabRequest));
        }
    }
    GameCore_Destroy(core);

    // 分别验证刚够能量的独立起手、同字跳跃抑制以及之后的空中抑制。
    for (int requestMode = 0; requestMode < 2; ++requestMode)
    {
        core = GameCore_Create();
        Check(GameCore_Write(core, start.data(), int(start.size())) == 1);
        for (int frame = 1; frame <= 22; ++frame)
        {
            const int input = frame < 20 ? 0 : (RisingFeatherRequest << 2) |
                (frame == 21 && requestMode == 1 ? JumpInput : 0);
            StepDuel(core, frame, input, 0, output);
            if (frame == 20)
            {
                // 挑羽只按起手前能量判断。该帧恢复到 20，仍不能直接开始。
                Check(ReadWord(output.data() + 5 * 4) == 0 && ReadWord(output.data() + 4 * 4) == 20);
            }
            if (frame >= 21)
            {
                const bool jump = requestMode == 1;
                // 合法整帧即使不能出新招也照常推进，起跳、能量与后续空中状态保持正确。
                Check(ReadWord(output.data() + 5 * 4) == (jump ? 0 : RisingFeatherAction));
                Check(ReadWord(output.data() + 4 * 4) == uint32_t(jump ? frame : frame - 20));
                Check((ReadWord(output.data() + 17 * 4) > 0) == jump);
                if (jump)
                {
                    Check((ReadWord(output.data() + 19 * 4) & RequestBit(RisingFeatherRequest)) == 0);
                }
            }
        }
        GameCore_Destroy(core);
    }
}

// 同帧给两席起跳输入，逐帧对比旧重力和初速。整段轨迹的高度翻倍，落地帧一致。
void CheckDoubleJumpHeight(const StartWords& settings)
{
    // 复制同一份规则，只替换跳跃数值，便于对比两版轨迹。
    auto old = settings;
    // 旧初速是每帧 270 个千分格。
    old[2 + 24] = 270;
    // 旧重力是每帧扣 34 个千分格速度单位。
    old[2 + 25] = 34;
    // 创建使用旧跳跃配置的实例。
    auto baseline = GameCore_Create();
    // 创建使用传入规则的当前实例。
    auto current = GameCore_Create();
    // 编码旧初速与旧重力组合的开局包。
    const auto baselineStart = Encode(old);
    // 编码当前配置的开局包。
    const auto currentStart = Encode(settings);
    // 开启旧配置世界，作为本轮高度对照。
    Check(GameCore_Write(baseline, baselineStart.data(), int(baselineStart.size())) == 1);
    // 开启当前配置世界，使用相同输入节拍。
    Check(GameCore_Write(current, currentStart.data(), int(currentStart.size())) == 1);
    // 每一步分别保存旧配置和当前配置的完整输出。
    DisplayBytes before{}, after{};
    // 用零作为初始高度峰值。
    int peak = 0;
    // 采样 24 帧，覆盖起跳、峰值和落地后的时段。
    for (int frame = 1; frame <= 24; ++frame)
    {
        // 只在第一帧发出跳跃位，此后靠内核重力自然推进。
        const int jump = frame == 1 ? JumpInput : 0;
        // 在同一帧中给黑白两席同样的跳跃输入。
        const auto packet = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, jump, jump});
        // 向旧配置世界写入该帧。
        Check(GameCore_Write(baseline, packet.data(), int(packet.size())) == 1);
        // 向当前配置世界写入相同帧。
        Check(GameCore_Write(current, packet.data(), int(packet.size())) == 1);
        // 读取旧配置的表现快照，使该局推进。
        Check(GameCore_Read(baseline, before.data(), int(before.size())) == int(before.size()));
        // 读取当前配置的表现快照，使该局推进到同一帧。
        Check(GameCore_Read(current, after.data(), int(after.size())) == int(after.size()));
        // 两席按同一个位移规则验证高度。
        for (const Seat seat : SeatOrder)
        {
            // 高度从第 17 个整数槽开始，后一个槽属于白方。
            const auto offset = (17 + seat) * 4;
            // 读取当前配置在这一帧的离地高度。
            const int height = ReadSignedWord(after.data() + offset);
            // 同一帧的高度是旧配置的两倍；落地同帧同样满足。
            Check(height == ReadSignedWord(before.data() + offset) * 2);
            // 更新尝试期间观测到的最高高度。
            peak = std::max(peak, height);
        }
    }
    // 同时锁定最高点和两席的最终地面高度。
    Check(peak == 2416 && ReadSignedWord(after.data() + 68) == 0 && ReadSignedWord(after.data() + 72) == 0);
    // 释放旧配置对照世界。
    GameCore_Destroy(baseline);
    // 释放当前规则的世界。
    GameCore_Destroy(current);
}

// 原生检查入口。任一断言失败就终止进程，全部通过时输出供 CI 跨平台比较的回放指纹。
int main()
{
    // 先固定数值底层行为，再用这些规则跑实际对局。
    CheckMathAndRandom();
    // 先验证当前策划配置能通过生产开局入口。后面的固定回放仍使用原来的沙盒数值，
    // 这样允许独立调整 JSON 数值，同时保留对跳跃、伤害和检查点旧行为的明确断言。
    // 填入当前协议版本和开局操作号，其余字段默认零。
    StartWords configured{WireVersion, 1};
    // 从第三字开始拷入策划生成的默认配置。
    std::copy(DefaultDuelSettings.begin(), DefaultDuelSettings.end(), configured.begin() + 2);
    // 转成与宿主提交一致的小端开局字节。
    const auto configuredStart = Encode(configured);
    // 创建仅用于验证正式配置的临时实例。
    auto configuredWorld = GameCore_Create();
    // 当前 JSON 生成的内容必须能通过生产开局校验。
    Check(GameCore_Write(configuredWorld, configuredStart.data(), int(configuredStart.size())) == 1);
    // 结束临时实例，后面使用回放固定规则。
    GameCore_Destroy(configuredWorld);

    // 固定 v11 版回归数据，使 128 帧已有路线及两条新路线可在跨平台发布时原样复算。
    constexpr int32_t replayRules[] = {
        // 先保留基础场地规则和前几项招式的固定数值。
        300, 4500, 140, 0, 1700, 100, 1, 12, 50, 9, 1568, 3, 8, 0, 15, 2520, 4, 12, 16, 32, 3360, 7, 20, 55,
        // 中间保留跳跃规则、后半招式与部分连招窗口。
        540, 68, 480, 18, 2016, 5, 14, 20, 10, 1680, 3, 8, 0, 13, 1859, 4, 11, 0, 4, 8, 0, 15, 5, 12, 420, 12,
        // 原有字段保留，二段开放沉踢位，三段开放挑羽位。
        21, 16, 210, 0, 6, 13, 100, 6, 4, 9, 110, 31, 5, 11, 150, 46, 1523, 2856, 3528, 2296, 1635, 1770,
        // 新招按五个招式字、四个连段字和独立白席距离追加。
        11, 1350, 3, 10, 0, 4, 9, 60, 8, 1350, 17, 1850, 3, 14, 20, 5, 11, 100, 4, 1850
    };
    // 如果生产配置增删字段，编译时提醒本夹具同步迁移。
    static_assert(sizeof(replayRules) / sizeof(replayRules[0]) == ConfigWords);
    // 创建第一个用于 128 帧回放的实例。
    auto first = GameCore_Create();
    // 创建同规则同种子的第二个实例，稍后逐帧比较。
    auto second = GameCore_Create();
    // 先填开局包的协议号与开局操作号。
    StartWords settings{WireVersion, 1};
    // 将固化的规则字从协议头后开始写入。
    std::copy(replayRules, replayRules + ConfigWords, settings.begin() + 2);
    // 固定旧回放的限时配置为 1200 帧，与不限时用例区分。
    settings[5] = 1200;
    // 指定种子低 32 位。
    settings[ConfigWords + 2] = 42;
    // 指定高 32 位补码位模式，覆盖大于有符号范围的高字。
    settings[ConfigWords + 3] = -123;
    // 验证两席可中立起手的五招距离边界。
    CheckSeatReach(settings);
    // 验证按普攻从内核接出的二、三段距离边界。
    CheckDerivedSeatReach(settings);
    // 验证空挥可续普攻、不可取消技能，以及该状态可恢复。
    CheckWhiffCombo(settings);
    // 验证新请求在中立、空挥、跳跃或能量不足时按权威资格处理。
    CheckBranchGates(settings);
    // 验证新版跳跃走势翻倍并与基准在同一帧落地。
    CheckDoubleJumpHeight(settings);
    // 验证保存、恢复、帧游标和重播一致性。
    CheckCheckpoint(settings);
    // 验证不限时对局超过旧时限后仍可恢复并通过击倒结算。
    CheckUnlimitedDuel(settings);
    // 将固定规则和种子形成两局共用的开局包。
    const auto config = Encode(settings);
    // 先复制一份规则，构造不能影响正式开局的负例。
    auto invalidSettings = settings;
    // 写入早于当前版本的协议号。
    invalidSettings[0] = WireVersion - 1;
    // 将旧版本负例编码为正常长度的包。
    auto invalid = Encode(invalidSettings);
    // 断言旧协议开局被拒绝。
    Check(GameCore_Write(first, invalid.data(), int(invalid.size())) == -1);
    // 再从合法设置开始，单测错误的逻辑帧长。
    invalidSettings = settings;
    // 把第九个配置字的时长改成 66 毫秒。
    invalidSettings[10] = 66;
    // 重新编码只改变时间步长的开局包。
    invalid = Encode(invalidSettings);
    // 即使当前协议号正确，步长不匹配仍必须拒绝。
    Check(GameCore_Write(first, invalid.data(), int(invalid.size())) == -1);
    // 错误相邻边使用位宽内的沉踢槽，开局仍须拒绝连招图越权。
    invalidSettings = settings;
    invalidSettings[2 + ChainOffset(1) + 3] |= RequestBit(LowKickRequest);
    invalid = Encode(invalidSettings);
    Check(GameCore_Write(first, invalid.data(), int(invalid.size())) == -1);
    // 开局的所有负例都不占用实例，第一个实例依然可以接纳合法配置。
    Check(GameCore_Write(first, config.data(), int(config.size())) == 1);
    // 第二个实例以完全相同的规则和种子开局。
    Check(GameCore_Write(second, config.data(), int(config.size())) == 1);
    // 在首帧缺失时先投帧 2，拒绝后仍能从帧 1 开始。
    // 编码直接跳到帧 2 的整帧包。
    auto gap = Encode(std::array<int32_t, 5>{WireVersion, 2, 2, 0, 0});
    // 应拒绝跳帧且保持帧 1 为下一条合法输入。
    Check(GameCore_Write(first, gap.data(), int(gap.size())) == -1);
    // 两边各留一个快照字节缓冲，供逐帧比对。
    DisplayBytes left{}, right{};
    // 连续写满 128 个输入槽，故意推迟读取制造背压。
    for (int frame = 1; frame <= 128; ++frame)
    {
        // 黑方先跳并右移，之后普攻；白方先左移，随后请求大招。
        auto input = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, frame == 1 ? (JumpInput | 2) : frame < 11 ? 2 : 4, frame < 11 ? 1 : 12});
        // 第一个实例必须接纳每条连续输入。
        Check(GameCore_Write(first, input.data(), int(input.size())) == 1);
        // 第二个实例录入完全相同的输入序列。
        Check(GameCore_Write(second, input.data(), int(input.size())) == 1);
    }
    // 预先保存第 129 帧，背压消失后原包重送。
    auto excess = Encode(std::array<int32_t, 5>{WireVersion, 2, 129, 0, 0});
    // 两个环的容量是固定的。第 129 帧遇到背压后保留原包，消费完再提交。
    Check(GameCore_Write(first, excess.data(), int(excess.size())) == 0);
    // 只给一个字节的读缓冲，必须出错且留下完整队列。
    Check(GameCore_Read(first, left.data(), 1) == -1);
    // 对完整显示快照逐帧滚动摘要，发布流程会比较 Windows 和 Linux 重播结果。
    // 以 FNV-1a 初值累积所有帧的完整输出字节。
    uint32_t replayFingerprint = 2166136261u;
    // 按输入帧号顺序消费两边的输出。
    for (int frame = 1; frame <= 128; ++frame)
    {
        // 读第一局的下一条完整结果。
        Check(GameCore_Read(first, left.data(), int(left.size())) == int(left.size()));
        // 读第二局的对应结果。
        Check(GameCore_Read(second, right.data(), int(right.size())) == int(right.size()));
        // 每帧检查字节内容相同，同时确认帧号低字节正好等于当前帧号。
        Check(left == right && left[0] == frame);
        // 把这一帧的每个输出字节都纳入整个序列的回放指纹。
        for (uint8_t byte : left)
        {
            // 沿用之前的累积值继续混入，不在帧边界重置。
            replayFingerprint = (replayFingerprint ^ byte) * 16777619u;
        }
        // 字节偏移 68 对应黑方高度的低位；首帧跳跃不能仍然贴地。
        // 起跳与内部速度的固定断言只在首帧检查。
        if (frame == 1)
        {
            // 高度的低两字节至少有一个非零，说明首帧已经离地。
            Check(left[68] != 0 || left[69] != 0);
            // 额外覆盖第一帧黑方起跳后的高度和隐藏垂直速度。
            Check(ReadWord(left.data() + 64) == 0x129d2f4au);
        }
    }
    // 消费队列后重发原封不动的第 129 帧，确认背压未占用编号。
    Check(GameCore_Write(first, excess.data(), int(excess.size())) == 1);
    // 释放第一回放实例及其尚未消费的测试输入。
    GameCore_Destroy(first);
    // 释放已跑完同一回放序列的第二实例。
    GameCore_Destroy(second);

    // 双方同时命中时，免伤帧保留两个命中事件；关闭开关后的下一轮攻击正常扣血。
    // 创建用于互击和免伤切换的原始种子实例。
    auto duel = GameCore_Create();
    // 创建只改初始种子的镜像实例。
    auto mirror = GameCore_Create();
    // 复制原始配置，保留相同的招式和场地规则。
    auto otherSettings = settings;
    // 调整种子高字，故意让帧指纹不同。
    ++otherSettings.back();
    // 给镜像实例编码独立的开局包。
    const auto otherConfig = Encode(otherSettings);
    // 使用新种子开启镜像局。
    Check(GameCore_Write(mirror, otherConfig.data(), int(otherConfig.size())) == 1);
    // 使用原种子开启互击主实例。
    Check(GameCore_Write(duel, config.data(), int(config.size())) == 1);
    // 跑到第二次互击命中，覆盖免伤前后两个阶段。
    for (int frame = 1; frame <= 23; ++frame)
    {
        // 前十帧让双方相向进入射程。
        const bool approach = frame <= 10;
        // 首次命中所在的第 14 帧仍开启免伤，之后关闭。
        const int protectedFrame = frame <= 14 ? RevGameCore::NoDamageFrameBit : 0;
        // 生成两席完整输入，两次同时普攻，免伤位只写入黑方输入字。
        auto input = Encode(std::array<int32_t, 5>{WireVersion, 2, frame, (approach ? 2 : (frame == 11 || frame == 20 ? 4 : 0)) | protectedFrame, approach ? 1 : (frame == 11 || frame == 20 ? 4 : 0)});
        // 提交真实整帧给主实例。
        Check(GameCore_Write(duel, input.data(), int(input.size())) == 1);
        // 读取主实例在这一帧的完整状态。
        Check(GameCore_Read(duel, left.data(), int(left.size())) == int(left.size()));
        // 给异种子实例写同样的帧流。
        Check(GameCore_Write(mirror, input.data(), int(input.size())) == 1);
        // 读取异种子实例的输出准备逐字节对账。
        Check(GameCore_Read(mirror, right.data(), int(right.size())) == int(right.size()));
        // 同样的战斗动作仍然产生相同画面，但种子不同必须被指纹识别。
        // 至少指纹字段必须使两段完整快照不同。
        Check(left != right);
        // 逐字节缩小差异范围，验证其他字段一致。
        for (std::size_t i = 0; i < left.size(); ++i)
        {
            // 跳过字节 64 到 67 的指纹字，保留其他所有位置。
            if (i < 64 || i >= 68)
            {
                // 异种子仍必须产出相同的当前固定招式状态。
                Check(left[i] == right[i]);
            }
        }
        // 只在两次普攻命中的逻辑帧核对伤害与血量。
        if (frame == 14 || frame == 23)
        {
            // 不论是否免伤，两席都必须产生 9 点原始命中。
            Check(left[56] == 9 && left[60] == 9);
            // 第一次保留原血量，第二次双方各扣 9。
            const int health = settings[2] - (frame == 14 ? 0 : 9);
            // 同时验证两席血量，确认谁先遍历不会影响互击结果。
            Check(ReadSignedWord(left.data() + 12) == health && ReadSignedWord(left.data() + 36) == health);
        }
    }
    // 释放互击主实例。
    GameCore_Destroy(duel);
    // 释放异种子镜像实例。
    GameCore_Destroy(mirror);
    // 两条固定新路线均跑黑白镜像，每帧完整快照进入原有跨平台回放指纹。
    const std::array<BranchBeat, 6> lowKick{{
        {65, 1, 1, 68, 9}, {69, 1, 5, 72, 10}, {73, 5, 7, 76, 11},
        {77, 4, 4, 82, 18}, {83, 2, 2, 87, 15}, {88, 3, 3, 95, 32}
    }};
    const std::array<BranchBeat, 5> risingFeather{{
        {65, 1, 1, 68, 9}, {69, 1, 5, 72, 10}, {73, 1, 6, 77, 13},
        {78, 6, 8, 81, 17}, {83, 3, 3, 90, 32}
    }};
    replayFingerprint = CheckBranch(settings, lowKick, 73, 205, 52, replayFingerprint);
    replayFingerprint = CheckBranch(settings, risingFeather, 78, 219, 0, replayFingerprint);
    // 输出整个回放的 32 位指纹，供发布流水线对比不同平台。
    std::printf("RevGameCore replay fingerprint: %08x\n", static_cast<unsigned int>(replayFingerprint));
    // 输出全部原生检查通过的可读标记。
    std::puts("RevGameCore deterministic FIFO checks passed");
}
