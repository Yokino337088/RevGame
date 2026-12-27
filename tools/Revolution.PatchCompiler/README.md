# RevPatch 离线编译工具

把一组带 `[RevPatchable]` 的纯函数转换为 RVP1 方法文件，并为 IL2CPP、Mono 和桌面 C# 生成强类型调用桥。开发机或 CI 需要 .NET 8 SDK。工具复用 SDK 自带的 Roslyn，并从相邻 Unity 工程链接实际运行时的格式和校验器。Unity 客户端无需下载这个编译器。

## 运行示例

在本目录执行下面的命令。这里的 `global.json` 选择 .NET 8 SDK。

```powershell
dotnet build -c Release
dotnet run -c Release --no-build -- demo
dotnet run -c Release --no-build -- bench
```

- `demo` 在同一个进程内读取两份随工具交付的源码，对比编号和字节，只把变化的方法交给运行时。候选准备期间经验门槛仍为 1100，启用后为 700，撤销后恢复 1100。具体示例见 [初版](Demo/Rules/ExampleRules.cs)、[修改稿](Demo/Changed/ExampleRules.cs) 和 [切换调用](Demo/Showcase.cs)。
- `bench` 在 .NET 进程中对照直接 C#、未安装补丁的调用桥、安装相同规则后的调用桥。第二组直接比较**修改稿 C# 和相同修改稿的 RVP1**。它同时覆盖只改变数字的 AOT 模板和新增分支的解释器。若需要固定 JIT 层级，可仅在这一命令所在进程环境设置 `DOTNET_TieredCompilation=0`。每组 6 轮预热、15 轮各 25 万次，输出中位耗时、测量窗口分配与校验和。必须分路径看数据，.NET 数值不能替代目标设备证据。
- `dotnet run -c Release --no-build -- test` 是云端回归入口。使用上述示例和拒绝样本，检查生成文件一致性、原子替换、非法输入、循环预算和回退。

## 集成到自己的项目

1. 准备一个只包含规则源码的目录。按示例声明普通命名空间下的公开静态类。公开静态方法使用唯一且长期稳定的编号。
2. 首次构建基础客户端时，生成目录索引、强类型桥和可选的快速模板。以下输出全部位于本地构建中间目录。实际接入时将两个生成的 C# 文件放入**同一个能引用规则及 Revolution.Patch 的程序集**，保持在规则输入目录之外。

```powershell
dotnet run -c Release -- build --source Demo/Rules --out obj/base --bridge obj/base/Bridge.g.cs --aot obj/base/Formulas.g.cs
```

3. 在游戏首次检查更新前调用 `Revolution.RevPatchCatalog.RegisterAll()`，保证静态入口先注册。游戏业务通过 `ExampleRulesPatch.ExperienceNeeded(...)` 取值。直接调用 `ExampleRules.ExperienceNeeded(...)` 会一直使用内置代码。
4. 给同一个基础包制作更新时，修改规则方法体，用 `build --source <目录> --out <候选目录> --bridge <临时桥.cs>` 重新编译。若生成桥或主机结构变化，由发行端安排新基础包。**已有基础包的 AOT 模板不替换**。候选指令只能在形状完全一致时使用它。
5. 使用项目的签名发布和交付机制，将 `index.json` 中变化的 `<sha256>.rvp` 与对应资源配对发布。独立编译命令不持有签名私钥，也不负责上传。设备先核对可信来源、签名、文件摘要和客户端兼容性，再调用 `RevPatch.Prepare(files)`。在安全交接点调用 `RevPatch.Activate(candidate)`，失败时保留旧快照。重启时从已验证的本地记录重建，`RevPatch.Reset()` 只清内存，不修改磁盘和存档。

`Prepare` 构造的是**相对于安装包的完整覆盖集合**。例如已更新规则 A，本次只更新 B，网络可以只传 B，激活时仍要把缓存中的 A 与新的 B 一起交给运行时。省略 A 会恢复内置版本。文件层负责决定下载哪些字节，运行时负责确定哪些方法当前需要覆盖。

## 约束和错误

| 项目 | 支持范围 |
| --- | --- |
| 数值类型 | `int`、`float`、`bool`。同一方法最多 8 个只读值参数，必须返回一个上述类型的值 |
| 语法 | 局部变量、四则及取余、比较、短路、条件表达式、整数 switch、if、普通返回、有限 for 循环 |
| 循环 | `for (int i = 0; i < 4; i++)` 形式，字面上限 1 至 64，循环体不得改写索引 |
| 数学 | `System.Math.Min`、`Max`、`Abs` 对应整数与单精度重载 |
| 调用 | 同批其他已标记方法在构建期内联，禁止递归。无法访问任意宿主对象、I/O、反射或异步环境 |
| 运行时 | 每方法最多 128 个寄存器、1024 条静态指令。单次最多执行 4096 条，触及预算或危险算术时由调用桥恢复内置逻辑 |
| 模板 | 可选 `--aot`，只收不超过 96 条、无回跳、不含整数除法、整数取余和整数绝对值的程序。执行前对仅清零常量数据位的完整 RVP1 做结构比对 |

构建失败时查看标准错误给出的源码与原因，退出码非零时禁止发布。规则更改要保持纯计算。扣除道具、写入存档、选择随机数和修改 Unity 对象仍由宿主负责。即使规则返回一个有效数字，宿主也须校验它是否在业务允许的范围内。
