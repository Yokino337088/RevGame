# RevGame_Server · Fantasy 服务端

本目录是 RevGame 的服务端，运行在 .NET 10 LTS 上，使用 [Fantasy](https://github.com/qq362946/Fantasy) 2026.1.2003。Gate 处理九路围棋的连接、棋力匹配和断线恢复。房间所属的 GoBattle 校验棋规，并执行决斗选角、加载屏障和权威封帧。

腾讯云选型、Windows x64 发布与单进程或双进程部署见 [Fantasy 服务端架构与腾讯云部署 · 新手版](文档/Fantasy服务端架构/Fantasy服务端架构与腾讯云部署-新手版.html)。匹配参数和 KCP 复测入口见 [部署配置说明](RevGame.Server/Config/README.md)。

- 客户端在 [`../RevGame_Client`](../RevGame_Client)；
- 玩法见 [`../RevGame_Client/策划案/玩法拓展策划案.html`](../RevGame_Client/策划案/玩法拓展策划案.html)；
- 项目第一目的仍是验证 [Revolution](https://github.com/Yokino337088/Revolution) 框架可行性（见根目录 README）。

## 服务端版本与下载

[GitHub Releases](https://github.com/Yokino337088/RevGame/releases) 提供正式服务端包。推送 `server-v主版本.次版本.修订版本` 形式的标签（例如 `server-v0.2.0`），会从该提交构建 Windows x64 和 Linux x64。两个平台都通过真实 KCP 围棋与决斗验证后，工作流才发布该版本。

```bash
git tag -a server-v0.2.0 -m "RevGame Server v0.2.0"
git push origin refs/tags/server-v0.2.0
```

每个 Release 提供 `RevGame-Server-win-x64.zip`、`RevGame-Server-linux-x64.tar.gz` 和 `SHA256SUMS.txt`。版本页面和附件链接可用于长期下载与部署回溯。

### GitHub Actions 临时出包

`main` 收到涉及服务端、联机探针、共享棋规或决斗依赖的推送时，[RevGame 服务端出包](../.github/workflows/revgame-server-publish.yml)会自动构建。也可以在 GitHub 的 **Actions** 页面进入同名工作流，用 **Run workflow** 选分支出包。

分支推送和手动构建的包可在该次运行的 **Artifacts** 区下载。正式包与临时包都包含 .NET 10 和 ASP.NET Core 运行时，目标机器无需安装 .NET SDK 或运行时。

### 启动服务端

Windows 解压完整 ZIP 后，从解压目录启动。

```powershell
.\Main.exe --m Release --pid 1
```

Linux 使用 `.tar.gz` 保留 `Main` 的执行权限。正式版本可直接下载 `.tar.gz`，Actions 临时产物需先打开 ZIP 外层。云端在 Ubuntu 22.04 x64 验证，运行需要系统自带的 glibc、ICU、OpenSSL 等常规库。

```bash
tar -xzf RevGame-Server-linux-x64.tar.gz
cd revgame-server
./Main --m Release --pid 1
```

默认配置启动一个 Gate 和四个 GoBattle。请一起部署配置、`Hotfix.dll`、`Hotfix.pdb` 和对应平台的原生库。Windows 包使用 `RevGameCore.dll`，Linux 包使用云端从同一提交编译的 `libRevGameCore.so`。

### 云服务器网络

发布包的 Gate 默认在 `0.0.0.0:20000` 监听 KCP。云安全组和系统防火墙允许玩家来源访问 **UDP 20000** 后，玩家在九路围棋的「服务器对战」填 `云服务器公网 IPv4 或域名:20000`。同机 Gate 和 Battle 的 TCP `11002–11006` 只监听 `127.0.0.1`。

`Fantasy.config` 的 `outerIP="auto"` 默认公布服务端网卡的 IPv4。公网地址由云平台 NAT 映射时，可以在启动前通过 `REVGAME_PUBLIC_HOST` 指定云控制台给出的公网 IPv4 或域名，值只填主机部分。下面用文档示例 IP 展示启动方式，部署时替换成实际地址。玩家手动填地址即可连接，此变量用于让服务端公布同一个地址。

```powershell
$env:REVGAME_PUBLIC_HOST = '203.0.113.10'
.\Main.exe --m Release --pid 1
```

```bash
REVGAME_PUBLIC_HOST=203.0.113.10 ./Main --m Release --pid 1
```

---

## 🚀 一键部署开发环境（新同事先跑这个）

```powershell
# 双击 setup-fantasy-env.cmd 也行；命令行方式：
cd RevGame_Server
powershell -ExecutionPolicy Bypass -File setup-fantasy-env.ps1            # 检查 + 缺什么补什么
powershell -ExecutionPolicy Bypass -File setup-fantasy-env.ps1 -CheckOnly # 只检查，不装
```

脚本按 Fantasy 官方标准环境逐项核对，**缺什么就按官方方式装什么**，幂等可重复执行：

| 检查项 | 缺失时的动作 |
|---|---|
| .NET 10 SDK（含两个 10.0.x 共享框架） | 优先 `winget install --id Microsoft.DotNet.SDK.10 --exact`，也可使用官方 `dotnet-install.ps1 -Channel 10.0` 安装到用户目录 |
| git | 只报告并给下载地址（UPM 拉包、克隆示例都依赖它） |
| **Fantasy.Cli** | `dotnet tool install -g Fantasy.Cli`；`-Force` 则 `dotnet tool update -g` |
| Unity 编辑器 | 只报告；校验是否等于 `ProjectVersion.txt` 里的 `2022.3.15f1c1`（版本不符会污染工程） |
| MongoDB（可选） | 只报告。默认配置的连接串留空，围棋与决斗状态保存在内存 |
| 工程与工具目录 | 缺少工具时尝试用 `fantasy add` 补齐，最后通过 `Main.csproj` 构建三个服务端项目 |

| 参数 | 作用 |
|---|---|
| `-CheckOnly` | 只体检不安装，适合 CI 与"先看看缺什么" |
| `-Force` | 已装 Fantasy.Cli 也升级到最新 |
| `-SkipRestore` | 跳过服务端入口项目的 NuGet 还原和构建 |

退出码：`0` = 无阻塞项（可能有 WARN），`1` = 存在 FAIL。
输出一律三态（`OK` / `WARN` / `FAIL`），不会静默跳过失败项。

> 脚本已处理 Fantasy CLI 的两个非交互坑：预设 `FANTASY_CLI_LANG=Chinese`（否则首次运行会弹语言菜单，
> 在无终端环境直接抛异常），以及 `fantasy add` 必须显式传 `-t`。
> `.ps1` 文件保存为 **UTF-8 with BOM**，避免 Windows PowerShell 5.1 把中文按 ANSI 解码成乱码。

---

## 一、目录怎么分（按功能）

```text
RevGame_Server/
├─ RevGame.Server/                    ← Fantasy CLI 生成的工程根（相对路径被工具硬编码，别乱搬）
│  ├─ Client/
│  │  └─ Unity/                        客户端侧产物：导出的协议代码、客户端接入说明落在这里
│  ├─ Config/                          部署 / 环境配置：Control Center 地址、多机多进程拓扑、本地化覆盖
│  ├─ Server/                          服务端程序集（解决方案本体）
│  │  ├─ Main/                           进程入口：AssemblyHelper → Fantasy Entry.Start()
│  │  ├─ Entity/                         业务实体与组件（含 Fantasy.config / Fantasy.xsd）
│  │  └─ Hotfix/                         热更逻辑层，引用 Entity
│  └─ Tools/                           官方工具（由 fantasy add 提取，随仓库保存）
│     ├─ NetworkProtocol/                 协议定义：Inner/Outer 的 .proto、OpCode.Cache、路由与漫游类型
│     ├─ ProtocolExportTool/              协议导出器（dotnet Fantasy.ProtocolExportTool.dll export）
│     ├─ NLog/                            NLog 日志配置
│     ├─ Fantasy.Net/                     框架源码镜像（备查；实际依赖走 NuGet）
│     └─ Fantasy.Unity/                   Unity 包镜像（实际安装走 UPM git 依赖）
└─ .gitignore                          bin/obj、IDE 缓存、日志不入库
```

**分工原则**：`Server/` 只放会被编译进服务端的代码；`Tools/` 只放工具与协议定义；`Client/` 只放给客户端的东西；
`Config/` 只放"换环境要改"的配置。业务模块以后建在 `Server/Entity`（数据与组件）与 `Server/Hotfix`（逻辑）里，不新开平行目录。

## 二、已完成的接入项

| 项 | 结果 |
|---|---|
| CLI 工具 | `dotnet tool install -g Fantasy.Cli` → `fantasy` 命令可用，版本 `2026.1.2003` |
| 服务端工程 | `fantasy init -n RevGame.Server` 生成，当前目标为 **net10.0**，三程序集 Main / Entity / Hotfix |
| 官方组件 | `fantasy add` 提取 NetworkProtocol、ProtocolExportTool、NLog、Fantasy.Net、Fantasy.Unity |
| 启服配置 | `Server/Entity/Fantasy.config` + `Fantasy.xsd` 自动生成（单机单进程单 World 模板，注释完整） |
| Unity 客户端包 | `Packages/manifest.json` 增加 `com.fantasy.unity`，UPM git 依赖方式引入，锁定 tag `2026.1.2003` |
| Unity 解析结果 | Unity 2022.3.15f1c1 已解析成功并写入 `packages-lock.json`，编译无报错 |
| AI 技能包 | 官方 `Skills/fantasy-net` 复制到仓库 `.codex/skills/fantasy-net`（89 个文件） |
| 编译入口 | `dotnet build Server/Main/Main.csproj` |

> Unity 侧安装方式（已写进 `manifest.json`，无需手动操作）：
> ```
> "com.fantasy.unity": "https://github.com/qq362946/Fantasy.git?path=/Fantasy.Packages/Fantasy.Unity#2026.1.2003"
> ```
> 该包依赖 `com.unity.nuget.newtonsoft-json`，由 UPM 自动补齐。

## 三、常用命令

```powershell
cd RevGame_Server/RevGame.Server

# 编译
dotnet build Server/Main/Main.csproj

# 启动服务器（读 Server/Entity/Fantasy.config）
# launchSettings 已带 --m Develop；直接跑 dll 时必须自己补参数，否则报 "Command line format error!"
dotnet run --project Server/Main/Main.csproj
dotnet Server/Main/bin/Debug/net10.0/Main.dll --m Develop

# 导出协议（改完 Tools/NetworkProtocol 下的 .proto 后执行）
.\export-protocol.ps1
```

CLI 的两个坑（脚本化时必看）：

```powershell
# 1) 不设语言环境变量会弹交互式选择，非交互终端直接抛异常
$env:FANTASY_CLI_LANG="Chinese"

# 2) init 默认走交互向导，纯参数模式必须显式关掉
fantasy init -n RevGame.Server -p . --interactive false
```

## 四、启动与版本边界

- 从 DLL 启服时使用 `--m Develop` 或 `--m Release --pid <配置里的进程号>`。默认 Process 1 同时启动一个 Gate 和四个 GoBattle。客户端连 `UDP 20000`，五个内网 TCP 端口留在回环。
- .NET 10 变更覆盖服务端和联机探针。`Fantasy-Net` 及 Unity 的 UPM 包继续锁定 2026.1.2003，外网协议沿用当前客户端。Gate 和 Battle 的内网协议要整组发版。
- `Tools/Fantasy.Net` 是用于查阅的源码镜像。实际编译依赖来自 NuGet。
- Windows 发布目录保留 `Hotfix.pdb` 和 `RevGameCore.dll`。前者用于启动时加载逻辑程序集，后者在决斗中执行原生逻辑。
