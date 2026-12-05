# 🧪 **RevGame·围棋大作战**
# 实践是检验真理的唯一标准
### 认识从实践始，经过实践得到了理论的认识，还须再回到实践去

[**▶ 在浏览器试玩围棋大作战**](https://yokino337088.github.io/RevGame/)

RevGame 是用 Unity 制作的围棋主题游戏，也是 Revolution 框架的实际业务验证工程。项目把玩法、跨平台交付和自动化验收放在同一条开发流程里。想先玩可以直接打开上面的试玩页，想看实现和实测可以从 Wiki 进入。 [RevGame Wiki](https://github.com/Yokino337088/RevGame/wiki)

[看 Revolution 的 AI 自动化工作流](#ai-automation) · [了解 GitHub Actions 流水线](#github-actions) · [本地上手](#getting-started)

**项目使用许可。** RevGame 依本许可发布的原创内容仅供非商业学习。商用须事先获得相关权利人的书面授权。二次创作须注明原作者 **Yokino337088** 和原仓库地址，并保留所用内容已有的署名。 [查看完整许可](LICENSE)

<a name="why-revgame"></a>

## 🧭 为什么要做 RevGame？

**RevGame 用一款真正可玩的游戏，验证 Revolution 能不能支撑从做功能到交付游戏的完整流程。** 玩家从大厅选关，进棋盘、看剧情、打 Boss、结算，再退回大厅。这条路上，界面得等资源到齐，战斗要按规则推进，退出后旧回调和特效要收掉。到了 Android 或浏览器上，还要用那个平台的实际游戏包复查。开发者可以顺着同一条路找到源码、测试计划、实测记录和云端构建结果。 [立项与工程导读](https://github.com/Yokino337088/RevGame/wiki/%E7%AB%8B%E9%A1%B9) · [Revolution 框架](https://github.com/Yokino337088/Revolution)

**游戏里遇到的问题，也会回到框架里解决。** 做 RevGame 时，接界面、查编译和反复进游戏验收的实际需求，推动了 RevCLI 和 RevMCP 的开发。遇到框架层的问题，就在游戏里复现，回 Revolution 修，再同步到游戏里验一遍。例如剧情粉屏最后追到了框架选错平台资源包。后来做同类功能的人，也能从这些案例里找到源码入口和复测办法。 [RevGame 工程实践索引](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-framework/references/revgame-practice-map.md)

### 🛠️ 能帮游戏开发者解决的六个痛点

1. **功能做多了，按钮、业务规则和存档容易写成一团。** 在大厅把 BGM 调到 60%，进战斗再打开设置，滑杆仍该显示 60%。RevGame 的面板负责接滑杆和显示数字，音量服务负责持有和保存实际音量。照这个分工做商店或结算页，美术换布局时可以专心验画面，程序改规则时也知道该从哪里改起。 [界面和业务各管什么](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8403-%E7%95%8C%E9%9D%A2%E5%92%8C%E4%B8%9A%E5%8A%A1%E5%90%84%E7%AE%A1%E4%BB%80%E4%B9%88)
2. **一退出副本，旧请求、计时器或特效还在工作。** RevGame 用 `GameFlow` 管当前阶段，用 `RevScope` 管这段玩法拥有的工作和资源。真实资源包验收计划会检查旧请求归零、迟到回调被拦住、失败交接拿到的资源被归还，以及大厅共用的预加载资源还可用。退场也就有了明确的验收条件。 [真实资源包验收计划](tools/automation/first-chapter-delivery.json)
3. **AI 说功能做完了，接手的人还得从头查怎么验。** RevGame 把检查分成几步。先按项目规则找到入口，用 RevCLI 把场景、预制体或组件接进 Unity，再核对编译结果。然后用 RevMCP 查当前游戏开放的测试动作，进游戏执行，核对实际页面和业务状态，最后回到大厅。下一位开发者可以沿同一份计划复跑。 [怎样把新功能接成可验收的流程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-07-%E6%80%8E%E6%A0%B7%E6%8A%8A%E6%96%B0%E5%8A%9F%E8%83%BD%E6%8E%A5%E6%88%90%E5%8F%AF%E9%AA%8C%E6%94%B6%E7%9A%84%E6%B5%81%E7%A8%8B)
4. **编辑器看着正常，换资源包就出现粉屏。** RevGame 有一次剧情粉屏，是因为 Windows 上的 Unity 编辑器在构建目标留在 Android 时读到了 Android 资源包。修正框架的选包逻辑后，团队用真实 PC 资源包重新启动，核对剧情画面、绘制材质和纹理。类似问题可以先查**运行时到底读了哪个平台的哪份资源**。 [资源迭代与粉屏案例](.codex/skills/revgame-development/references/unity-and-assets.md)
5. **压力测试跑得顺，玩家正常打却还是卡。** 满盘 81 棋适合测高密度战斗，正常局还要经历选牌、落子、换回合和 Boss 施法。RevGame 用真实手牌在同一台安卓机上采集了 **60 个有效窗口、24,096 帧**。随后在第四章固定负载下，把背景从开启改为停绘，再恢复，GPU 帧时 P95（约 95% 的采样帧耗时落在这个值以内）依次是 **32.50、13.27、30.80 毫秒**。先用玩家走法找问题，再固定条件只改一项，就能看清是哪段绘制占了时间。 [安卓普通局实测与定位](https://github.com/Yokino337088/RevGame/wiki/81%E6%A3%8B%E6%B5%8B%E5%BE%97%E9%A1%BA%E6%97%B6%E5%AE%89%E5%8D%93%E6%99%AE%E9%80%9A%E5%B1%80%E4%B8%BA%E4%BB%80%E4%B9%88%E8%BF%98%E4%BC%9A%E5%8D%A1)
6. **包只能在某个人的电脑上打，测出问题也说不清是哪一版。** RevGame 给 Windows、Android、WebGL 分别准备了 GitHub Actions 的测试包和正式包入口。云端按选定的 Git 提交取代码和目标资源，启动 Unity，再打开成品逐项检查。WebGL 的两种包就核对了网页入口、浏览器执行的代码和同一提交的 **241 个资源文件**。团队可以从构建记录追到具体提交和交付包。 [云端构建与验包教程](https://github.com/Yokino337088/RevGame/wiki/GitHub%E4%BA%91%E7%AB%AF%E6%80%8E%E6%A0%B7%E6%8A%8ARevGame%E6%89%93%E6%88%90%E6%B8%B8%E6%88%8F%E5%8C%85)

## 🗣️ 作者原话

#### 我并不是为了做游戏而做游戏，而是为了验证Revolution框架的可行性才做了RevGame这一个项目，因为只做框架的话很容易就变成纸上谈兵，搞出来一些用不到的功能，所以需要从零开始使用Revolution框架来做一个全栈的游戏项目，使用真实的业务场景来验证框架的可行性，并且在开发的过程当中及时发现框架的问题，然后进行修复。所以这也是一个发现问题、解决问题、总结经验、再把这些经验投入到RevGame的实践当中，然后再次发现问题的一个闭环。

#### 为什么要做围棋大作战呢，其实这个项目源于一年前我做的《围棋史莱姆》这个项目，我觉得之前的项目写的太拉跨了，完全没有任何架构规范，史山代码、单例乱飞，结构混乱，测试困难，跨平台适配麻烦，这些都是在当时困扰我的痛点，所以我决定在《围棋史莱姆》的基础玩法上来进行迭代优化，加入更多的玩法，也方便使用Revolution框架的编程范式来彻底解决这些痛点，并且把RevGame的实践经验和踩坑记录下来，防止后续再遇到同样的问题。并且2D游戏也比较适合快速地开发迭代，对于小团队来说成本较低，所以就选了2D游戏，但是麻雀虽小，五脏俱全，RevGame这个项目已经涵盖了客户端、服务端、技术美术、AI自动化测试，AI自动化工作流等等全栈的技术，所以堪称是一个教科书级别的项目，它不只是一个简单的游戏项目，更是向广大的游戏开发者们展示应该如何利用AI来进行规范化的快速开发。

---

## 🎮 可以玩什么

| 玩法 | 入口与内容 |
| --- | --- |
| **六章远征** | 从序章和教学进入 9 × 9 棋盘，布置不同棋子，经历自动交火、助阵、Boss、结算和奖励。 [远征玩法](RevGame_Client/策划案/玩法拓展策划案.html) |
| **无尽模式** | 面对持续敌潮，在选址、守点与升级之间作取舍。大量敌人的移动、显示和回收也用来验证框架在长时间压力下的表现。 [无尽模式策划案](RevGame_Client/策划案/无尽模式策划案_棋阵幸存者_2026-11-01.html) |
| **九路围棋与决斗** | 本地人机用九路围棋规则推进，对局可以进入选角和原生决斗。仓库内的联机实现包含棋力匹配、房间分配、断线恢复和服务端确认决斗帧，部署依赖对应服务器。 [对战玩法](RevGame_Client/策划案/九路围棋PvP策划案_2026-10-26.html) · [WebGL 人机与决斗验证](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%84%E5%BB%BA-WebGL%E5%8E%9F%E7%94%9F%E6%8F%92%E4%BB%B6%E4%B8%8EPInvoke) · [联机部署与压测](RevGame_Server/RevGame.Server/Config/README.md) |

## 🌍 平台进展与性能证据

下面的数字跟着当时的设备、游戏包和实测窗口一起读。**平均帧率看一秒画了多少张，P95/P99（约 95%/99% 的帧间隔在多长时间以内）和长帧次数用来找慢的那几下。** 一套通用方法落到不同平台，要按各自的画面、设备和真实工作量重测。 [性能压测导论](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96%E5%AF%BC%E8%AE%BA) · [CPU、GPU 与内存](https://github.com/Yokino337088/RevGame/wiki/%E9%80%9A%E7%94%A8%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96)

| 平台 | 当前有据可查的结果 |
| --- | --- |
| **Windows** | 有 Editor 诊断，以及 Mono 和 IL2CPP 独立包的实测。2026-10-31，Iris Xe、D3D11、1920 × 1080 窗口、默认 VSync=1，IL2CPP 版六章 81 棋每段热身 5 秒、实采至少 30 秒，平均 **59.86～59.93 FPS**，P95 **18.09～18.23 ms**。原记录同时保留了 48 棋变成 50 棋的失败样本。 [Windows 优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-Windows%E4%BC%98%E5%8C%96) |
| **安卓** | 已有 IL2CPP ARM64 的 APK（安卓安装包）构建、签名和验包记录。宽屏 **1.0.1 Release 为 70.93 MiB**，对应当时的资源版本。现有真机反馈来自旧版，最终包的热态帧率和多轮退场内存仍需在目标机复测。 [安卓优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-%E5%AE%89%E5%8D%93%E4%BC%98%E5%8C%96) · [安卓构建复盘](RevGame_Client/文档/安卓构建踩坑报告/安卓构建踩坑复盘_2026-11-08.html) |
| **WebGL** | GitHub Pages 提供网页试玩。性能对照覆盖面板首开、真实绘制尺寸、首次特效与飘字。第 4 章 **81 棋、1600 × 899、每轮两分钟**的同包轻量复测中，启用同批避让复用的三轮为 **59.769～59.956 FPS**，最慢飘字等待分别为 **216.6、182.6、168.1 ms**。发布和实测各有对应版本记录。 [Web 端优化](https://github.com/Yokino337088/RevGame/wiki/%E6%94%BB%E5%9D%9A-%E6%80%A7%E8%83%BD%E4%BC%98%E5%8C%96-web%E7%AB%AF%E4%BC%98%E5%8C%96) · [网页发布过程](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%84%E5%BB%BA-GitHubPages%E9%83%A8%E7%BD%B2WebGL) |

<a name="ai-automation"></a>

## 🧩 RevGame 怎样验证 Revolution

假设要调整远征第一章的准备回合。数据要从策划表里读，玩家要从大厅进战场，手牌出现后能落棋，返回后还能重新进入。RevGame 用同一套公开入口把这件事从修改走到验收。**每一步都要知道改哪一层、用哪个工具、看见什么才算过。** [AI 自动化工作流总论](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81%E6%80%BB%E8%AE%BA)

```mermaid
flowchart TD
    Need["需求与可验收的结果"] --> Design["按仓库规范选框架入口<br/>确定界面、规则与资源的归属"]
    Design --> Edit["RevCLI 在目标 Unity 工程编辑、导表、编译"]
    Edit --> Play["RevMCP 连接 Play 中的游戏<br/>RevGM 准备测试局，输入工具执行玩家操作"]
    Play --> Verify["断言真实状态，返回大厅并核对清理"]
    Verify --> CI["提交后由 GitHub Actions 检查<br/>按需回写资源、手动构建并验包"]
```

### 1. 先让 AI 按同一套架构写代码

Revolution 为 Unity 提供一套已经接好常用能力的运行时代码架构。界面、场景、资源、事件、异步和对象复用都有公开入口。新功能先复用这些入口，再填项目自己的规则。拿第一章来说，选关按钮提交进入请求，`GameFlow` 管从大厅到战场再返回的流程，`BattleService` 管落棋、伤害和胜负，界面通过 `RevUI` 打开并显示结果。**谁能改变业务状态，在源码里有明确的负责人。** [界面和业务各管什么](https://github.com/Yokino337088/RevGame/wiki/%E6%9E%B6%E6%9E%8403-%E7%95%8C%E9%9D%A2%E5%92%8C%E4%B8%9A%E5%8A%A1%E5%90%84%E7%AE%A1%E4%BB%80%E4%B9%88) · [RevGame 项目架构](RevGame_Client/文档/架构/RevGame项目架构与Revolution框架讲解.html)

- **跨场景有统一的收尾方式。** `RevScope` 是一段玩法的工作范围。战斗的监听、任务和资源按归属登记，退出时一起收尾。`RevTask` 负责跨帧等待，流程可以等资源和界面具备条件再交给玩家。第一章的退场验收会核对回大厅、旧域关闭和相关资源引用释放。 [新功能怎样接成可验收的流程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-07-%E6%80%8E%E6%A0%B7%E6%8A%8A%E6%96%B0%E5%8A%9F%E8%83%BD%E6%8E%A5%E6%88%90%E5%8F%AF%E9%AA%8C%E6%94%B6%E7%9A%84%E6%B5%81%E7%A8%8B)
- **资源和棋子走现成入口。** `RevResManager` 按稳定的逻辑名找资源，平台和包的实际位置由映射处理。`RevPool` 负责借还可复用的棋子和特效对象。换一章时，游戏规则仍由同一个业务入口提交，界面与特效按各自职责展示。 [资源迭代与真实 AB 验收](.codex/skills/revgame-development/references/unity-and-assets.md)
- **把约定写进仓库的检查。** `AGENTS.md` 规定目录、框架门面和验收要求。Skill（给 AI 用的专题操作指南）指到真实源码和命令。Codex 插件提供对应技能和工具，启用的会话钩子会在开工时给出项目入口。`RevPolicy`（项目代码与资产检查器）检查规则能识别的脚本位置、资源调用、`.meta` 和变更，提交钩子查暂存内容，GitHub Actions 按工作流再查一次。 [AI 怎样按项目规矩写代码](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-01-%E6%80%8E%E6%A0%B7%E8%AE%A9-AI-%E6%8C%89%E9%A1%B9%E7%9B%AE%E8%A7%84%E7%9F%A9%E5%86%99%E4%BB%A3%E7%A0%81) · [项目约定](AGENTS.md)

这样，接到“让第一章多一张手牌”的需求时，AI 有可查的配置、准备回合和显示入口。代码该写在哪一层由项目定，手牌数正确与否由运行时断言来验。项目里 `Assets/Revolution` 是已导入的框架版本。通用能力需要调整时，在 Revolution 源仓库修复并验证，再按项目流程同步回来。这样的分工也可用于其他 Unity 游戏，玩法规则仍由各项目负责。 [Revolution 框架](https://github.com/Yokino337088/Revolution) · [RevGame 工程实践索引](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-framework/references/revgame-practice-map.md)

### 2. RevCLI 让 AI 操作真正的 Unity 编辑器

**RevCLI 是在终端向目标 Unity 编辑器发指令的工具。** 开发者可以让 AI 查询当前场景、检查预制体（可在多个场景复用的对象模板）、设置组件属性、绑定资源、刷新和编译。RevGame 在原有工程里用 `--mode live` 操作。比如调整大厅按钮时，AI 可以先读实际的对象路径和组件，再提交修改，随后读回属性和保存结果。脚本有改动时，依次刷新、等待导入、主动重编、等待，再核对这次编译的请求 ID 和错误。 [怎样让 AI 操作 Unity 编辑器](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-02-%E6%80%8E%E6%A0%B7%E8%AE%A9-AI-%E6%93%8D%E4%BD%9C-Unity-%E7%BC%96%E8%BE%91%E5%99%A8) · [RevCLI 命令说明](RevGame_Client/UnityProject/Revolution.RevCLI/README.md)

| 常见工作 | RevCLI 可以代办什么 | 做完看哪里 |
| --- | --- | --- |
| 编辑场景、预制体和组件 | 查现有对象和组件，改配置、接引用、保存和检查 | 读回项目里的实际对象、组件字段、保存结果和编译回执。 |
| 策划改了 Excel | 用 `excel check`、`excel preview` 和 `excel plan` 检查源工作簿、输出目录、字段与新增或移除项，确认后用 `excel export` 导出类型和游戏数据，只改数值时可用 `excel export --data-only` | 看导表回执和生成差异，再用真实配置装配与玩法结果核对。 |
| 调整图集或 AB | 查资源归属与依赖。框架提供同平台的 `ab build-incremental`、`ab check-map`、`ab publish-incremental`，用于构建、核对映射和同步资源产物 | 看目标平台、映射、依赖和构建清单，再让游戏用目标平台的包冷启动。 |

**AB 是 AssetBundle，把图、声音、配置等资源按目标平台装起来给游戏读取。** RevCLI 提供导表和 AB 工具。RevGame 的日常资源交付在原工程验收源文件，推送源码、资源和配套 `.meta` 后，由 GitHub Actions 校验并按需构建三端 AB，再把发布映射、清单与配套文件回写。要验真实 AB 时，用回写的那一版资源复测。独立游戏包由用户在 Actions 的对应入口手动启动。 [导表、AB 与构建教程](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-04-%E6%80%8E%E6%A0%B7%E8%87%AA%E5%8A%A8%E5%AF%BC%E8%A1%A8%E6%89%93%E5%8C%85%E5%92%8C%E6%9E%84%E5%BB%BA) · [RevGame 的 AB 回写约定](AGENTS.md#最高交付规范)

### 3. RevMCP 和 RevGM 让 AI 进游戏验收

**RevMCP 是 AI 发现和调用当前游戏能力的接口，RevGM 是游戏注册开发调试命令的入口。** 例如「无尽/进入测试局」用现有游戏流程准备固定种子的隔离局，`endless.state` 可以读是否进局、切换是否结束、是否使用隔离数据。开发者通过 GM 面板，AI 通过 RevMCP，都能调用同名命令。新功能需要测试接口时，先找能复用的真实业务入口，再登记测试动作和可查的结果。 [怎样用 RevMCP 和 RevGM 测游戏](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-06-%E6%80%8E%E6%A0%B7%E8%AE%A9-Agent-%E7%94%A8-RevMCP-%E5%92%8C-RevGM-%E6%B5%8B%E6%B8%B8%E6%88%8F) · [RevMCP 命令与计划](RevGame_Client/UnityProject/Revolution.RevMCP/README.md)

1. **连到这一局。** 用 `rev_bind` 指定工程绝对路径，用 RevCLI 进入 Play（在 Unity 编辑器里运行游戏），再用 `rev_discover` 找当前游戏实际开放的命令、输入和查询。独立测试包使用其运行时桥连接实际实例。重编译或换实例后重新发现能力。
2. **准备现场，执行玩家动作。** 需要固定章节或存档时，先用对应的 RevGM 入口准备隔离局。验按钮时，通过 `ui.dump` 找当时的控件，再用 `ui.click` 走 Unity 的界面事件。测试落棋时沿项目的指针输入和棋盘交互入口推进。准备测试局和验证玩家操作各自都有回执。 [实际指针输入实现](RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Automation/Input/GamePointerInput.cs)
3. **每一步按实测判定。** 例如进第一章后，要查场景稳定、棋盘就绪、手牌和准备界面出现。点一张牌并落子后，要查实际占格和手牌数。`rev_call` 适合查一个动作，`rev_run` 可以把步骤串起来，用 `until` 轮询只读状态直到就绪，再用 `expect` 检查字段。已接单和已就绪是两个有各自证据的时刻。 [怎样让回归测试真的会判卷](https://github.com/Yokino337088/RevGame/wiki/AI%E8%87%AA%E5%8A%A8%E5%8C%96%E5%B7%A5%E4%BD%9C%E6%B5%81-05-%E6%80%8E%E6%A0%B7%E8%AE%A9%E5%9B%9E%E5%BD%92%E6%B5%8B%E8%AF%95%E7%9C%9F%E7%9A%84%E4%BC%9A%E5%88%A4%E5%8D%B7)
4. **退出后再核对一次。** 在计划的 `finally` 里恢复大厅和本次测试设置，检查实际场景和资源归属。失败也跑收尾，下一轮才能从干净的现场复测。第一章已有计划可参考真实 AB 下的首屏、场景往返、域退出与存档恢复。 [第一章交付计划](tools/automation/first-chapter-delivery.json) · [验收和清理细则](.codex/skills/revgame-development/references/project-acceptance.md)

想第一次让 AI 跑一条完整路线，可以把这句话交给它。

> 在 RevGame 原 Unity 工程的隔离 Play 局里，从大厅走玩家入口到第一章。等棋盘和手牌出现，使用真实输入落一张合法手牌，核对目标格和剩余手牌数量。最后返回大厅并验证清理。请记录运行的真实入口、实际回执，以及第一处失败发生在哪一步。

<a name="github-actions"></a>

## ☁️ GitHub Actions 能替团队做哪些事

GitHub Actions 会按仓库里的工作流文件，在服务器上运行指定的检查、构建和发布任务。对团队最有用的是，**别人拿到一个提交编号，也能查到这一版用过哪些资源、过了哪些检查、生成了什么包。** 平时开发者可以先专注修规则、调手感和走真实玩法，重复的编译、回归、分平台构建、验包和上传由流水线执行。RevGame 的定义都在 [.github/workflows](.github/workflows/) 下。 [从提交检查到全平台发布](https://github.com/Yokino337088/RevGame/wiki/%E4%BB%8E%E6%8F%90%E4%BA%A4%E6%A3%80%E6%9F%A5%E5%88%B0%E5%85%A8%E5%B9%B3%E5%8F%B0%E5%8F%91%E5%B8%83)

| 实际入口 | 它在 RevGame 帮开发者做什么 |
| --- | --- |
| [规范检查](.github/workflows/revgame-policy.yml) 和 [Unity 编译检查](.github/workflows/revgame-gameci-personal-smoke.yml) | 推送主分支或提交相应 PR 后运行。前者检查代码与资产、远征和围棋离线规则，以及 Windows 的决斗预测和围棋服务。后者用 Unity 导入启动场景并编译脚本。缺引用、规则断言或导入出错时，有各自的任务日志可查。 [远征回归实战](https://github.com/Yokino337088/RevGame/wiki/%E8%BF%9C%E5%BE%81%E5%9B%9E%E5%BD%92%E5%AE%9E%E6%88%98-%E4%BB%8EGitHub-Actions%E7%BA%A2%E7%81%AF%E6%9F%A5%E5%88%B0%E8%A7%84%E5%88%99) |
| [三端 AB 自动补齐](.github/workflows/revgame-asset-bundles.yml) 和 [Windows 决斗 DLL 同步](.github/workflows/revgame-native-windows.yml) | 比较源输入和已有产物。资源包缺失、损坏或过期时，用同一源码提交生成 Windows、Android、WebGL 的包并合验回写。原生内核有变化时编译 Windows DLL，并做 Linux 回放指纹对照。团队可以从实际回写提交取成品，少跑几轮重复构建。 |
| [Revolution 兼容性检查](.github/workflows/revgame-revolution-compatibility.yml) | 更新已导入的框架时，在干净工程里按 Unity 版本矩阵验证导入，及早发现包依赖和版本不兼容。 |
| 手动测试包 | 用选定的提交和目标平台 AB 构建 Player（可以独立启动的游戏）。[Windows 测试包](.github/workflows/revgame-gameci-test-windows.yml)、[Android 测试包](.github/workflows/revgame-gameci-test-android.yml)、[WebGL 测试包](.github/workflows/revgame-gameci-test-webgl.yml) 带自动化和帧时采样能力，方便拿到设备上复测。 |
| 手动正式包与验包 | [Windows 正式包](.github/workflows/revgame-gameci-personal-windows.yml)、[Android 正式包](.github/workflows/revgame-gameci-personal-android.yml) 和 WebGL 正式包先核对[同一提交的检查回执](.github/workflows/revgame-release-checks.yml)，复用 [GameCI 通用构建与验包](.github/workflows/revgame-gameci-personal-release.yml)。另有[独立的 Windows／Android IL2CPP 出包入口](.github/workflows/revgame-il2cpp-release.yml)。 [云端怎样打出游戏包](https://github.com/Yokino337088/RevGame/wiki/GitHub%E4%BA%91%E7%AB%AF%E6%80%8E%E6%A0%B7%E6%8A%8ARevGame%E6%89%93%E6%88%90%E6%B8%B8%E6%88%8F%E5%8C%85) |
| [WebGL 首屏观察](.github/workflows/revgame-webgl-browser-smoke.yml) 和 [Pages 发布](.github/workflows/revgame-gameci-personal-webgl.yml) | 云端浏览器打开本次 WebGL 成品，观察 Loader、Wasm、资源加载和大厅首屏，留下截图与日志。正式网页发布还会整理静态文件、部署并回读公网结果。 [WebGL 怎样发布到 GitHub Pages](https://github.com/Yokino337088/RevGame/wiki/WebGL%E6%AD%A3%E5%BC%8F%E5%8C%85%E6%80%8E%E6%A0%B7%E8%87%AA%E5%8A%A8%E5%8F%91%E5%B8%83%E5%88%B0GitHubPages) |
| [服务端出包](.github/workflows/revgame-server-publish.yml) 和 [全平台总出包](.github/workflows/revgame-bundle-release.yml) | 服务端复用[双平台构建与验收](.github/workflows/revgame-server-package.yml)，生成 Windows、Linux 自包含包，符合条件的服务端标签触发发布。全平台入口由用户手动启动，按同一提交并行构建三端正式包、三端测试包和双平台服务端包，核验通过后汇集到一个 Release。 [服务端出包到发布](https://github.com/Yokino337088/RevGame/wiki/%E6%9C%8D%E5%8A%A1%E7%AB%AF%E6%80%8E%E6%A0%B7%E4%BB%8E%E5%87%BA%E5%8C%85%E8%B5%B0%E5%88%B0%E6%AD%A3%E5%BC%8F%E5%8F%91%E5%B8%83) |

**值得把这些工作写进 Actions，是因为步骤和项目一起进入版本管理。** 新成员可以从仓库了解构建条件，定位失败时能看到哪一步失败、用的是哪一个提交。独立的平台任务可以并行，耗时的资源导入和 IL2CPP（把 C# 转成原生代码的构建后端）也可以按兼容条件复用缓存。发布前再核对该提交的检查结果与成品里的真实资源、签名和应用身份。这样开发者能把时间用在规则、手感和排查首个错误上，团队也有统一的复现与交付入口。 [用 GitHub Actions 做持续集成](https://docs.github.com/en/actions/get-started/understand-github-actions) · [完整工作流索引与排错](.codex/skills/revgame-development/references/github-actions.md)

<a name="getting-started"></a>

## 🏁 本地开始

```bash
git clone https://github.com/Yokino337088/RevGame.git
cd RevGame
```

1. 用 **Unity `2022.3.15f1c1`** 打开 `RevGame_Client/UnityProject/RevGame.Unity`，等导入和脚本编译完成。
2. 打开 `Assets/Scenes/StartScene.unity` 进入 Play，沿序章、教学和首页走到目标玩法。
3. 开发阶段可用编辑器直读资源。验证首帧白图、图集晚绑定或退场归还时，用真实 PC AB（游戏资源包）从冷启动走正式入口。安卓与网页实包用各自目标的 AB。 [资源迭代与验证](.codex/skills/revgame-development/references/unity-and-assets.md)

## 🔍 自动化怎么验

在 Codex 中打开仓库根目录，通过项目插件市场启用 `RevGame` 与 `Revolution`。项目市场清单固定了它们对应的发布提交。使用其它 MCP 客户端时，按 RevMCP 的配置样例指定工程和工具的绝对路径。第一次可以先让 AI 查询目标编辑器与命令，再尝试上面的第一章练习。 [项目插件清单](.agents/plugins/marketplace.json) · [插件安装与连接说明](https://github.com/Yokino337088/Revolution/blob/main/Plugin/README.md) · [RevMCP 使用说明](RevGame_Client/UnityProject/Revolution.RevMCP/README.md)

需要命令行时，使用 **Python 3.10+**，在仓库根目录运行下列命令。在线能力查询需要打开目标 Unity 编辑器。

```powershell
$gameProject = "RevGame_Client/UnityProject/RevGame.Unity"
$revCli = "RevGame_Client/UnityProject/Revolution.RevCLI/rev.py"

python $revCli --project $gameProject doctor
python $revCli --project $gameProject --mode live commands --live
# 熟悉某一类能力时，可以再按关键字筛选。
python $revCli --project $gameProject --mode live commands --live --query excel
```

想先查规则，可以用 **.NET 10 SDK** 执行远征和九路围棋的离线回归。控制台用真实源码和导表核对规则，画面、按钮命中和跨场景交接再用 Play 验。 [离线回归实战](https://github.com/Yokino337088/RevGame/wiki/%E8%BF%9C%E5%BE%81%E5%9B%9E%E5%BD%92%E5%AE%9E%E6%88%98-%E4%BB%8EGitHub-Actions%E7%BA%A2%E7%81%AF%E6%9F%A5%E5%88%B0%E8%A7%84%E5%88%99)

```powershell
dotnet run --project RevGame_Client/Tests/CombatAttackRegression/CombatAttackRegression.csproj -c Release
dotnet run --project tools/PvpRulesChecks/PvpRulesChecks.csproj -c Release
```

## 📁 代码与资料从哪儿找

| 目录 | 内容 |
| --- | --- |
| [Unity 工程](RevGame_Client/UnityProject/RevGame.Unity/) | `Assets/GameScripts` 放玩法和界面，`GameRes` 放资源，`GameShader` 放绘制实现，`Assets/Revolution` 是框架的导出快照。 |
| [RevGameCore](RevGame_Client/RevGameCore/) | 九路围棋决斗的原生内核、检查点与跨平台编译。 |
| [RevGame_Server](RevGame_Server/) | 基于 Fantasy 的连接、匹配与权威对局。配置、构建和部署指引在服务端 README。 |
| [策划案](RevGame_Client/策划案/) · [配置表](RevGame_Client/配置表/) | 查关卡与玩法意图、数值源表。剧情资源与运行端按项目入口查。 |
| [.github/workflows](.github/workflows/) | 规范、编译、规则回归、原生库与 AB 回写、游戏包构建、WebGL 和服务端发布。 |
| [项目 Wiki](https://github.com/Yokino337088/RevGame/wiki) · [项目 Skill](.codex/skills/revgame-development/SKILL.md) | Wiki 分立项、攻坚、构建和开发日志。项目 Skill 把做资源、调试和验收的人带到各自入口。 |

深入阅读可从 [新手代码导读](RevGame_Client/文档/架构/RevGame代码阅读指南-新手版.html)、[RevCLI 使用说明](RevGame_Client/UnityProject/Revolution.RevCLI/README.md) 和 [协作规范](AGENTS.md) 开始。旧版 README 里的早期回归数据、失败记录和鸦鸦待机验证可查阅 [历史 README](https://github.com/Yokino337088/RevGame/blob/262dcf11944c4519328f706db4a13e211081554a/README.md)。
