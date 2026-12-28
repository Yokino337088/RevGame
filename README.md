# 🧪 **RevGame·围棋大作战**
# 实践是检验真理的唯一标准
### 认识从实践始，经过实践得到了理论的认识，还须再回到实践去

[**🎮 在浏览器试玩围棋大作战**](https://yokino337088.github.io/RevGame/) · [**📥 下载安卓 / Windows 客户端**](https://github.com/Yokino337088/RevGame/releases) · [完整包和精简包怎么选](#player-download) · [在游戏里更新](#player-update)

**想离线畅玩选 Full，想先玩第一章选 Lite。** 两种包都能在大厅手动检查更新。游戏启动时只恢复本机版本，不会要求你先连上 GitHub 才能进入已安装的本地内容。

### 🌐 网页和 Windows、安卓在同一局域网下联机

1. **在同网的一台电脑上启动一份桥。** 使用包含桥接功能的同版网页和客户端。从 [Releases](https://github.com/Yokino337088/RevGame/releases) 下载同版的 `RevGame-LAN-Bridge-win-x64.zip`，或从 [WebGL 正式包](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-personal-webgl.yml) 对应构建下载 `RevGame-LAN-Bridge-win-x64`，解压运行 `RevGameLanBridge.exe`，保持窗口打开。开发者也可在仓库根目录用 .NET 8 SDK 执行 `dotnet run --project tools/RevGameLanBridge`。多网卡时可在命令末尾追加 `-- --lan-ip 192.168.1.20`，地址换成这台电脑的实际私网 IPv4。
2. **打开桥接窗口打印的网页链接。** 在这台电脑上选「同机网页入口」，其他设备选带 `?lanBridge=...` 的「同网网页入口」。推荐使用新版 Chrome，按提示允许[访问本地网络](https://developer.chrome.com/docs/modern-web-guidance/guides/security/local-network-access)。Windows 和安卓游戏会自动识别同网桥。
3. **只需一方搜索。** 在「局域网联机」开启「允许空闲时接收邀请」，保持游戏在前台大厅或局域网页。另一方点「搜索同网设备」，选择昵称发出邀请。网页和原生客户端都能当邀请方。受邀者点接受后才建立对局。

桥接使用明文 WebSocket，仅适合可信私网。请允许专用网络内的 TCP 47780 和 UDP 47779 发现消息，避开启用了设备隔离的访客网络。Windows 和安卓互相直连时无需桥接程序。 [接入说明与排查](https://github.com/Yokino337088/RevGame/wiki/局域网01-两台设备怎样找到彼此)

<a name="qq-group"></a>

### 如有更多的问题，欢迎加群讨论

💬 群号 **1130932807** · [电脑点击进入 QQ 加群页](https://qm.qq.com/q/FGtoBCHZuy)

<img src=".github/assets/revgame-qq-group.jpg" width="230" alt="手机 QQ 扫码加入 RevGame 交流群，群号 1130932807">

🎲 RevGame 是用 Unity 制作的围棋主题游戏，也是 Revolution 框架的实际业务验证工程。项目把玩法、跨平台交付和自动化验收放在同一条开发流程里。📚 想先玩可以直接打开上面的试玩页，想看实现和实测可以从 Wiki 进入。 [RevGame Wiki](https://github.com/Yokino337088/RevGame/wiki)

[🧭 为什么自研 RevPatch，没接入 HybridCLR](#revpatch-choice) · [🤖 看 Revolution 的 AI 自动化工作流](#ai-automation) · [📊 性能优化实战](#performance-practice) · [☁️ 了解 GitHub Actions 流水线](#github-actions) · [🧰 技术广度](#technical-breadth) · [📘 新手学习路线](https://github.com/Yokino337088/RevGame/wiki/%E6%96%B0%E6%89%8B%E5%AD%A6%E4%B9%A0%E8%B7%AF%E7%BA%BF-%E4%BB%8E%E7%AC%AC%E4%B8%80%E6%AC%A1%E8%90%BD%E5%AD%90%E5%88%B0%E4%BA%A4%E4%BB%98%E4%B8%80%E9%A1%B9%E6%94%B9%E5%8A%A8) · [🏁 本地上手](#getting-started)

📜 **项目使用许可。** RevGame 依本许可发布的原创内容仅供非商业学习。🖊️ 商用须事先获得相关权利人的书面授权。✍️ 二次创作须注明原作者 **Yokino337088** 和原仓库地址，并保留所用内容已有的署名。 [查看完整许可](LICENSE)

<a name="why-revgame"></a>

## 🧭 为什么要做 RevGame？

🎯 **RevGame 用一款真正可玩的游戏，验证 Revolution 能不能支撑从做功能到交付游戏的完整流程。** 玩家从大厅选关，进棋盘、看剧情、打 Boss、结算，再退回大厅。🧰 这条路上，界面得等资源到齐，战斗要按规则推进，退出后旧回调和特效要收掉。到了 Android 或浏览器上，还要用那个平台的实际游戏包复查。📚 开发者可以顺着同一条路找到源码、测试计划、实测记录和云端构建结果。 [立项与工程导读](https://github.com/Yokino337088/RevGame/wiki/%E7%AB%8B%E9%A1%B9) · [Revolution 框架](https://github.com/Yokino337088/Revolution)

🛠️ **游戏里遇到的问题，也会回到框架里解决。** 做 RevGame 时，接界面、查编译和反复进游戏验收的实际需求，推动了 RevCLI 和 RevMCP 的开发。🔎 遇到框架层的问题，就在游戏里复现，回 Revolution 修，再同步到游戏里验一遍。例如剧情粉屏最后追到了框架选错平台资源包。🧪 后来做同类功能的人，也能从这些案例里找到源码入口和复测办法。 [RevGame 工程实践索引](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-framework/references/revgame-practice-map.md)

### 🛠️ 能帮游戏开发者解决的六个痛点

1. 🧱 **功能做多了，按钮、业务规则和存档容易写成一团。** 在大厅把 BGM 调到 60%，进战斗再打开设置，滑杆仍该显示 60%。🎚️ RevGame 的面板负责接滑杆和显示数字，音量服务负责持有和保存实际音量。照这个分工做商店或结算页，美术换布局时可以专心验画面，程序改规则时也知道该从哪里改起。 [界面和业务各管什么](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8403-%E7%95%8C%E9%9D%A2%E5%92%8C%E4%B8%9A%E5%8A%A1%E5%90%84%E7%AE%A1%E4%BB%80%E4%B9%88)
2. 🚪 **一退出副本，旧请求、计时器或特效还在工作。** RevGame 用 `GameFlow` 管当前阶段，用 `RevScope` 管这段玩法拥有的工作和资源。🧪 真实资源包验收计划会检查旧请求归零、迟到回调被拦住、失败交接拿到的资源被归还，以及大厅共用的预加载资源还可用。退场也就有了明确的验收条件。 [真实资源包验收计划](tools/automation/first-chapter-delivery.json)
3. 🤖 **AI 说功能做完了，接手的人还得从头查怎么验。** RevGame 把检查分成几步。🧭 先按项目规则找到入口，用 RevCLI 把场景、预制体或组件接进 Unity，再核对编译结果。✅ 然后用 RevMCP 查当前游戏开放的测试动作，进游戏执行，核对实际页面和业务状态，最后回到大厅。下一位开发者可以沿同一份计划复跑。 [怎样把新功能接成可验收的流程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-07-%E6%80%8E%E6%A0%B7%E6%8A%8A%E6%96%B0%E5%8A%9F%E8%83%BD%E6%8E%A5%E6%88%90%E5%8F%AF%E9%AA%8C%E6%94%B6%E7%9A%84%E6%B5%81%E7%A8%8B)
4. 🎨 **编辑器看着正常，换资源包就出现粉屏。** RevGame 有一次剧情粉屏，是因为 Windows 上的 Unity 编辑器在构建目标留在 Android 时读到了 Android 资源包。🔧 修正框架的选包逻辑后，团队用真实 PC 资源包重新启动，核对剧情画面、绘制材质和纹理。类似问题可以先查**运行时到底读了哪个平台的哪份资源**。 [资源迭代与粉屏案例](.codex/skills/revgame-development/references/unity-and-assets.md)
5. ♟️ **压力测试跑得顺，玩家正常打却还是卡。** 满盘 81 棋适合测高密度战斗，正常局还有选牌、落子、换回合和 Boss 施法。🔎 RevGame 先走真实手牌找到慢的回合，再固定现场用背景开关追到绘制成本。 [看性能优化实战](#performance-practice) · [安卓普通局实测与定位](https://github.com/Yokino337088/RevGame/wiki/81%E6%A3%8B%E6%B5%8B%E5%BE%97%E9%A1%BA%E6%97%B6%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%B1%80%E4%B8%BA%E4%BB%80%E4%B9%88%E8%BF%98%E4%BC%9A%E5%8D%A1)
6. 📦 **包只能在某个人的电脑上打，测出问题也说不清是哪一版。** RevGame 给 Windows、Android、WebGL 分别准备了 GitHub Actions 的测试包和正式包入口。☁️ 云端按选定的 Git 提交取代码和目标资源，启动 Unity，再打开成品逐项检查。WebGL 的两种包就核对了网页入口、浏览器执行的代码和同一提交的 **241 个资源文件**。🔎 团队可以从构建记录追到具体提交和交付包。 [云端构建与验包教程](https://github.com/Yokino337088/RevGame/wiki/GitHub%E4%BA%91%E7%AB%AF%E6%80%8E%E6%A0%B7%E6%8A%8ARevGame%E6%89%93%E6%88%90%E6%B8%B8%E6%88%8F%E5%8C%85)

## 🗣️ 作者原话

#### 我并不是为了做游戏而做游戏，而是为了验证Revolution框架的可行性才做了RevGame这一个项目，因为只做框架的话很容易就变成纸上谈兵，搞出来一些用不到的功能，所以需要从零开始使用Revolution框架来做一个全栈的游戏项目，使用真实的业务场景来验证框架的可行性，并且在开发的过程当中及时发现框架的问题，然后进行修复。所以这也是一个发现问题、解决问题、总结经验、再把这些经验投入到RevGame的实践当中，然后再次发现问题的一个闭环。

#### 为什么要做围棋大作战呢，其实这个项目源于一年前我做的《围棋史莱姆》这个项目，我觉得之前的项目写的太拉跨了，完全没有任何架构规范，史山代码、单例乱飞，结构混乱，测试困难，跨平台适配麻烦，这些都是在当时困扰我的痛点，所以我决定在《围棋史莱姆》的基础玩法上来进行迭代优化，加入更多的玩法，也方便使用Revolution框架的编程范式来彻底解决这些痛点，并且把RevGame的实践经验和踩坑记录下来，防止后续再遇到同样的问题。并且2D游戏也比较适合快速地开发迭代，对于小团队来说成本较低，所以就选了2D游戏，但是麻雀虽小，五脏俱全，RevGame这个项目已经涵盖了客户端、服务端、技术美术、AI自动化测试，AI自动化工作流等等全栈的技术，所以堪称是一个教科书级别的项目，它不只是一个简单的游戏项目，更是向广大的游戏开发者们展示应该如何利用AI来进行规范化的快速开发。

---

## 赞助作者

感谢各位同志的支持

如果你愿意支持 RevGame 的开发，欢迎使用微信扫描下方二维码，自愿赞助。

<img src="docs/images/wechat-sponsor.png" alt="赞助作者的微信收款码" width="350">

## 🎮 可以玩什么

| 玩法 | 入口与内容 |
| --- | --- |
| ♟️ **六章远征** | 从序章和教学进入 9 × 9 棋盘，布置不同棋子，经历自动交火、助阵、Boss、结算和奖励。 [远征玩法](RevGame_Client/策划案/玩法拓展策划案.html) |
| 👾 **无尽模式** | 面对持续敌潮，在选址、守点与升级之间作取舍。大量敌人的移动、显示和回收也用来验证框架在长时间压力下的表现。 [无尽模式策划案](RevGame_Client/策划案/无尽模式策划案_棋阵幸存者_2026-11-01.html) |
| 🤝 **九路围棋与决斗** | 本地人机用九路围棋规则推进，对局可以进入选角和原生决斗。🌐 仓库内的联机实现包含棋力匹配、房间分配、断线恢复和服务端确认决斗帧，部署依赖对应服务器。 [对战玩法](RevGame_Client/策划案/九路围棋PvP策划案_2026-10-26.html) · [WebGL 人机与决斗验证](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%84%E5%BB%BA-WebGL%E5%8E%9F%E7%94%9F%E6%8F%92%E4%BB%B6%E4%B8%8EPInvoke) · [联机部署与压测](RevGame_Server/RevGame.Server/Config/README.md) |

<a name="player-download"></a>

## 📥 安卓和 Windows 该下载哪个包？

打开 [RevGame 发布页](https://github.com/Yokino337088/RevGame/releases)，展开对应版本的 **Assets（下载附件）**。普通玩家选文件名带 `release` 的正式包。`test` 是带自动化调试入口的测试包，使用单独的更新渠道。只想先体验一下，也可以[直接在浏览器里玩](https://yokino337088.github.io/RevGame/)，网页版无需安装下面的客户端。

| 你想怎么玩 | Full 完整包 | Lite 精简包 |
|---|---|---|
| 适合谁 | 网络不稳定、准备出门，或想一次装齐所有玩法 | 想先试试、节省首次下载量或只玩部分玩法 |
| 第一次安装 | 已包含全部游戏资源，安装文件较大 | 已包含启动、大厅、第一章和必要的公共资源 |
| 后续章节与其他玩法 | 本地资源已备好，可以直接进入已解锁的内容 | 按需下载，装好后可重复使用 |
| 有新版本时 | 只补本机缺少的变化文件 | 更新核心内容与已装玩法，未装的玩法以后再下 |

**不知道选哪个？** 如果你经常连不上 GitHub，建议趁网络好时下载 **Full**。如果你只想先玩第一章，**Lite** 就够了。两种包使用同一套玩法规则，下载资源不会跳过剧情进度或解锁条件。在线匹配等联网功能仍需网络。

| 设备 | 完整包文件名 | 精简包文件名 | 怎么打开 |
|---|---|---|---|
| 安卓 | `RevGame-android-release-Full.apk` | `RevGame-android-release-Lite.apk` | 下载安装对应的 APK，首次打开时等待本地资源准备完成 |
| Windows | `RevGame-windows-release-Full.zip` | `RevGame-windows-release-Lite.zip` | 将整个 ZIP 解压到可写目录，保留同目录下的文件和文件夹，运行 `RevGame.exe` |

### 🧩 Lite 怎样补齐想玩的内容？

在大厅打开 **设置 → 资源与更新**。想玩无尽模式、围棋与决斗、鸦鸦回忆、小屋剧情或查看项目开源内容，就去 **玩法资源**。准备继续远征，就去 **远征章节** 下载第二章到第六章中需要的章节。也可以在进入对应玩法时按提示准备资源。

例如，明天要在路上玩第二章，今晚连上 Wi-Fi，先把第二章下载好即可。想一次备齐所有玩法，点 **全部下载**。多个玩法共用的文件会复用。**“全部下载”补齐当前版本的内容，“检查更新”才会查询有没有新版。**

<a name="player-update"></a>

## 🔄 怎样在游戏里更新资源和玩法规则？

**RevPatch 是 Revolution 自研的轻量级代码热更新框架。** 对玩家来说，更新一张大厅背景、替换第一章音乐，或调整无尽模式新局的起手牌顺序，都可以通过同一个入口完成。只要改动与已安装的客户端兼容，就不用重新下载整个 APK 或 Windows 压缩包。

> **旧版玩家先看这里。** 正式加载画面、大厅、第一章、公共 UI 图集等核心资源的在线更新需要支持 **V2** 的基础客户端。[这批早期 Full 和 Lite 安装包](https://github.com/Yokino337088/RevGame/releases/tag/revgame-bundle-52133006795)使用旧版更新机制。请在[发布页](https://github.com/Yokino337088/RevGame/releases)查看版本说明，选择已支持 V2 的客户端。仅凭 Full 或 Lite 字样无法判断更新能力。旧版不能通过游戏内补丁自行升级为 V2。

### 🖱️ 在空闲大厅完成四步

1. **打开版本页**。进入 **设置 → 资源与更新 → 版本更新**。打开页面只展示本机信息，想继续玩可以直接关闭。
2. **点击“检查更新”**。这时才联网查询。发现新版后，点 **更新明细**，查看游戏逻辑、核心资源和已装玩法各需要下载多少。网络不好可以取消，稍后再试。
3. **点击“立即更新”并确认**。下载时可以取消，保留的有效文件和断点可供后续复用。下载期间仍使用当前版本。
4. **退出并重新打开游戏**。看到“更新就绪，请退出并重新打开游戏”后，完整退出再启动。等大厅可以操作，再到 **更新记录** 查看结果。下载完成后、重启前改变主意，可以点 **取消待更新**。

📦 **增量更新能省多少流量？** 假设这次只换了大厅图集和第四章音乐。Full 会补齐这两部分中缺少的新文件。你的 Lite 如果还没装第四章，这次只需更新大厅图集，等以后下载第四章时再取配套音乐。图片可能和其他按钮打在同一个资源包里，实际下载量以页面显示为准。

🃏 **代码更新什么时候看得见？** 如果这次调整的是无尽模式的起手牌，重启后要去选阵预览或开一局新游戏。继续旧存档不会重新发牌。新增底层功能或遇到不兼容的版本时，仍需按提示到发布页安装新客户端。

### 🛟 下载中断、图片缺失或想恢复旧版怎么办？

| 遇到的情况 | 可以这样处理 |
|---|---|
| 连不上 GitHub，检查或下载失败 | 取消并继续玩已安装的内容，网络恢复后重新检查。检查失败时还无法判断有没有新版 |
| 更新提示为 0 B | 所需文件可能都已缓存，仍需按提示确认和重启，才能切换到目标版本 |
| 已装内容缺图或资源损坏 | 在 **版本更新 → 资源维护** 点 **检查修复**。先在本机核对，再看 **修复明细**，点 **确认修复** 才下载缺损的更新文件 |
| 想腾出空间 | **清理历史** 用于回收无需保留的旧缓存。Lite 还可以点 **清理可选**，以后再进入相关玩法可能需要重新下载 |
| 新版体验有问题 | 有上一稳定版时选 **回退版本**，也可以选 **恢复内置**，按提示重启。恢复内置会保留玩家存档 |
| 更新后连大厅也打不开 | 试用未确认就中断，下次启动会尝试恢复稳定版。如果出现独立启动救援界面，点 **恢复内置版本**，退出后重新打开游戏 |

📖 [图解手动更新与资源维护](https://github.com/Yokino337088/RevGame/wiki/增量热更新V2-手动更新与资源维护) · [为什么检查成功后下载仍可能失败](https://github.com/Yokino337088/RevGame/wiki/增量热更新V2-Cloudflare是什么与一次真实下载) · [RevPatch 增量热更新完整教程](https://github.com/Yokino337088/RevGame/wiki/增量热更新)

<a name="revpatch-choice"></a>

## 🧭 同样能热更新 C#，我为什么为 RevGame 自研 RevPatch，没接入 HybridCLR？

我在电脑上改完无尽模式的起手牌规则，最想做的就是拿起手机，看看选阵页和新开一局拿到的三张牌是否一致。过去，哪怕只改一个判断，也要重新构建 APK、安装、进入游戏。要是体验不对，改完还得再来一遍。

**我想缩短这段试错时间，也想控制为了几条规则需要长期维护多少东西。** RevGame 已经能按需下载资源，Revolution 也有现成的资源加载系统。我不想再为这几处判断引入一套第三方代码热更运行时，围绕它调整程序集划分、构建和裁剪流程，再跟进 Unity 升级时的版本适配。于是我在 Revolution 里做了 RevPatch，让小幅规则改动也能和资源一起发布、验证和回退。

### 🃏 用一手牌看清两种做法

假设只想让「炎环」阵容先拿盾牌。游戏原本就知道该发哪三张牌，也认识这三张牌的六种排列。**留给补丁的问题只有一个，给定阵容，这次选哪种顺序？**

| 需要作的决定 | RevGame 现在用的 RevPatch | 如果采用 HybridCLR 社区版的常规方案 |
|---|---|---|
| 第一次出包前准备什么 | 给排列规则登记固定入口，保留原生实现和受限执行器 | 接入扩展后的 IL2CPP 运行时，划分随包编译的主程序和可更新的业务模块 |
| 这次改动怎样到手机上 | 把变化的方法编译成 `.rvp` 指令文件，已有入口读取新答案 | 重新编译包含这条规则的热更新程序集（DLL），由客户端加载新模块 |
| 下次需求扩大怎么办 | 可以继续改已登记的判断。增加入口或组件类型需要更新基础包 | 在基础包能力和依赖允许时，可以在热更新模块里增加业务类、页面交互和活动流程 |

在 [RevGame 的实际发牌代码](RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Services/Endless/EndlessService.cs#L141-L155)里，规则返回 `2`，宿主就把盾牌放第一张、主牌放第二张。返回 `9` 这样的无效编号，游戏会沿用默认顺序。选阵预览和新局共用这个入口，续局仍读存档。验收时还得切到「弩雨」看一眼，因为只看炎环，连“所有阵容都把盾牌排第一”的错误也能通过。

### ⚖️ 这套轻量方案省了什么，又要自己承担什么？

RevGame 只开放[五项低频业务判断](tools/RevPolicy/revpatch_allowlist.json)，包括选关推荐、章末劣势判断、眼位石候选筛选、起手牌排列和章前对白筛选。构建工具提前把支持的 C# 翻译成有限指令，手机上的规则只接收数值或布尔值，算完交回一个结果。发牌、奖励发放、写存档都由原生游戏负责，**逐帧战斗、渲染和其他性能敏感代码一律不进补丁**。

代价是我得自己维护规则编译器、验证器、执行器和旧版本兼容测试。如果需求只是在三个阵容间填三个固定数字，已有配置表能表达就直接用表。如果以后要每周上线一套带新按钮、倒计时和独立交互的选牌活动，我会优先重新评估 HybridCLR。那时复用成熟的程序集热更能力，可能比不断扩充自研规则语言更划算。

- 🎮 [RevGame 选型课 · RevPatch 和 HybridCLR 怎样选](https://github.com/Yokino337088/RevGame/wiki/增量热更新选型-RevPatch和HybridCLR怎样选)　拿起手牌和新活动两份需求，判断自己的项目值得维护哪套方案。
- 🔬 [Revolution 原理课 · RevPatch 与 HybridCLR 怎样执行同一段 C#](https://github.com/Yokino337088/Revolution/wiki/增量热更新选型-RevPatch与HybridCLR怎样执行同一段CSharp)　对照编译产物和运行时源码，跟着同一个条件判断走完两条执行路径。

<a name="ai-automation"></a>

## 🧩 RevGame 怎样验证 Revolution

🃏 假设要调整远征第一章的准备回合。📋 数据要从策划表里读，玩家要从大厅进战场，手牌出现后能落棋，返回后还能重新进入。🧪 RevGame 用同一套公开入口把这件事从修改走到验收。**每一步都要知道改哪一层、用哪个工具、看见什么才算过。** [AI 自动化工作流总论](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81%E6%80%BB%E8%AE%BA)

```mermaid
flowchart TD
    Need["需求与可验收的结果"] --> Design["按仓库规范选框架入口<br/>确定界面、规则与资源的归属"]
    Design --> Edit["RevCLI 在目标 Unity 工程编辑、导表、编译"]
    Edit --> Play["RevMCP 连接 Play 中的游戏<br/>RevGM 准备测试局，输入工具执行玩家操作"]
    Play --> Verify["断言真实状态，返回大厅并核对清理"]
    Verify --> CI["提交后由 GitHub Actions 检查<br/>按需回写资源、手动构建并验包"]
```

### 1. 先让 AI 按同一套架构写代码

🏗️ Revolution 为 Unity 提供一套已经接好常用能力的运行时代码架构。界面、场景、资源、事件、异步和对象复用都有公开入口。🔧 新功能先复用这些入口，再填项目自己的规则。♟️ 拿第一章来说，选关按钮提交进入请求，`GameFlow` 管从大厅到战场再返回的流程，`BattleService` 管落棋、伤害和胜负，界面通过 `RevUI` 打开并显示结果。✅ **谁能改变业务状态，在源码里有明确的负责人。** [界面和业务各管什么](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8403-%E7%95%8C%E9%9D%A2%E5%92%8C%E4%B8%9A%E5%8A%A1%E5%90%84%E7%AE%A1%E4%BB%80%E4%B9%88)

- 🚪 **跨场景有统一的收尾方式。** `RevScope` 是一段玩法的工作范围。🧹 战斗的监听、任务和资源按归属登记，退出时一起收尾。⏳ `RevTask` 负责跨帧等待，流程可以等资源和界面具备条件再交给玩家。✅ 第一章的退场验收会核对回大厅、旧域关闭和相关资源引用释放。 [新功能怎样接成可验收的流程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-07-%E6%80%8E%E6%A0%B7%E6%8A%8A%E6%96%B0%E5%8A%9F%E8%83%BD%E6%8E%A5%E6%88%90%E5%8F%AF%E9%AA%8C%E6%94%B6%E7%9A%84%E6%B5%81%E7%A8%8B)
- 📦 **资源和棋子走现成入口。** `RevResManager` 按稳定的逻辑名找资源，平台和包的实际位置由映射处理。♻️ `RevPool` 负责借还可复用的棋子和特效对象。换一章时，游戏规则仍由同一个业务入口提交，界面与特效按各自职责展示。 [资源迭代与真实 AB 验收](.codex/skills/revgame-development/references/unity-and-assets.md)
- 📝 **把约定写进仓库的检查。** `AGENTS.md` 规定目录、框架门面和验收要求。📚 Skill（给 AI 用的专题操作指南）指到真实源码和命令。🤖 Codex 插件提供对应技能和工具，启用的会话钩子会在开工时给出项目入口。`RevPolicy`（项目代码与资产检查器）检查规则能识别的脚本位置、资源调用、`.meta` 和变更，提交钩子查暂存内容，GitHub Actions 按工作流再查一次。 [AI 怎样按项目规矩写代码](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-01-%E6%80%8E%E6%A0%B7%E8%AE%A9-AI-%E6%8C%89%E9%A1%B9%E7%9B%AE%E8%A7%84%E7%9F%A9%E5%86%99%E4%BB%A3%E7%A0%81) · [项目约定](AGENTS.md)

🎯 这样，接到“让第一章多一张手牌”的需求时，AI 有可查的配置、准备回合和显示入口。代码该写在哪一层由项目定，手牌数正确与否由运行时断言来验。🧩 项目里 `Assets/Revolution` 是已导入的框架版本。🔧 通用能力需要调整时，在 Revolution 源仓库修复并验证，再按项目流程同步回来。🛠️ 这样的分工也可用于其他 Unity 游戏，玩法规则仍由各项目负责。 [Revolution 框架](https://github.com/Yokino337088/Revolution) · [RevGame 工程实践索引](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-framework/references/revgame-practice-map.md)

### 2. RevCLI 让 AI 操作真正的 Unity 编辑器

🛠️ **RevCLI 是在终端向目标 Unity 编辑器发指令的工具。** 开发者可以让 AI 查询当前场景、检查预制体（可在多个场景复用的对象模板）、设置组件属性、绑定资源、刷新和编译。🎮 RevGame 在原有工程里用 `--mode live` 操作。🖱️ 比如调整大厅按钮时，AI 可以先读实际的对象路径和组件，再提交修改，随后读回属性和保存结果。🔎 脚本有改动时，依次刷新、等待导入、主动重编、等待，再核对这次编译的请求 ID 和错误。 [怎样让 AI 操作 Unity 编辑器](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-02-%E6%80%8E%E6%A0%B7%E8%AE%A9-AI-%E6%93%8D%E4%BD%9C-Unity-%E7%BC%96%E8%BE%91%E5%99%A8) · [RevCLI 命令说明](RevGame_Client/UnityProject/Revolution.RevCLI/README.md)

| 常见工作 | RevCLI 可以代办什么 | 做完看哪里 |
| --- | --- | --- |
| 🧱 编辑场景、预制体和组件 | 查现有对象和组件，改配置、接引用、保存和检查 | 读回项目里的实际对象、组件字段、保存结果和编译回执。 |
| 📋 策划改了 Excel | 用 `excel check`、`excel preview` 和 `excel plan` 检查源工作簿、输出目录、字段与新增或移除项，确认后用 `excel export` 导出类型和游戏数据，只改数值时可用 `excel export --data-only` | 看导表回执和生成差异，再用真实配置装配与玩法结果核对。 |
| 📦 调整图集或 AB | 查资源归属与依赖。框架提供同平台的 `ab build-incremental`、`ab check-map`、`ab publish-incremental`，用于构建、核对映射和同步资源产物 | 看目标平台、映射、依赖和构建清单，再让游戏用目标平台的包冷启动。 |

📦 **AB 是 AssetBundle，把图、声音、配置等资源按目标平台装起来给游戏读取。** RevCLI 提供导表和 AB 工具。☁️ RevGame 的日常资源交付在原工程验收源文件，推送源码、资源和配套 `.meta` 后，由 GitHub Actions 校验并按需构建三端 AB，再把发布映射、清单与配套文件回写。🧪 要验真实 AB 时，用回写的那一版资源复测。🎮 独立游戏包由用户在 Actions 的对应入口手动启动。 [导表、AB 与构建教程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-04-%E6%80%8E%E6%A0%B7%E8%87%AA%E5%8A%A8%E5%AF%BC%E8%A1%A8%E6%89%93%E5%8C%85%E5%92%8C%E6%9E%84%E5%BB%BA) · [RevGame 的 AB 回写约定](AGENTS.md#最高交付规范)

### 3. RevMCP 和 RevGM 让 AI 进游戏验收

🎮 **RevMCP 是 AI 发现和调用当前游戏能力的接口，RevGM 是游戏注册开发调试命令的入口。** 例如「无尽/进入测试局」用现有游戏流程准备固定种子的隔离局，`endless.state` 可以读是否进局、切换是否结束、是否使用隔离数据。🤝 开发者通过 GM 面板，AI 通过 RevMCP，都能调用同名命令。🧪 新功能需要测试接口时，先找能复用的真实业务入口，再登记测试动作和可查的结果。 [怎样用 RevMCP 和 RevGM 测游戏](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-06-%E6%80%8E%E6%A0%B7%E8%AE%A9-Agent-%E7%94%A8-RevMCP-%E5%92%8C-RevGM-%E6%B5%8B%E6%B8%B8%E6%88%8F) · [RevMCP 命令与计划](RevGame_Client/UnityProject/Revolution.RevMCP/README.md)

1. 🔌 **连到这一局。** 用 `rev_bind` 指定工程绝对路径，用 RevCLI 进入 Play（在 Unity 编辑器里运行游戏），再用 `rev_discover` 找当前游戏实际开放的命令、输入和查询。📦 独立测试包使用其运行时桥连接实际实例。重编译或换实例后重新发现能力。
2. 🎮 **准备现场，执行玩家动作。** 需要固定章节或存档时，先用对应的 RevGM 入口准备隔离局。🖱️ 验按钮时，通过 `ui.dump` 找当时的控件，再用 `ui.click` 走 Unity 的界面事件。♟️ 测试落棋时沿项目的指针输入和棋盘交互入口推进。准备测试局和验证玩家操作各自都有回执。 [实际指针输入实现](RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Automation/Input/GamePointerInput.cs)
3. 🔍 **每一步按实测判定。** 例如进第一章后，要查场景稳定、棋盘就绪、手牌和准备界面出现。♟️ 点一张牌并落子后，要查实际占格和手牌数。`rev_call` 适合查一个动作，`rev_run` 可以把步骤串起来，用 `until` 轮询只读状态直到就绪，再用 `expect` 检查字段。⏱️ 已接单和已就绪是两个有各自证据的时刻。 [怎样让回归测试真的会判卷](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-05-%E6%80%8E%E6%A0%B7%E8%AE%A9%E5%9B%9E%E5%BD%92%E6%B5%8B%E8%AF%95%E7%9C%9F%E7%9A%84%E4%BC%9A%E5%88%A4%E5%8D%B7)
4. 🧹 **退出后再核对一次。** 在计划的 `finally` 里恢复大厅和本次测试设置，检查实际场景和资源归属。🔁 失败也跑收尾，下一轮才能从干净的现场复测。📋 第一章已有计划可参考真实 AB 下的首屏、场景往返、域退出与存档恢复。 [第一章交付计划](tools/automation/first-chapter-delivery.json) · [验收和清理细则](.codex/skills/revgame-development/references/project-acceptance.md)

💬 想第一次让 AI 跑一条完整路线，可以把这句话交给它。

> 在 RevGame 原 Unity 工程的隔离 Play 局里，从大厅走玩家入口到第一章。等棋盘和手牌出现，使用真实输入落一张合法手牌，核对目标格和剩余手牌数量。最后返回大厅并验证清理。请记录运行的真实入口、实际回执，以及第一处失败发生在哪一步。

<a name="performance-practice"></a>
<a name="性能优化不能够陷入教条主义的陷阱"></a>

## 📊 性能优化不能够陷入教条主义的陷阱

🗣️ **作者原话**

> 几乎所有的课程都在教你如何从CPU、GPU、内存这三个方面来优化游戏的性能，但是这些都是脱离实践的，很容易就让自己陷入教条主义的陷阱，而很多时候往往一个游戏已经把CPU、GPU、内存这三方面优化到了极致，但是游戏在进行高频战斗的时候还是可能会有掉帧、卡顿的现象，这就是没有来具体情况具体分析，没有把自己游戏的性能瓶颈到底在哪里给找出来，没有根据自己游戏的特点来进行针对性的性能优化，没有分平台、操作系统、不同的机型来做对应的定制优化和适配，那RevGame的意义就在于打破了这些教条主义的限制，用一次次实践和大量的性能测试数据来找出了这个影响这个游戏性能的真凶到底是谁，并且做出针对性的优化，是真正的用实践来检验真理

📖 毛泽东在《反对本本主义》开篇写道 **“没有调查，没有发言权”**。🎮 落到游戏里，调查就从一句能复现的话开始，比如「这台安卓机上，第四章换到 Boss 回合后画面隔几秒顿一下」。先沿玩家的操作找到那一下，再问当时游戏在做什么。 [《反对本本主义》原文](https://ece.shu.edu.cn/__local/1/0E/36/F9642F8EB8962DCDA7E376EFD86_CE22F3AB_36F58.pdf#page=1)

⚙️ CPU、GPU、内存这三类知识能帮我们选工具。CPU 算规则、准备要画的东西，GPU 负责画图，内存放着正在用或留着以后用的数据。🔎 一场战斗从落子、选目标、结算到画面反馈，中间还可能等首个特效准备好，或等系统和浏览器给下一次更新机会。**先找到哪一步在玩家觉得卡的时候耽搁，再挑对应的办法。** [通用性能优化](https://github.com/Yokino337088/RevGame/wiki/%E9%80%9A%E7%94%A8%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96) · [慢帧与反馈排查](https://github.com/Yokino337088/RevGame/wiki/%E6%88%98%E6%96%9709-%E6%80%8E%E6%A0%B7%E6%9F%A5%E6%85%A2%E5%B8%A7%E5%92%8C%E8%BF%9F%E5%88%B0%E5%8F%8D%E9%A6%88)

⏱️ **平均 FPS 量一秒出了多少张画面，帧间隔量玩家等多久才看到下一张。** 60 FPS 对应每张约 16.7 毫秒，偶尔多等几倍，手上就能感觉到。📊 把帧间隔从短到长排，P95 表示约 95% 的帧间隔在这个时间以内，P99 再往最慢的一头看。🎯 再记超过门槛的次数，以及从点击或命中到反馈的时间，才知道玩家是在等画面，还是在等那一下回应。 [性能压测导论](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96%E5%AF%BC%E8%AE%BA)

### 📱 安卓｜满盘挺顺，为什么正常打一局还会卡

♟️ **满盘 81 棋适合压密集交火，普通局要从真正的手牌和落子开始测。** 第一回合空格多，近战棋子反而可能试更多走法。🎮 RevGame 在同一台手机上走过六章，真选牌、真落子，沿着留下来的棋子打到 Boss，采了 **60 个有效窗口、24,096 帧**。📊 各章只在记录窗口之外用测试指令辅助推进。第四章 Boss 回合平均有 **48.43 FPS**，整帧 **P95 仍是 35.33 ms**，平均帧率达标时，也要数一数出现了多少个慢帧。 [安卓普通局的调查过程](https://github.com/Yokino337088/RevGame/wiki/81%E6%A3%8B%E6%B5%8B%E5%BE%97%E9%A1%BA%E6%97%B6%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%B1%80%E4%B8%BA%E4%BB%80%E4%B9%88%E8%BF%98%E4%BC%9A%E5%8D%A1) · [六章的回合数据](https://github.com/Yokino337088/RevGame/wiki/%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%AF%B9%E5%B1%80%E6%80%8E%E6%A0%B7%E5%87%8F%E5%B0%91%E6%85%A2%E5%B8%A7)

🧪 定位时另开固定 81 棋诊断，保持棋数不变、世界画面短边 648 像素，在约 30 FPS 的诊断条件下做 **开背景 → 停绘背景 → 恢复背景**。📊 第四章这三段 **GPU 耗时 P95 为 32.50 → 13.27 → 30.80 ms**。🔎 停绘时成本下去，开回去又上来，说明**这台手机、这个画幅和这组负载下，背景绘制值得优先处理**。 [背景开关的对照表](https://github.com/Yokino337088/RevGame/wiki/81%E6%A3%8B%E6%B5%8B%E5%BE%97%E9%A1%BA%E6%97%B6%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%B1%80%E4%B8%BA%E4%BB%80%E4%B9%88%E8%BF%98%E4%BC%9A%E5%8D%A1)

🎨 实际改动先修世界画面怎样选择缩放档、什么时候恢复原画质，再把第四章常驻的泥流亮纹、泥涡和气泡从整张背景效果里挑出来处理。格线和 Boss 技能提示继续单独验画面，保住玩家做决策所需的信息。📲 换机型时再核对生效的绘制像素、图形接口和热机表现，因为同一个设置值在不同手机上可能落到不同的实际尺寸。 [安卓慢帧与画面优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-%E5%AE%89%E5%8D%93%E4%BC%98%E5%8C%96-%E6%85%A2%E5%B8%A7%E4%B8%8E%E7%94%BB%E9%9D%A2%E4%BC%98%E5%8C%96) · [低端机真机实测](https://github.com/Yokino337088/RevGame/wiki/%E6%A0%87%E5%87%86%E5%AE%89%E5%8D%93%E4%BD%8E%E7%AB%AF%E6%9C%BA%E6%80%A7%E8%83%BD%E6%B5%8B%E8%AF%95)

📏 RevGame 给目标低端安卓机的普通远征设了两道线。**平均至少 45 FPS，整帧 P95 严格低于 40 ms，优先争取低于 35 ms。** 两个数用同一段普通交火的数据判定。 [项目安卓验收标准](AGENTS.md#项目开发约定) · [安卓普通局判定记录](https://github.com/Yokino337088/RevGame/wiki/81%E6%A3%8B%E6%B5%8B%E5%BE%97%E9%A1%BA%E6%97%B6%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%B1%80%E4%B8%BA%E4%BB%80%E4%B9%88%E8%BF%98%E4%BC%9A%E5%8D%A1)

### 🖥️ Windows｜同样是 PC，核显和独显该做的活也不同

🔌 **先让游戏报告这一局用哪张显卡。** Windows 上有独显的机器也可能实际用核显，RevGame 据实际使用的显卡和资源支持情况选画法。👾 在符合条件的独显和大批敌潮下，无尽可以只在位置数据变化时交给显卡起点和终点，让显卡补出中间的走路画面，再用同样的进度画血条。核显或小批敌人走对应的原画法。 [Windows 怎样识别实际用的显卡](https://github.com/Yokino337088/RevGame/wiki/Windows%E6%80%8E%E6%A0%B7%E8%AF%86%E5%88%AB%E5%AE%9E%E9%99%85%E4%BD%BF%E7%94%A8%E7%9A%84%E6%A0%B8%E6%98%BE%E5%92%8C%E7%8B%AC%E6%98%BE)

🧪 RTX 4060 的同机 Windows 编辑器短测用了 **400 只开局敌人**，两种画法各跑两轮。📉 每秒上传的位置等绘图数据约从 **3.05 MB 降到 0.365 MB**，当次帧间隔 P95 从 **6.34 降到 5.45 ms**。📋 同时核对心核血量、击杀、剩余敌人和退场。🖥️ 核显或玩家独立游戏包要按自己的窗口、显卡、图形接口和同步设置重新验。 [四轮敌潮测试和代码](https://github.com/Yokino337088/RevGame/wiki/Windows%E6%80%8E%E6%A0%B7%E8%AF%86%E5%88%AB%E5%AE%9E%E9%99%85%E4%BD%BF%E7%94%A8%E7%9A%84%E6%A0%B8%E6%98%BE%E5%92%8C%E7%8B%AC%E6%98%BE) · [Windows 独立包怎么测](https://github.com/Yokino337088/RevGame/wiki/Windows%E6%AD%A3%E5%BC%8F%E6%B8%B8%E6%88%8F%E5%8C%85%E6%80%8E%E4%B9%88%E6%B5%8B)

### 🌐 网页｜平均快 60 帧，伤害数字为什么还会迟到

🖼️ 浏览器页面上显示的大小、网页缩放和实际拿来画图的像素要分开记。⏱️ 在网页里，两张画面隔得久，也要量游戏处理这一帧花了多久、浏览器隔了多久才给下一次机会。🎯 **飘字（打中后跳出的伤害数字）另算等待**，这次从首笔伤害进入队列量到游戏提交数字。 [网页画布像素怎么量](https://github.com/Yokino337088/RevGame/wiki/%E7%BD%91%E9%A1%B5%E6%80%8E%E6%A0%B7%E7%BB%99%E7%94%BB%E5%B8%83%E5%88%86%E9%85%8D%E5%83%8F%E7%B4%A0) · [网页游戏卡顿怎么量](https://github.com/Yokino337088/RevGame/wiki/%E7%BD%91%E9%A1%B5%E6%B8%B8%E6%88%8F%E5%8D%A1%E9%A1%BF%E6%80%8E%E4%B9%88%E9%87%8F)

🔬 在同一个 WebGL 包、第四章 81 棋、真实画布 1600 × 899、每轮两分钟的对照里，RevGame 保留积压时的提交额度，省掉同批飘字重复找位置和避让的工作。📈 启用复用的三轮平均为 **59.769～59.956 FPS**，可最慢的一条仍分别等了 **216.6、182.6、168.1 ms**。📊 最后一轮平均 **59.956 FPS**，仍有 **24 次**画面间隔超过 **25 ms**。三轮的快慢都保留在原始记录里。🎮 玩家手感就看出招多久得到反馈，再结合帧率、长帧次数和浏览器时间线解释。 [六轮飘字对照](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-WebGL%E7%AC%AC4%E7%AB%A081%E6%A3%8B%E9%A3%98%E5%AD%97%E9%95%BF%E5%B8%A7%E5%BD%92%E5%9B%A0) · [Web 端优化索引](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-web%E7%AB%AF%E4%BC%98%E5%8C%96)

### 🧠 远征和无尽｜高频工作少做一次，退场资源还得有人归还

♟️ **先查结果有没有人用。** 远征敌棋在感知阶段只问「有合法目标吗」，这一步直接查棋盘已经算出的可攻击格子，真正出手时才取按规则排列的完整候选。👾 无尽规则层本来就维护活跃敌人清单，显示层沿这份清单取快照，另外处理仍要收尾的出生表现。这样省的是高频名单复制和扫空槽的工作，仍要验证选敌顺序、出手、击杀和敌人离场。 [远征和无尽的核心代码及回归](https://github.com/Yokino337088/RevGame/wiki/%E8%BF%9C%E5%BE%81%E6%80%8E%E6%A0%B7%E5%B0%91%E6%8A%84%E7%9B%AE%E6%A0%87%E5%90%8D%E5%8D%95%EF%BC%8C%E6%97%A0%E5%B0%BD%E6%80%8E%E6%A0%B7%E5%B0%91%E6%89%AB%E7%A9%BA%E6%A7%BD)

🔎 **每帧分配、垃圾回收停顿和退场后留着的内存，要各测各的。** 🛠️ 在 Unity 的性能分析器里展开 `GC.Alloc`，能沿调用链找到这笔新内存是谁申请的。🧪 远征职业计数和对象池名单复制等热点在最终编辑器短窗读到 **0 B**，整个主线程游戏循环的 **90 帧**采样中，远征仍累计分配 **171.1 KiB**，无尽仍有 **40.9 KiB**。这次的零分配结论能精确说到热点和采样范围。🧭 首开 UI、敌人出生和长局还要各自验。 [远征与无尽的内存排查](https://github.com/Yokino337088/RevGame/wiki/%E8%BF%9C%E5%BE%81%E5%92%8C%E6%97%A0%E5%B0%BD%E7%9A%84%E5%86%85%E5%AD%98%E5%88%B0%E5%BA%95%E8%8A%B1%E5%9C%A8%E5%93%AA%E4%BA%86) · [怎样确认卡顿当时有没有回收](https://github.com/Yokino337088/RevGame/wiki/%E6%88%98%E6%96%97%E5%8D%A1%E4%BA%86%E4%B8%80%E4%B8%8B%EF%BC%8C%E6%80%8E%E4%B9%88%E5%88%A4%E6%96%AD%E6%98%AF%E4%B8%8D%E6%98%AF%E5%86%85%E5%AD%98%E5%9B%9E%E6%94%B6)

🚪 想知道打一局会不会多留一份内存，就用目标手机的实包多跑几次「大厅 → 战斗 → 大厅」，每次退场等同样久，再比进程占用和战斗资源的引用。📦 大厅与战斗共用的图集可以继续留着，战斗独用的纹理、特效池和监听要看它们是否真的随战斗归还。**这组证据回答玩家设备用了多少内存，以及退出后谁还占着。** [安卓退场内存的实测步骤](https://github.com/Yokino337088/RevGame/wiki/%E5%AE%89%E5%8D%93%E9%80%80%E5%9C%BA%E5%90%8E%E5%86%85%E5%AD%98%E6%80%8E%E4%B9%88%E6%9F%A5) · [图集的驻留成本](https://github.com/Yokino337088/RevGame/wiki/%E6%8A%8A%E5%B0%8F%E5%9B%BE%E6%8B%BC%E6%88%90%E5%9B%BE%E9%9B%86%EF%BC%8C%E4%B8%BA%E4%BB%80%E4%B9%88%E5%86%85%E5%AD%98%E5%8F%8D%E8%80%8C%E5%8F%98%E5%A4%A7%E4%BA%86)

### 🧭 新手遇到「有点卡」时，可以直接照着测

1. 🎮 **先写下能重走的操作。** 记设备、系统、游戏构建和章节，再写清按了哪个按钮、哪一招刚打出去、退场多久后仍占内存。🧪 普通局和满盘极限各有用途，第一次使用和热机长局也按现象分开测。
2. 📏 **给现场选计时起点和结果。** 画面顿一下就量帧间隔和主线程、GPU 对应时间，按下去没有回应就量输入或命中到反馈，打一局涨一截就看进场峰值和多轮退场存量。
3. 🧪 **固定条件，一次只动一个东西。** 同设备、同包、同画幅、同负载和同样的预热。🔁 能切回原样就做一组 A → B → A，记下结果是不是随开关一起变，也留下棋数变化、窗口失焦等无效样本的原因。
4. ✅ **改好再走原路，并复验效果与规则。** 先在复现设备上多跑几次，再用目标平台和机型的游戏包测实际帧时、反馈、资源收尾。👁️ 画面要能看清关键提示，落子、伤害和胜负也要对得上。

📖 毛泽东在《实践论》中写道 **“真理的标准只能是社会的实践。”** 🧪 在 RevGame，每条优化结论都应当能追到**哪台设备、哪次真实操作、动的哪一处、前后得到什么结果**。拿这个口径去读 Wiki，照着相同的现场复跑，就能判断哪种办法适合自己的游戏。 [《实践论》原文](https://www.marxists.org/chinese/maozedong/marxist.org-chinese-mao-193707.htm) · [RevGame 性能优化总目录](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96)

### 🌍 平台进展与性能证据

📊 下表可以查到各平台实际试跑的设备、游戏包和窗口。复测时对齐这些条件，再把新一轮的数字填进同一口径。 [性能压测导论](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96%E5%AF%BC%E8%AE%BA) · [CPU、GPU 与内存](https://github.com/Yokino337088/RevGame/wiki/%E9%80%9A%E7%94%A8%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96)

| 平台 | 当前有据可查的结果 |
| --- | --- |
| 🖥️ **Windows** | 有 Editor 诊断，以及 Mono 和 IL2CPP 独立包的实测。2026-10-31，Iris Xe、D3D11、1920 × 1080 窗口、默认 VSync=1，IL2CPP 版六章 81 棋每段热身 5 秒、实采至少 30 秒，平均 **59.86～59.93 FPS**，P95 **18.09～18.23 ms**。🗒️ 原记录同时保留了 48 棋变成 50 棋的失败样本。 [Windows 优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-Windows%E4%BC%98%E5%8C%96) |
| 📱 **安卓** | 已有 IL2CPP ARM64 的 APK（安卓安装包）构建、签名和验包记录。宽屏 **1.0.1 Release 为 70.93 MiB**，对应当时的资源版本。🧪 现有真机反馈来自旧版，最终包的热态帧率和多轮退场内存仍需在目标机复测。 [安卓优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-%E5%AE%89%E5%8D%93%E4%BC%98%E5%8C%96) |
| 🌐 **WebGL** | GitHub Pages 提供网页试玩。可按需要查面板首开、真实绘制尺寸、首次特效与飘字的对照。 [Web 端优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-web%E7%AB%AF%E4%BC%98%E5%8C%96) · [网页发布过程](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%84%E5%BB%BA-GitHubPages%E9%83%A8%E7%BD%B2WebGL) |

<a name="github-actions"></a>

## ☁️ GitHub Actions 能替团队做哪些事

☁️ GitHub Actions 会按仓库里的工作流文件，在服务器上运行指定的检查、构建和发布任务。📋 对团队最有用的是，**别人拿到一个提交编号，也能查到这一版用过哪些资源、过了哪些检查、生成了什么包。** 🛠️ 平时开发者可以先专注修规则、调手感和走真实玩法，重复的编译、回归、分平台构建、验包和上传由流水线执行。RevGame 的定义都在 [.github/workflows](.github/workflows/) 下。 [从提交检查到全平台发布](https://github.com/Yokino337088/RevGame/wiki/%E4%BB%8E%E6%8F%90%E4%BA%A4%E6%A3%80%E6%9F%A5%E5%88%B0%E5%85%A8%E5%B9%B3%E5%8F%B0%E5%8F%91%E5%B8%83)

| 实际入口 | 它在 RevGame 帮开发者做什么 |
| --- | --- |
| ✅ [规范检查与按需 Unity 编译](.github/workflows/revgame-policy.yml) | 主分支推送和 PR 共用一条工作流。按提交差异检查代码和资产、选择业务回归，编译输入变化时才启动 Unity 编译脚本并导入首场景。 [远征回归实战](https://github.com/Yokino337088/RevGame/wiki/%E8%BF%9C%E5%BE%81%E5%9B%9E%E5%BD%92%E5%AE%9E%E6%88%98-%E4%BB%8EGitHub-Actions%E7%BA%A2%E7%81%AF%E6%9F%A5%E5%88%B0%E8%A7%84%E5%88%99) |
| 📦 [三端 AB 自动补齐](.github/workflows/revgame-asset-bundles.yml) 和 [Windows 决斗 DLL 同步](.github/workflows/revgame-native-windows.yml) | 比较源输入和已有产物。资源包缺失、损坏或过期时，用同一源码提交生成 Windows、Android、WebGL 的包并合验回写。原生内核有变化时编译 Windows DLL，并做 Linux 回放指纹对照。团队可以从实际回写提交取成品，少跑几轮重复构建。 |
| 🔄 [Revolution 兼容性检查](.github/workflows/revgame-revolution-compatibility.yml) | 更新已导入的框架时，在干净工程里按 Unity 版本矩阵验证导入，及早发现包依赖和版本不兼容。 |
| 🧪 手动测试包 | 用选定的提交和目标平台 AB 构建 Player（可以独立启动的游戏）。[Windows 测试包](.github/workflows/revgame-gameci-test-windows.yml)、[Android 测试包](.github/workflows/revgame-gameci-test-android.yml)、[WebGL 测试包](.github/workflows/revgame-gameci-test-webgl.yml) 带自动化和帧时采样能力，方便拿到设备上复测。 |
| 🎮 手动正式包与验包 | [Windows 正式包](.github/workflows/revgame-gameci-personal-windows.yml)、[Android 正式包](.github/workflows/revgame-gameci-personal-android.yml) 和 WebGL 正式包先核对[同一提交的检查回执](.github/workflows/revgame-release-checks.yml)，复用 [GameCI 通用构建与验包](.github/workflows/revgame-gameci-personal-release.yml)。另有[独立的 Windows／Android IL2CPP 出包入口](.github/workflows/revgame-il2cpp-release.yml)。 [云端怎样打出游戏包](https://github.com/Yokino337088/RevGame/wiki/GitHub%E4%BA%91%E7%AB%AF%E6%80%8E%E6%A0%B7%E6%8A%8ARevGame%E6%89%93%E6%88%90%E6%B8%B8%E6%88%8F%E5%8C%85) |
| 🌐 [WebGL 首屏观察](.github/workflows/revgame-webgl-browser-smoke.yml) 和 [Pages 发布](.github/workflows/revgame-gameci-personal-webgl.yml) | 云端浏览器打开本次 WebGL 成品，观察 Loader、Wasm、资源加载和大厅首屏，留下截图与日志。正式网页发布还会整理静态文件、部署并回读公网结果。 [WebGL 怎样发布到 GitHub Pages](https://github.com/Yokino337088/RevGame/wiki/WebGL%E6%AD%A3%E5%BC%8F%E5%8C%85%E6%80%8E%E6%A0%B7%E8%87%AA%E5%8A%A8%E5%8F%91%E5%B8%83%E5%88%B0GitHubPages) |
| 🚀 [服务端出包](.github/workflows/revgame-server-publish.yml) 和 [全平台总出包](.github/workflows/revgame-bundle-release.yml) | 服务端复用[双平台构建与验收](.github/workflows/revgame-server-package.yml)，生成 Windows、Linux 自包含包，符合条件的服务端标签触发发布。全平台入口由用户手动启动，按同一提交并行构建三端正式包、三端测试包和双平台服务端包，核验通过后汇集到一个 Release。 [服务端出包到发布](https://github.com/Yokino337088/RevGame/wiki/%E6%9C%8D%E5%8A%A1%E7%AB%AF%E6%80%8E%E6%A0%B7%E4%BB%8E%E5%87%BA%E5%8C%85%E8%B5%B0%E5%88%B0%E6%AD%A3%E5%BC%8F%E5%8F%91%E5%B8%83) |

🧰 **值得把这些工作写进 Actions，是因为步骤和项目一起进入版本管理。** 新成员可以从仓库了解构建条件，定位失败时能看到哪一步失败、用的是哪一个提交。⚙️ 独立的平台任务可以并行，耗时的资源导入和 IL2CPP（把 C# 转成原生代码的构建后端）也可以按兼容条件复用缓存。✅ 发布前再核对该提交的检查结果与成品里的真实资源、签名和应用身份。🎯 这样开发者能把时间用在规则、手感和排查首个错误上，团队也有统一的复现与交付入口。 [用 GitHub Actions 做持续集成](https://docs.github.com/en/actions/get-started/understand-github-actions) · [完整工作流索引与排错](.codex/skills/revgame-development/references/github-actions.md)

<a name="technical-breadth"></a>

## 🧰 技术广度非常重要

🗣️ **作者原话**

> 在AI时代，只当螺丝钉是很危险的，所以技术广度和深度就显得非常的重要了，开发者掌握的技术越多，那能够做出的成果也就越多；开发者掌握的技术越深，那能够做出的产品也就越精致，而RevGame这个开源项目正是帮助各位同志提升技术广度和深度的最佳选择，这个项目涵盖了游戏开发当中所有一定会用到的技术栈，包括客户端、服务端、性能优化、帧同步、技术美术、AI自动化工作流、AI自动化测试、流水线自动构建等等，通过这个项目的学习，我相信各位同志一定能够有巨量的收获

### 🤖 为什么到了 AI 时代，广度和深度都更重要

🎮 AI 能帮你起草界面、整理数据、调用 Unity 编辑器，也能替你反复按同一套步骤测试。改代码变快之后，**开发者要更快说清楚玩家在哪一步遇到了问题、哪一层该改、改完看见什么才算过。** 🧪 这些条件说清楚，AI 才能从一次提交一路查到玩家实际运行的游戏。 [RevGame 的 AI 自动化工作流](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81%E6%80%BB%E8%AE%BA)

🧭 **广度让你追得完一件事。** 策划把关卡奖励改了，编辑器结算给的是新数字，安卓测试包里却还是旧数字。📦 这时可以请 AI 查三样东西。第一，Excel 导出的游戏数据是不是新值。第二，安卓 AB（游戏资源包）里装的是哪一份数据。第三，手机启动后读的是哪一版资源。🎯 找到在哪一步开始对不上，就能把改动派给具体的配置、打包或加载环节。 [从 Excel、导表一路查到运行结果](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-04-%E6%80%8E%E6%A0%B7%E8%87%AA%E5%8A%A8%E5%AF%BC%E8%A1%A8%E6%89%93%E5%8C%85%E5%92%8C%E6%9E%84%E5%BB%BA)

🔬 **深度让你判得准一件事。** 联机决斗中，服务器已经确认收到攻击输入，角色还可能处在硬直（受击后暂时不能出招的状态），要等条件满足再执行。📨 客户端需要纠正预测时，会从双方认可的状态重新计算接下来的动作。要是只看「输入已确认」就把排队的攻击清掉，重算之后这一招可能丢了。🧪 RevGame 分别记录已确认的输入和仍在等待的动作，并用待执行攻击、回滚重演、重复回包和重连续跑的用例来验。深挖到这一步，才能写出一条会抓到漏招的测试。 [输入已确认，为什么招式还会等待](https://github.com/Yokino337088/RevGame/wiki/%E5%B8%A7%E5%90%8C%E6%AD%A510-%E8%BE%93%E5%85%A5%E5%B7%B2%E7%A1%AE%E8%AE%A4%E4%B8%BA%E4%BB%80%E4%B9%88%E6%8B%9B%E5%BC%8F%E8%BF%98%E4%BC%9A%E7%AD%89%E5%BE%85)

🛠️ 把两种能力用在一起，可以从玩家看到的结果反查到负责的代码，再把关键规则写成 AI 能反复执行的测试。例如把「继续游戏能打开」拆成「主档可用时恢复到 120 分，主档损坏时回到有效备份的 80 分，棋子、手牌和随机状态也要对得上」。💾 这就是 RevGame 无尽坏档恢复里可以直接读到的一组用例，测试在独立临时目录里跑。 [无尽主存档坏了怎样继续](https://github.com/Yokino337088/RevGame/wiki/%E6%8A%80%E6%9C%AF%E5%AE%9E%E6%88%9806-%E6%97%A0%E5%B0%BD%E4%B8%BB%E5%AD%98%E6%A1%A3%E5%9D%8F%E4%BA%86%E6%80%8E%E6%A0%B7%E7%BB%A7%E7%BB%AD)

### 🗺️ RevGame 里有哪些技术可以顺着学

| 想学什么 | 在 RevGame 里能看到它解决什么问题 |
| --- | --- |
| 🧩 **Unity、C# 与客户端架构** | 从大厅、剧情到棋盘，`GameFlow` 组织场景交接，界面接输入和显示结果，战斗服务处理出手与结算。顺着一次进场，就能追到哪个对象负责流程、哪个对象持有数据。 [从启动到进入一局](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8402-%E4%BB%8E%E5%90%AF%E5%8A%A8%E5%88%B0%E8%BF%9B%E5%85%A5%E4%B8%80%E5%B1%80) |
| 🌐 **.NET、Fantasy 服务端与帧同步** | 服务端安排匹配和房间，校验消息及棋局。实时决斗沿编号的逻辑帧提交输入，客户端先做预测，拿到权威结果后按已确认的状态修正并重演。 [服务端入门](https://github.com/Yokino337088/RevGame/wiki/%E6%9C%8D%E5%8A%A1%E7%AB%AF%E6%80%BB%E8%AE%BA) · [帧同步入门](https://github.com/Yokino337088/RevGame/wiki/%E5%B8%A7%E5%90%8C%E6%AD%A5%E6%80%BB%E8%AE%BA) |
| ⚙️ **C# 调 C++ 与跨平台原生构建** | C# 按固定接口调用 `RevGameCore`。同一份 C++ 决斗源码编成 Windows DLL、Android 共享库，WebGL 版本在打包时链接进 WebAssembly（浏览器可以运行的编译结果）。 [同一个决斗内核怎样进三种包](https://github.com/Yokino337088/RevGame/wiki/%E8%B7%A8%E5%B9%B3%E5%8F%B006-%E5%90%8C%E4%B8%80%E4%B8%AA%E5%86%B3%E6%96%97%E5%86%85%E6%A0%B8%E6%80%8E%E6%A0%B7%E8%BF%9B%E4%B8%89%E7%A7%8D%E5%8C%85) |
| ♟️ **棋盘算法与九路人机** | 让电脑先在临时棋盘试合法落点，再看对手可能怎样回应，按规则和评分选一手。可以从里面学到候选排序、同分时的稳定顺序，以及怎样把试算留在临时盘里。 [人机怎样试几手再选点](https://github.com/Yokino337088/RevGame/wiki/%E6%A0%B8%E5%BF%83%E7%AE%97%E6%B3%95-%E4%BA%BA%E6%9C%BA%E6%80%8E%E6%A0%B7%E8%AF%95%E5%87%A0%E6%89%8B%E5%86%8D%E9%80%89%E7%82%B9) |
| 📋 **游戏数据与资源生产** | 策划写 Excel，导表生成 C# 类型和游戏数据。图片、图集等资产通过逻辑路径定位，再按目标平台收进资源包。调数值和换素材各自有可检查的产物。 [自动导表与打包](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-04-%E6%80%8E%E6%A0%B7%E8%87%AA%E5%8A%A8%E5%AF%BC%E8%A1%A8%E6%89%93%E5%8C%85%E5%92%8C%E6%9E%84%E5%BB%BA) · [资源怎样到玩家设备](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8408-%E8%B5%84%E6%BA%90%E4%BB%8E%E7%BE%8E%E6%9C%AF%E7%9B%AE%E5%BD%95%E5%88%B0%E7%8E%A9%E5%AE%B6%E8%AE%BE%E5%A4%87) |
| 💾 **本地存档、坏档恢复与平台适配** | 无尽续档在 Windows 和安卓走游戏的数据目录，网页版走浏览器的 IndexedDB（网站可以使用的本地数据库）。主档提交前读回检查，恢复时可读取有效备份。 [存档怎样写到三端](https://github.com/Yokino337088/RevGame/wiki/%E8%B7%A8%E5%B9%B3%E5%8F%B001-%E5%AD%98%E6%A1%A3%E6%80%8E%E6%A0%B7%E5%86%99%E5%88%B0%E4%B8%89%E7%AB%AF) · [坏档恢复的实测](https://github.com/Yokino337088/RevGame/wiki/%E6%8A%80%E6%9C%AF%E5%AE%9E%E6%88%9806-%E6%97%A0%E5%B0%BD%E4%B8%BB%E5%AD%98%E6%A1%A3%E5%9D%8F%E4%BA%86%E6%80%8E%E6%A0%B7%E7%BB%A7%E7%BB%AD) |
| 🎬 **技术美术与性能诊断** | Boss 演出用 Revolution 动作序列排镜头、位移与特效，再把棋盘交还给玩法。做完用真实设备检查帧间隔、反馈和内存，决定哪些位置值得下功夫。 [Boss 演出实战](https://github.com/Yokino337088/RevGame/wiki/Boss%E5%87%BA%E5%9C%BA%E5%92%8C%E9%80%80%E5%9C%BA%E5%AE%9E%E6%88%98-%E7%94%A8Revolution%E5%8A%A8%E4%BD%9C%E5%BA%8F%E5%88%97%E6%8A%8A%E6%BC%94%E5%87%BA%E5%81%9A%E5%87%BA%E6%9D%A5) · [技术美术导论](https://github.com/Yokino337088/RevGame/wiki/%E6%8A%80%E6%9C%AF%E7%BE%8E%E6%9C%AF%E5%AF%BC%E8%AE%BA) · [性能优化总目录](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96) |
| 🧪 **AI 自动化、回归与云端交付** | RevCLI 操作 Unity 编辑器，RevMCP 和 RevGM 让 AI 走游戏入口并核对状态。GitHub Actions 执行规则回归、构建和验包，可以沿提交号查到检查结果和成品。 [怎样让回归测试真的会判卷](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-05-%E6%80%8E%E6%A0%B7%E8%AE%A9%E5%9B%9E%E5%BD%92%E6%B5%8B%E8%AF%95%E7%9C%9F%E7%9A%84%E4%BC%9A%E5%88%A4%E5%8D%B7) · [构建和发布导读](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%84%E5%BB%BA%E6%80%BB%E8%AE%BA) |

<a name="learning-path"></a>

### 🧭 新手学习路线｜从第一次落子到交付一项改动

🎮 **先把游戏跑起来，再亲手做五件事。** 从一张手牌学客户端，用两扇窗口学联机，用一段 Boss 演出学技术美术，拿同一场交火练性能对照，最后把手动操作写成 AI 能复跑的验收。📝 每一站留一份小记录，写下用的版本、怎么开始、做了什么、实际看到了什么。遇到没过的项，也记下第一处对不上的地方。

#### 🏁 第 0 站｜准备好第一个能反复打开的测试局

- 📚 **先学什么。** Unity 的场景放着当前这处游戏的对象，Play 是在编辑器里运行游戏，Console 用来查脚本和运行错误。先认得这三个地方。
- 🛠️ **用 RevGame 练什么。** 按[本地开始](#getting-started)用 **Unity 2022.3.15f1c1** 打开项目，等导入和编译完成，再打开 `Assets/Scenes/StartScene.unity`。🎮 用测试进度从大厅进远征第一章，走完入场对白，等棋盘和手牌出现，再返回大厅。
- ✅ **怎样算过。** 连续两次可以从大厅进去、回到大厅。能指出启动场景和 Console 在哪，记录本轮有无新增错误，并能说出下一轮从哪里重新开始。 [仓库与运行入口](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8401-%E4%BB%8E%E4%BB%93%E5%BA%93%E6%89%BE%E5%88%B0%E8%BF%90%E8%A1%8C%E4%B8%AD%E7%9A%84%E4%BB%A3%E7%A0%81) · [游戏怎样从启动走到一局](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8402-%E4%BB%8E%E5%90%AF%E5%8A%A8%E5%88%B0%E8%BF%9B%E5%85%A5%E4%B8%80%E5%B1%80)

#### ♟️ 第 1 站｜客户端，从点一张牌到棋子真的进棋盘

- 📚 **先学什么。** 够用的 C# 先学方法、条件和列表。🧩 用一张手牌看三件事怎么分工，界面接住点击，业务判断能不能落子，画面再显示已经发生的结果。
- 🎮 **用 RevGame 练什么。** 在第一章准备回合记下手牌数，选一张牌落到合法空格。再选一张试放到刚被占用的格子，记录格子和剩余手牌。🔎 回头从棋盘点击追到 `BattleService.TryPlayCard`，找出检查落点、真正落子和消耗手牌发生在哪几行。
- ✅ **怎样算过。** 合法落点出现所选棋子，手牌恰好少一张。占用格的请求被拒绝，原有棋子留在原位，手牌数保持。📝 能用自己的话讲清楚这两个结果为何不同，以及画面怎样知道该刷新。 [客户端界面和业务各管什么](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8403-%E7%95%8C%E9%9D%A2%E5%92%8C%E4%B8%9A%E5%8A%A1%E5%90%84%E7%AE%A1%E4%BB%80%E4%B9%88) · [棋盘规则与战斗循环](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8404-%E6%A3%8B%E7%9B%98%E8%A7%84%E5%88%99%E4%B8%8E%E6%88%98%E6%96%97%E5%BE%AA%E7%8E%AF)

#### 🌐 第 2 站｜联机与帧同步，先对上两块棋盘，再对上一个逻辑帧

- 📚 **先学什么。** 联机先分清哪份游戏接手玩家操作、哪份服务确认结果。🎞️ 接着认识逻辑帧（规则向前算一次）、本地预测（先在本机试算按键的效果）和回滚重演（从已确认的状态重新算后面的输入）。
- 🖥️ **用 RevGame 练联机。** Windows 上按 Wiki 用 **.NET 10 SDK** 在 `RevGame_Server/RevGame.Server` 运行 `start-server.ps1`。同版本的两份客户端进「九路围棋 → 服务器对战」，分别取昵称并选择同一场次。同机用 `127.0.0.1:20000` 连接并匹配。🎮 黑白各下一手，对照双方棋子的坐标、颜色和下一手轮到谁，再结束测试局回到大厅。 [在自己的电脑上跑通一局](https://github.com/Yokino337088/RevGame/wiki/%E6%9C%8D%E5%8A%A1%E7%AB%AF07-%E5%9C%A8%E8%87%AA%E5%B7%B1%E7%9A%84%E7%94%B5%E8%84%91%E4%B8%8A%E8%B7%91%E9%80%9A%E4%B8%80%E5%B1%80)
- 🧪 **用 RevGame 练帧同步。** 在 Windows 仓库根目录运行 `dotnet run --project tools/DuelPredictionChecks/DuelPredictionChecks.csproj -c Release`。这套离线检查使用 Windows 原生决斗库及 .NET 8 运行时。🔎 结合教程看晚到的跳跃怎样先预测、再对齐权威帧，以及哪一步保留了尚未执行的攻击。 [预测错了怎么回滚](https://github.com/Yokino337088/RevGame/wiki/%E9%A2%84%E6%B5%8B%E9%94%99%E4%BA%86%E6%80%8E%E4%B9%88%E5%9B%9E%E6%BB%9A)
- ✅ **怎样算过。** 两个游戏窗口对同一房间的落子和轮次读数一致，结束后双方可回大厅。离线检查打印 **`DUEL_PREDICTION_PASS`**，并能讲明白为何要用**同一个确认帧**的状态指纹（用状态数据算出来的对照码）来比对。 [帧同步入门](https://github.com/Yokino337088/RevGame/wiki/%E5%B8%A7%E5%90%8C%E6%AD%A5%E6%80%BB%E8%AE%BA) · [从零复现一场有晚到输入的决斗](https://github.com/Yokino337088/RevGame/wiki/%E4%BB%8E%E9%9B%B6%E5%AE%9E%E7%8E%B0%E4%B8%80%E5%9C%BARevGame%E5%B8%A7%E5%90%8C%E6%AD%A5%E5%86%B3%E6%96%97)

#### 🎬 第 3 站｜技术美术，把 Boss 运镜和玩法交接对到同一拍

- 📚 **先学什么。** 镜头决定这一刻看哪里，动作序列决定什么时候拉近、显形、响起效果和回到原位。🖼️ 再认识素材帧和 Shader（显卡怎样画颜色与效果的小程序），用同一个画面分清是镜头在动，还是角色和材质在变。
- 🎥 **用 RevGame 练什么。** 在隔离的编辑器 Play 局按 F10 打开 GM 面板（开发调试工具），用 `RevGame/进入Boss关卡 4`，等 `RevGame/Boss关卡就绪 4` 返回 `ready`。重播 `RevGame/Boss出场测试`，在特写里用 `RevGame/Boss分镜取样 4` 记下镜号和原画帧，结束后再用 `RevGame/Boss退场测试` 预演一次。🎨 想亲手改画面，就照 Wiki 的纯代码 Demo 只调一个镜头缩放值，用同一时点的画面对照前后。
- ✅ **怎样算过。** 能指出一个真实切镜的前后画面和对应镜号。预演结束后镜头回到棋盘，活 Boss 仍在原位，手牌可操作，再实际落一棋。🔁 重播时练一次中途返回大厅，再进同一关从首镜开始，确认上一场的横幅和场景效果已经清理。 [Boss 出退场、分镜取样和纯代码 Demo](https://github.com/Yokino337088/RevGame/wiki/Boss%E5%87%BA%E5%9C%BA%E5%92%8C%E9%80%80%E5%9C%BA%E5%AE%9E%E6%88%98-%E7%94%A8Revolution%E5%8A%A8%E4%BD%9C%E5%BA%8F%E5%88%97%E6%8A%8A%E6%BC%94%E5%87%BA%E5%81%9A%E5%87%BA%E6%9D%A5) · [C# 怎样在对的时刻驱动 Shader](https://github.com/Yokino337088/RevGame/wiki/%E6%8A%80%E6%9C%AF%E7%BE%8E%E6%9C%AF07-CSharp%E6%80%8E%E6%A0%B7%E8%AE%A9Shader%E5%9C%A8%E5%AF%B9%E7%9A%84%E6%97%B6%E5%88%BB%E5%8A%A8)

#### 📊 第 4 站｜性能优化，拿同一场交火做对照

- 📚 **先学什么。** FPS 看一秒出了几张画面，帧间隔看两张之间等了多久，P95 看约 95% 的帧间隔落在哪条时间线以内。⏱️ 再记超过预算的次数，短促的卡顿更容易在这列露出来。
- 🔬 **用 RevGame 练什么。** 先按 Windows Wiki 用同一版 PC 资源包、同一画幅和隔离进度，从编辑器大厅发现 `game.perf.begin`。第四章用 `first=4`、`last=4`、`pieces=81`、`seconds=14`、`repeats=2`、`skillSpikes=false`，作业结束用 `game.perf.state` 读结果。🧪 下一组只把 `skillSpikes` 改为 `true`，比额外触发技能峰值前后的记录，再用原条件复跑。🎯 各轮都按 33.3 毫秒这条示例预算线数慢帧。想单查绘制，再试项目的 `game.perf.board-probe`，对照第四、五章原格面材质和诊断材质的读数，结束后确认恢复原材质。 [Windows 编辑器怎样找慢帧](https://github.com/Yokino337088/RevGame/wiki/Windows%E7%BC%96%E8%BE%91%E5%99%A8%E9%87%8C%E6%80%8E%E4%B9%88%E6%9F%A5%E5%8D%A1%E9%A1%BF) · [安卓普通局与背景开关对照](https://github.com/Yokino337088/RevGame/wiki/81%E6%A3%8B%E6%B5%8B%E5%BE%97%E9%A1%BA%E6%97%B6%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%B1%80%E4%B8%BA%E4%BB%80%E4%B9%88%E8%BF%98%E4%BC%9A%E5%8D%A1)
- ✅ **怎样算过。** 交出一张能复跑的对照表，有设备、包版本或资源版本、负载、采样时长、唯一改动、平均 FPS、P95 和慢帧次数。🖼️ 能指出差异发生在哪里，画面上的格线、技能预警和战斗结果也要核对。如果多次结果还有明显波动，就写清当前证据能支持哪一步判断。 [性能压测导论与采样方法](https://github.com/Yokino337088/RevGame/wiki/%F0%9F%A7%AD-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96%E5%AF%BC%E8%AE%BA)

#### 🤖 第 5 站｜AI 自动化，把手动验收变成能查失败的计划

- 📚 **先学什么。** RevCLI 负责 Unity 编辑器、编译和进出 Play，RevMCP 负责连到运行中的游戏，RevGM 可以准备测试局。🧪 断言就是把「感觉没问题」改成具体的检查，例如「落子后这一个格子有棋，手牌数少一张」。
- 🎮 **用 RevGame 练什么。** 让 AI 绑定原 Unity 工程，用 RevCLI 的 `--mode live` 进入隔离 Play，再用 `rev_discover` 找真实入口。用 `rev_run` 从大厅进入第一章，等棋盘和手牌真的就绪，再用实际 UI 和指针输入走第 1 站的落子。✅ 用 `until` 等只读状态，用 `expect` 查目标格和手牌数，最后在 `finally` 返回大厅并核对清理。 [用 RevMCP 和 RevGM 测游戏](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-06-%E6%80%8E%E6%A0%B7%E8%AE%A9-Agent-%E7%94%A8-RevMCP-%E5%92%8C-RevGM-%E6%B5%8B%E6%B8%B8%E6%88%8F) · [怎样把功能接成可验收的流程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-07-%E6%80%8E%E6%A0%B7%E6%8A%8A%E6%96%B0%E5%8A%9F%E8%83%BD%E6%8E%A5%E6%88%90%E5%8F%AF%E9%AA%8C%E6%94%B6%E7%9A%84%E6%B5%81%E7%A8%8B)
- ✅ **怎样算过。** 正常计划能从大厅跑到落子、核对结果，再回到大厅。再开一轮隔离测试，只把计划里的预期手牌数故意写错一次，回执要指出是哪条断言失败。🧹 核对失败后的收尾也跑完，回到大厅，换回正确预期再跑一次通过。 [怎样让回归测试真的会判卷](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-05-%E6%80%8E%E6%A0%B7%E8%AE%A9%E5%9B%9E%E5%BD%92%E6%B5%8B%E8%AF%95%E7%9C%9F%E7%9A%84%E4%BC%9A%E5%88%A4%E5%8D%B7)

#### 📦 结业练习｜把一项小改动交给别人复测

🎯 挑一个看得见的小目标，例如让第四章 Boss 的特写稍近一点。写下改动位置、同一拍的前后对照和预期结果，再按第 3 站验镜头交还，按第 4 站看关键帧时，按第 5 站把可自动检查的状态写成断言。🧾 **别人拿到你的提交号和操作记录，能找到所用版本、重走同一条路径、得到同一个通过或失败判断，就算结业。** 对应的云端检查和实包验收可沿该提交继续读。 [读 GitHub Actions 检查](https://github.com/Yokino337088/RevGame/wiki/%E6%8F%90%E4%BA%A4%E4%BB%A5%E5%90%8E%E6%80%8E%E4%B9%88%E8%AF%BB%E6%87%82%E6%9E%84%E5%BB%BA%E6%A3%80%E6%9F%A5) · [在实际成品里核对资源版本](https://github.com/Yokino337088/RevGame/wiki/%E6%8A%80%E6%9C%AF%E5%AE%9E%E6%88%9807-%E6%80%8E%E6%A0%B7%E9%AA%8C%E5%87%BA%E4%BA%91%E7%AB%AF%E5%8C%85%E9%87%8C%E7%9A%84%E8%B5%84%E6%BA%90%E6%98%AF%E4%B8%8D%E6%98%AF%E6%96%B0%E7%89%88)

<a name="getting-started"></a>

## 🏁 本地开始

### 📥 第一步，先装 Git，再把项目拉到电脑

🔎 Git 是把 GitHub 上的项目下载到电脑的工具。Windows 打开 PowerShell，先运行下面这一行。看到 `git version ...` 就可以继续。提示找不到 `git` 时，先安装 Git for Windows，安装完成后关掉旧窗口，重新打开 PowerShell 再查一次。 [Git for Windows 官方安装页](https://git-scm.com/install/windows) · [macOS 和 Linux 的 Git 下载入口](https://git-scm.com/downloads/)

~~~powershell
git --version
~~~

📁 在你想存放项目的文件夹打开 PowerShell，再执行：

~~~powershell
git clone https://github.com/Yokino337088/RevGame.git
cd RevGame
~~~

📦 下载完成后，打开 `RevGame` 文件夹，能看到 `README.md`、`RevGame_Client` 和 `RevGame_Server`。这个文件夹就是下面说的**仓库根目录**。

🤖 想让 AI 代劳，在 Codex 中打开你打算存放项目的文件夹，把下面这段话发给它：

> 帮我把 RevGame 拉到当前文件夹。先用 `git --version` 检查这台电脑是否装了 Git。如果没装，把 Git 官方安装页给我，等我装好再继续。Git 可以用以后，从 `https://github.com/Yokino337088/RevGame.git` 克隆到 `RevGame` 子目录。完成后告诉我项目完整路径、当前分支和提交号。如果已经有同名目录，先核对它是哪个仓库、有没有本地改动，再告诉我结果。

### 🛠️ 第二步，用 Unity Hub 打开游戏工程

🎯 **推荐 Unity 2022.3.15f1。** 国际版可选 `2022.3.15f1`，使用国内 Unity 的同学可选同一版本的国内构建。本项目开发和验收用的是国内构建 `2022.3.15f1c1`。 [Unity 2022.3.15f1 官方下载](https://unity.com/releases/editor/whats-new/2022.3.15f1)

🧪 已经装了高于 2021.3 的 Unity，可以先用手边的版本打开，再按下文跑一遍冒烟。兼容矩阵检查的是 Revolution 框架导入，RevGame 整个工程以能导入、编译和通过冒烟为准。第一次装编辑器，直接选推荐版最省事。 [框架兼容检查](.github/workflows/revgame-revolution-compatibility.yml) · [Unity 项目升级说明](https://docs.unity3d.com/Manual/upgrade-project.html)

1. 📂 在 Unity Hub 的项目列表选择从磁盘添加，选中 `RevGame/RevGame_Client/UnityProject/RevGame.Unity`。进对目录时，里面能看到 `Assets`、`Packages` 和 `ProjectSettings`。
2. ⏳ 第一次打开要等资源导入和脚本编译。Unity 底部的进度结束后，先看 Console（控制台）有没有红色编译错误。
3. 🎮 在 Project 面板打开 `Assets/Scenes/StartScene.unity`。想自己看看，可以按 Play 从序章、教学或大厅继续。想马上让 AI 验一遍，就留在编辑态，接着做下面的冒烟。

<a name="editor-smoke-test"></a>

## 🔍 自动化怎么验

### 🖥️ 先在 Unity 编辑器跑一次冒烟

🧪 **冒烟就是先用最短的一条玩家路线，确认游戏和测试工具都跑得起来。** 第一次只走「大厅 → 远征第一章 → 落一颗棋 → 回大厅」。

🔌 电脑要有 **Python 3.10+**。在 Codex 打开 `RevGame` 仓库根目录，通过项目插件市场启用 **RevGame** 和 **Revolution**。RevCLI 管 Unity 编辑器、编译和进出 Play，RevMCP 负责在游戏运行以后读状态、点界面和核对结果。 [安装 Python](https://www.python.org/downloads/) · [项目插件清单](.agents/plugins/marketplace.json) · [插件安装与连接说明](https://github.com/Yokino337088/Revolution/blob/main/Plugin/README.md) · [RevMCP 使用说明](RevGame_Client/UnityProject/Revolution.RevMCP/README.md)

🤖 Unity 打开后，把这段话发给 AI：

> 请给当前 RevGame 跑一次 Unity 编辑器冒烟。找到原工程 `RevGame_Client/UnityProject/RevGame.Unity`，用项目里的 RevCLI 连接这个 Unity 编辑器，先确认工程路径、编辑器状态和编译结果，再用 `--mode live` 从 `Assets/Scenes/StartScene.unity` 进入隔离 Play。启动或复用项目 RevMCP，用 `rev_bind` 绑定同一工程，再用 `rev_discover` 查实际可用的动作。用 `rev_run` 从大厅点进远征第一章，等棋盘和手牌就绪，用真实点击和指针输入选牌并落到合法空格。检查目标格确实有棋，手牌恰好少一张。无论成功还是失败，都用 `finally` 回大厅，核对本轮新增错误，然后退出本次隔离 Play，恢复测试前的设置。最后告诉我实际工程、牌数前后值、落点、清理结果和第一处失败。

✅ **看到这些才算跑通。** 当前场景确实进过第一章，目标格有棋，手牌少一张，最后回到了大厅。连接失败先查工程路径，进不了 Play 先看第一条编译错误，能进关却下不了棋就查准备界面和手牌是否真的就绪。 [可照抄的 AI 测试步骤](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-06-%E6%80%8E%E6%A0%B7%E8%AE%A9-Agent-%E7%94%A8-RevMCP-%E5%92%8C-RevGM-%E6%B5%8B%E6%B8%B8%E6%88%8F) · [新手练习的命令和判据](#learning-path)

⌨️ 想自己看连接回执，先用 `python --version` 确认版本，再从 `RevGame` 根目录运行下面的命令。Unity 原工程要保持打开。Windows 上如果 `python` 指向旧版本，但 `py -3 --version` 显示 3.10 或更新版，可以把下面的 `python` 换成 `py -3`。

~~~powershell
$gameProject = (Resolve-Path 'RevGame_Client/UnityProject/RevGame.Unity').Path
$revCli = 'RevGame_Client/UnityProject/Revolution.RevCLI/rev.py'
$revMcp = 'RevGame_Client/UnityProject/Revolution.RevMCP/rev_mcp.py'

python $revCli --project $gameProject doctor
python $revCli --project $gameProject --mode live connect --no-launch
python $revCli --project $gameProject --mode live editor status
python $revMcp --project $gameProject discover
~~~

📦 第一次验证规则和按钮，编辑器可直读资源。专门验首帧白图、图集晚绑定或退场释放时，用实际 PC AB（游戏资源包）从冷启动复测。到安卓或网页时使用本平台的资源。 [资源迭代与验证](.codex/skills/revgame-development/references/unity-and-assets.md)

<a name="android-smoke-test"></a>

### 📱 再到安卓手机跑一次远征冒烟

📦 **手机上要装两个 App，一个负责接线，一个才是游戏。**

| 装什么 | 从哪里拿 |
| --- | --- |
| 🔌 **Revolution 测试台**（Android 8.0 或以上） | 仓库的 `RevGame_Client/UnityProject/Revolution.Android/Android_APP/dist/Revolution-Android-Test-Companion.apk`。把这个文件传到手机，点开按 Android 系统提示安装。 [仓库里的测试台 APK](RevGame_Client/UnityProject/Revolution.Android/Android_APP/dist/Revolution-Android-Test-Companion.apk) |
| 🎮 **围棋大作战测试包** | 打开 RevGame Releases，展开对应版本的下载附件（Assets），选 **`RevGame-android-test-Full.apk`** 或 **`RevGame-android-test-Lite.apk`**。这份游戏包带 AI 测试入口。维护者也可以从仓库的 Android 测试包流水线构建对应提交。 [下载游戏测试包](https://github.com/Yokino337088/RevGame/releases) · [Android 测试包流水线](https://github.com/Yokino337088/RevGame/actions/workflows/revgame-gameci-test-android.yml) |

1. 🖥️ **电脑开接线服务。** 让电脑和手机连同一局域网。Windows 打开 `RevGame/RevGame_Client/UnityProject/Revolution.Android/Android_APP`，双击 **`start-test-service.cmd`**，保持窗口开着。首次运行可能会安装脚本的 Python 依赖。窗口会显示电脑的局域网地址、端口和配对提示。从仓库根目录也可以运行下面这一行。

   ~~~powershell
   & '.\RevGame_Client\UnityProject\Revolution.Android\Android_APP\start-test-service.cmd'
   ~~~

2. 📲 **手机点连接电脑。** 打开「Revolution 测试台」，选刚安好的围棋大作战测试包，勾上「请求隔离测试存档」，在「局域网 HTTPS」填电脑窗口显示的地址和端口，默认端口是 `18767`。首次连接按提示核对指纹，填电脑窗口显示的八位配对码。这条路线走 Wi-Fi 局域网，可以拔掉 USB。
3. 🎮 **从测试台启动测试游戏。** 如果游戏已经开着，先正常退出，再回测试台点「启动测试游戏」。游戏保持在手机前台，等电脑窗口打印本轮的 **`runtime.json` 完整路径**。把路径交给同一台电脑上的 AI，文件本身留在本机。 [安卓测试台安装、接线和故障排查](RevGame_Client/UnityProject/Revolution.Android/Android_APP/README.md)

🤖 拿到路径后，把占位文字换成电脑窗口打印的实际地址，再把这段话发给 AI：

> 请在已经接线的安卓真机上跑一次 RevGame 远征冒烟。电脑窗口打印的 runtime.json 路径是「粘贴实际路径」。用当前 RevGame 的 `RevGame.Unity` 绝对路径和这个 `runtimeEndpoint` 执行 `rev_bind`，再用 `rev_discover` 找手机实际开放的动作。先核对目标是 Android 测试包，记录包名和 Build ID，确认测试进度已隔离。用 `rev_run` 在手机上从大厅进远征第一章，等棋盘和手牌就绪，走玩家的触屏输入落一颗棋。读回目标格和前后手牌数，核对棋子落在指定格、手牌少一张、这一轮没有新增运行错误。最后用 `finally` 让手机退回大厅，把实际设备、版本、落点、失败项和清理回执发给我。

✅ **看到这些才算真机通过。** 手机上确实出现第一章棋盘，落了一颗棋，手牌少一张，最后回到大厅。只连上测试台时继续等游戏发布 `runtime.json`。手机连不上电脑时，先核对是否同一网段、是否填了脚本显示的地址，以及系统防火墙是否允许这个服务在当前专用网络接入。 [不同设备怎样核对测试结果](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-08-%E6%80%8E%E6%A0%B7%E5%9C%A8%E4%B8%8D%E5%90%8C%E8%AE%BE%E5%A4%87%E4%B8%8A%E6%8A%8A%E7%BB%93%E6%9E%9C%E6%B5%8B%E5%87%86)

### 📋 只想先验规则时

🧪 在仓库根目录用 **.NET 10 SDK** 执行远征和九路围棋的离线回归。它们用真实源码和导表核对规则。画面、按钮命中和跨场景交接用上面的 Play 冒烟验收。 [远征离线回归实战](https://github.com/Yokino337088/RevGame/wiki/%E8%BF%9C%E5%BE%81%E5%9B%9E%E5%BD%92%E5%AE%9E%E6%88%98-%E4%BB%8EGitHub-Actions%E7%BA%A2%E7%81%AF%E6%9F%A5%E5%88%B0%E8%A7%84%E5%88%99)

~~~powershell
dotnet run --project RevGame_Client/Tests/CombatAttackRegression/CombatAttackRegression.csproj -c Release
dotnet run --project tools/PvpRulesChecks/PvpRulesChecks.csproj -c Release
~~~

## 📁 代码与资料从哪儿找

| 目录 | 内容 |
| --- | --- |
| 🎮 [Unity 工程](RevGame_Client/UnityProject/RevGame.Unity/) | `Assets/GameScripts` 放玩法和界面，`GameRes` 放资源，`GameShader` 放绘制实现，`Assets/Revolution` 是框架的导出快照。 |
| ♟️ [RevGameCore](RevGame_Client/RevGameCore/) | 九路围棋决斗的原生内核、检查点与跨平台编译。 |
| 🗄️ [RevGame_Server](RevGame_Server/) | 基于 Fantasy 的连接、匹配与权威对局。配置、构建和部署指引在服务端 README。 |
| 📋 [策划案](RevGame_Client/策划案/) · [配置表](RevGame_Client/配置表/) | 查关卡与玩法意图、数值源表。剧情资源与运行端按项目入口查。 |
| ☁️ [.github/workflows](.github/workflows/) | 规范、编译、规则回归、原生库与 AB 回写、游戏包构建、WebGL 和服务端发布。 |
| 📚 [项目 Wiki](https://github.com/Yokino337088/RevGame/wiki) · [项目 Skill](.codex/skills/revgame-development/SKILL.md) | Wiki 分立项、攻坚、构建和开发日志。项目 Skill 把做资源、调试和验收的人带到各自入口。 |

📚 深入阅读可从 [RevCLI 使用说明](RevGame_Client/UnityProject/Revolution.RevCLI/README.md) 和 [协作规范](AGENTS.md) 开始。🗂️ 旧版 README 里的早期回归数据、失败记录和鸦鸦待机验证可查阅 [历史 README](https://github.com/Yokino337088/RevGame/blob/262dcf11944c4519328f706db4a13e211081554a/README.md)。
