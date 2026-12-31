# RevGameCore · 决斗内核

C++17 独立工程。参考 MiniGameCore 的 FrameWindow、CorePipeline 与战斗 PartA / PartB 分段，采用 RevGame 自己的双座位规则与通信契约。

## 确定性规则

- 逻辑帧固定为 **20 Hz（50 ms）**。内核只按连续封帧推进，Unity 用独立的表现时钟读取快照。当前 `frameLimit=0`，双方通过击倒分胜负。
- 水平位移、跳跃和命中距离都用 `FixedPoint`。每格 1000 个原始单位，乘法向零截断，超范围结果饱和到 int32 边界。血量、能量和帧号使用整数。
- 宿主按约定的 UTF-16 小端字节将统一决斗 ID 派生为种子。开局 FIFO 把种子交给原生实例，`DeterministicRandom` 用 SplitMix64 扩种并以 xorshift128+ 抽样。完整随机状态参加指纹。当前招式没有概率规则，已有命中和伤害值固定。
- `SeatOrder` 固定黑方在前、白方在后，移动、命中、能量和状态输出均按该顺序处理。FIFO 按连续帧号执行。`DuelDamage` 先读取两席命中，再统一提交扣血。同帧互击可以同时致死，免伤帧保留命中反馈。
- 帧指纹采用 MiniGameCore 的逐字节 FNV-1a 方式。按固定字段顺序混入小端帧号、胜负、两席状态、配置、初始种子、隐藏的垂直速度和完整 RNG 状态。内部使用 32 位，快照输出保留非负 31 位供现有整数协议传输。

## 构建与配置

从仓库根目录执行：

    py -3 RevGame_Client/RevGameCore/Config/GenerateDuelConfig.py
    cmake -S RevGame_Client/RevGameCore -B .codex/work/rev-duel-native -G "Visual Studio 17 2022" -A x64
    cmake --build .codex/work/rev-duel-native --config Release
    ctest --test-dir .codex/work/rev-duel-native -C Release --output-on-failure --no-tests=error

本机 CMake 可构建开发候选。项目常规回归和正式入库沿 `revgame-native-windows.yml`。该流程统一构建 Windows x64 DLL、Android ARM64 和 ARMv7 共享库以及 WebGL wasm32 归档。Windows、Linux 和 WebGL 的回放指纹通过对账后，机器人在同一次提交同步 Unity 插件及两份回执。手动触发 Player 出包前，仓库会校验这些插件与当前源码一致。

WebGL 使用同一套 C++17 源码。运行 `BuildWebGL.py --unity <Unity.exe> --output <libRevGameCore.a>`，用目标 Editor 自带的 Emscripten 生成归档，内核回归通过后放到 Unity 的 `Assets/Plugins/RevGameCore/WebGL`。WebGL Player 通过 `DllImport("__Internal")` 使用静态 C ABI。见 [WebGL 原生插件与 P/Invoke 复盘](../文档/安卓构建踩坑报告/WebGL原生插件与PInvoke踩坑复盘_2026-11-21.html)。

Android 使用 NDK r28.2 构建 ABI 为 `arm64-v8a` 和 `armeabi-v7a` 的两份 `libRevGameCore.so`。两者使用 API 22 和静态 C++ 标准库，ELF LOAD 段均按 16 KiB 对齐。Unity 现有导入设置按原 ABI 路径选择对应共享库。

`game.pvp.duel-atlas` 核对 22 个角色动作片段和切片引用，并打包随内置场景交付的 Sprite Atlas V2。Android 出包前构建并发布 Android AB，将 `Assets/StreamingAssets/PC` 临时移出工程，再调用 `game.pvp.android-duel-player`。构建动作会检查 PC 资源已隔离。完成后将 PC 目录和原有 `.meta` 归还到原位。

工程路径含中文时，可在纯 ASCII 的独立副本里保留 Android AB 并排除 PC AB，再以 Android 目标调用批处理入口 `RevGame.Editor.GamePvpBuild.BuildAndroidDuelTestBatch`。它输出到副本的 `Builds/AndroidDuelTest/Player`，供验包后复制。测试包锁定横屏，启动时请求 1920×1080 全屏渲染。

Unity 自带 AGP 7.1.2 的本地测试包可用 Android API 32 组装。如果自动选择 API 35 后 D8 读取 `android.jar` 失败，可在副本的 `Library/Bee/Android/Prj/Mono2x/Gradle` 中让 launcher 和 unityLibrary 都使用 API 32，再运行 `:launcher:assembleDebug`。验包时检查 Manifest 横屏声明、Mono 和 ARMv7 原生库，以及 APK 只含 Android AB。

开发版客户端在兼容且已连接的服务器或局域网棋局中显示「决斗测试」。服务器测试入口使用 Debug Gate，在「服务器地址」填写部署方提供的域名或公网 IP 加 KCP 端口。点击会请求权威直接切场，双方 Ready 后开始封帧。

内置决斗场景引用 `GameRes/Art/Pvp/Duel/Animations` 的动画和角色图集、`GameRes/Material/Pvp/DuelScene` 的材质及 `GameRes/Effects/Pvp/DuelScene` 的粒子预制体。选角、加载和战斗 HUD 通过 RevUI 打开，选角与加载共用的材质在 `GameRes/Material/UI/PvpDuelPrep`。HUD 与准备页各有资源包。

当前规则源为 `Config/Duel.v2.json`，`Duel.v1.json` 保留为上一版参照。运行生成器会同步更新原生头文件和托管配置。配置指纹包括棋盘资格阈值、固定步长、两席命中距离、跳跃参数和取消图。宿主在选角后将角色范围写入相应席位。前 72 字保留旧字段位置，沉踢和挑羽各追加五字基础、四字取消和一个白席距离。

## 帧流与生命周期

1. 中局手数和盘面估算分差均过门槛，劣势座位才可发起。Fantasy 服务端重放已校验棋谱再判资格。P2P 黑方宿主核对白方请求的棋盘指纹。
2. 决斗冻结围棋。GameFlow 用 RevScene 切到独立场景并保留原 PvP 域。场景加载完成才发送 Ready。服务器 Gate、P2P 黑方和本地宿主各自拥有对应场次的权威封帧器。
3. 每个座位每帧的第一条有效意图锁定，两席齐备才可封帧。重复包不改写历史，缺帧时停止推进。拉取从最后连续帧开始，每包最多 64 帧。电脑通过同一条命令链发输入。
4. C# 用 SafeHandle 持有每局实例。C ABI 提供生命周期、FIFO 读写和帧边界检查点，消息采用小端定宽整数。C++ 只在完整帧通过校验后推进，按先双方移动与招式、再同时结算命中、最后产出快照的顺序运行。
5. HUD 插值、精灵播放和 DOTween 只读取显示快照。决斗结果独立展示，围棋 Elo 仍由原有围棋结算入口处理。服务端房间保留决斗命令供补帧，P2P 暂无宿主迁移和断线后重入。

## 线格式

| 方向 | 字段，均为小端 32 位整数 |
|---|---|
| 开局输入 | 协议版本 11，操作 1，92 项配置，64 位种子的低字和高字，共 384 字节 |
| 整帧输入 | 协议版本 11，操作 2，从 1 开始的帧号，黑方意图，白方意图，共 20 字节 |
| 帧输出 | 帧号、结果、两席状态、两侧命中伤害、世界指纹、两席跳跃高度、可用动作、连击、硬直和鸦印剩余帧数（共 27 字） |

每席意图保持六位。低两位是方向，随后三位是请求槽，第六位是跳跃。槽 1 经核心派生实际动作 1、5、6。槽 5 对应实际动作 7 沉踢，只在地面且二段踢命中后的窗口内启动，后续只可接掠羽。槽 6 对应实际动作 8 挑羽，可从地面中立起手，也可接在旋踢命中后，与鸦袭共享连段中的一次使用机会，后续只可接鸦宴。与跳跃同时提交时，核心按原规则处理跳跃与走位，并抑制两个地面请求。请求槽 7 和冲突方向仍在入队时拒绝。

鸦袭命中后施加 60 帧鸦印。掠羽消耗鸦印并增加 10 点伤害，挑羽不改标记。技能取消和连击读取真实命中。前冲用定点的累计缓入缓出进度计算，命中帧走完整段，受击打断时停止。客户端与权威服务须使用同版核心和规则指纹。队列写满返回背压，读取空间不足时保留输出。

## 联机帧指纹对账

当前每 **40 个逻辑帧**采样一次，终局补采一次（终局恰好在周期帧时只采一次）。本地计算的样本按帧号附在现有联机请求中，未确认时每半秒最多补送一次。权威端用原生历史核对每席的同帧指纹，再把双方共同通过的帧号送回两端。重复报告只重新确认，跳过应报的中间帧会被拒绝。首个有效样本不一致时，权威停止封帧，两端得到具体分歧帧号。终局以后仅以低频读请求等待双方确认。

## 检查点与逻辑录像

- `DuelAuthority.SaveCheckpoint()` 导出最后一个已执行帧的原生世界。v11 使用 schema 4 和 520 字节，每席仍为 13 字。保存、恢复要求原生输入与输出 FIFO 已排空。恢复需要同一局号、协议及配置，成功后从下一帧继续。显示基线将已经结算过的命中值清零。
- `DuelAuthority.CaptureReplay()` 复制已执行的权威帧。录像包含对局 ID、协议与配置指纹、固定步长、显式帧号、两席输入和逐帧预期结果。通过 `DuelReplay.Serialize()` 与 `Deserialize()` 读写小端字节，调用方可选择保存位置。
- 录像导入和导出以一小时的帧数为上限，以约束文件分配。活跃对局的权威历史继续保留，供延迟客户端补帧。
- `DuelReplay.ReplayInto()` 在独立的原生实例里重放。从检查点续跑时先核对该帧指纹，再应用后续帧。播放复用已经录下来的电脑输入，逐帧比较世界指纹和命中。分歧时报告帧号，调用方应丢弃该播放实例。
- 检查点只覆盖原生战斗世界。网络中尚未封口的输入、权威房间的接收状态与 Unity 表现不属于这个格式。服务端与 P2P 在线补帧仍使用现有历史游标。

验证覆盖 Windows x64 与 WebGL IL2CPP 的本地人机决斗。录像 API 已可用，录像管理界面、跨设备联网恢复及其它 Player 平台分别验收。
