# RevGame GM 指令速查

按需求选下面的完整名字，再进入本次已绑定的 RevMCP 会话。GM（开发测试命令）使用 `target: "gm"`，结构化动作使用 `target: "game"`。表里的 `arg0` 对应 GM 面板第一栏，以此类推，`{}` 表示无参数。

## 手动更新与缓存维护

大厅空闲时使用。打开设置或进入游戏不联网。诊断按需读取，不在 Update 调用。

| 操作 | 命令示例 | 观察 |
|---|---|---|
| 看整版 | `热更新/当前版本`、`热更新/资源目录`、`热更新/核心资源状态` | 平台、渠道、V2 身份与核心数量 |
| 找实际文件 | `热更新/资源覆盖列表`、`热更新/资源详情 ui_loading`、`热更新/资源来源 ui_lobby`、`热更新/资源依赖 ui_loading` | 包名、内置或本机覆盖、同版传递依赖 |
| 手动检查 | `热更新/检查更新` 完成后 `热更新/更新明细 1` | 比较代码、核心和已装组，不自动下载 |
| 已获授权后下载 | `热更新/下载更新` 或 `热更新/取消下载`，完成后可 `热更新/取消待更新` | 不在本局换资源，重启后验证实际效果 |
| 手动修复 | `热更新/检查修复`、`热更新/修复明细 1`，确认后 `热更新/修复当前资源` | 检查只核本机，修复仅针对当前目录已需要的对象 |
| 磁盘 | `热更新/缓存统计`，经用户确认才 `热更新/清理历史缓存` | 保护当前、回退、共享与续传文件 |
| 恢复 | `热更新/更新记录`、`热更新/回退版本`、`热更新/恢复内置版本` | 下次启动决定整版。若进不了大厅，从独立启动保障页恢复 |

## 先找哪一项

| 你想做什么 | 使用入口 | 参数与通过信号 |
| --- | --- | --- |
| 现在在哪个页面，有没有隔离，读条能否操作 | GM `RevGame/状态快照`，或动作 `game.snapshot` | `{}`。看 `screen`、`isolated`、`ready` 和 `error`。同场景切页再查 menuReady 和实际卡片 |
| 等当前实际界面可操作 | GM `RevGame/等待就绪`，或 `game.wait-ready` | GM 无参，默认 15 秒。动作可传 `{"screen":"LevelSelect","timeoutSeconds":18}`，核对实际卡片和 supported。等待不负责开页 |
| 验证低内存归还与重新开页 | GM `RevGame/菜单资源回收`，或 `game.menu-trim` | 仅编辑器隔离就绪首页，无参。在 game.lifetime.state 核对 menuAssetCount 回到 0，再切页检查原有图集路径与实际画面 |
| 读取当前脚本域的回调风险计数 | GM `RevGame/生命周期状态` 或 `game.lifetime.state` | 无参。对照同一脚本域内的差值，正常回池不计入拒绝 |
| 检查旧借用、归还重入与提前结案 | GM `RevGame/生命周期检查` 或 `game.lifetime.check` | 无参。应为 reuse、released、reentry 均真，oldPublications 为 0，cleaned 为 1。仅临时池 |
| 连接失效到 Poll 之前的迟到消息 | GM `RevGame/断线迟到推送` 或 `pvp.late-push` | 仅 Editor，本机 127.0.0.1 端口 24279 启动独立 KCP Gate，空闲大厅执行。before 与 after 均为 1，核对 socketNotified、deferred、sameSession |
| 无尽 Boss 图集与配置异常恢复 | GM `RevGame/领主外观失败一次`、`RevGame/领主外观状态` 或 `endless.art-fault`、`endless.art-state` | Editor 无尽隔离局、无现存领主，先置位再用 endless.boss-spawn 传 {"chapter":1}。等第二次同章请求绑定成功，退出回大厅 |
| 大厅限时验收选关，断线后自动收尾 | GM `RevGame/限时选关 30`，提前结束用 `RevGame/释放选关 <编号>` | 秒数 2 至 120，默认 30。保存首次返回的编号，只对仍归本次持有的页面生效。[可执行计划](../../../../tools/automation/menu-recovery.json) |
| 章节列表、哪个回合是 Boss、棋子类型 | GM `RevGame/章回目录` | `{}`。本表基准为六章，每章第 10 回合是 Boss |
| 正常从大厅进选关和已解锁章节 | GM `RevGame/打开选关`、`RevGame/进入战斗` | 进入战斗传 `{"arg0":3}`。等快照进入 Battle 且可操作 |
| 直达第三章第一回合，或跳到指定章回 | GM `RevGame/跳转章回` | 隔离测试。例 `{"arg0":3,"arg1":1}`。接单后读就绪 |
| 旧 Boss 自动化入口 | GM `RevGame/Boss准备 3` | 从大厅、普通回合或其他章执行一次，直接进入第三章 Boss 备战，接单返回 loading。只观察请使用 `RevGame/章回就绪 3 10`。继续调用动作会给空盘布置两枚测试棋并开战，ready 专指已开战。[跨章回归计划](../../../../tools/automation/boss-chapter-routing.json) |
| 验收场景保持当前章节 | GM `RevGame/载入验收场景 boss` | boss 和 reward 进入本章 Boss 回合；round10 是历史名称，进入本章最后一个普通回合，可用 `RevGame/跳过`。blocked-next 仍限隔离第一章。 |
| 直达某一章 Boss，先留在布阵 | GM `RevGame/进入Boss关卡` | 隔离测试。例 `{"arg0":6}`。随后核对第 10 回合 |
| 目标章回真能操作了吗 | GM `RevGame/章回就绪`，或动作 `campaign.round.ready` | GM 传章、回合。动作例 `{"chapter":6,"round":10}`。读实际 `ready`、章回和错误 |
| 固定本次测试的抽牌和敌阵 | GM `RevGame/固定测试种子` | 隔离大厅内传整数 `arg0`。换章前按该用例设置 |
| Boss 开战前摆 20 枚一星弓箭手 | GM `RevGame/Boss布置20弓箭手` | `{}`。隔离 Boss 准备阶段、己方空盘。回读 20 枚 `Archer` 且仍在 Prepare |
| 上六张弓箭手后直接开战 | GM `RevGame/六弓箭手开战` | `{}`。隔离正常准备阶段、六张手牌和六次额度，用满手牌并开战 |
| 只给攻击加 50% | GM `RevGame/属性设置`，再 `RevGame/属性查询` | `{"arg0":50,"arg1":0,"arg2":0,"arg3":0}`，依次攻击、攻速、防御、生命。结束用 `RevGame/属性清除` |
| 看手牌、阵容、敌人或 Boss 血量 | 动作 `campaign.board`，或 GM `RevGame/手牌`、`RevGame/棋子` | `{}`。分辨实际己方数量、活棋、敌方主将身份和 HP |
| 定一张牌，找合法落点，真正落子 | GM `RevGame/指定手牌`、动作 `campaign.card.legal`、GM `RevGame/落子` | 替牌参数是原牌编号、棋种、星级。动作传返回的新 `cardId`。落子参数依次牌编号、X、Y |
| 走正常开战、结算继续、选奖励 | GM `RevGame/开始战斗`、`RevGame/下一回合`、`RevGame/选奖励` | 前两条 `{}`。选奖励传 `arg0` 为 0 至 2；回读阶段或奖励结果 |
| 湖面或冰面有没有生效，当前烘焙和纹理是什么 | 动作 `game.performance.background`，或 GM `测试/性能/game.performance.background` | `{}`。看 `available`、`bakeEnabled`、`flowDistance`、`iceUnderlay`。字段随运行包版本 |
| 背景用实时和预烘做同一帧对拍 | 动作 `game.performance.background-bake` | 在已就绪隔离性能交火中，例 `{"enabled":true,"previewSeconds":10}`。`-1` 表示正常播放。退场走 `game.performance.cleanup` |
| 网页平均 FPS、P95、最长帧 | 动作 `web.frames.start`、`web.frames.stop` | Revolution Edge 前台可见页。起停之间固定尺寸和玩法阶段，读取 `valid`。异常用 `web.frames.cancel` |
| 只读网页视口、DPR 或游戏设备档 | 动作 `web.viewport`、GM `测试包/设备状态` | `{}`。对照可见性与设备档，实际绘制尺寸从采帧回执读 |
| 主线程调度策略 | 开发诊断 GM `性能/调度自检`，无参数 | 独立实例预期 passed 为真、trace 为 123，检查迟帧、顺序、过期与异常收尾。自动关闭独立窗口，不代表游戏性能 |
| 最近的完整派发 | GM `性能/分片状态`，无参数 | `dispatchFrame` 可能早于读取帧 `frame`。看同一批的 offered、dispatchSteps、dispatchMs、limitMs、peakBlockMs、overruns、longestWait、missed、invalidated。未派发不能补造零样本 |
| 整队、领主覆盖、完整排名、回放前缀 | 编辑器 GM `性能/分片状态`，无参数 | 远征查 formationBlocks / formationUsed / formationPartial / formationExpired，无尽查 coverageRows / marchDeferred / marchUsed / marchImmediate / marchRejected，围棋查 searchWidth / lastSearchNeededTail / rankUses / replayFrames。比较同盘原路径、零余量、作废和补算，退出按原玩法清理 |
| 冷首击、零预热、提前开战 | 隔离大厅 GM `性能/首战开始 -1 0`，再进普通远征或炎环阵 | 首参 -1 默认，11 或 0 限制无尽布阵时借用量，第二参为夹具额外停留帧数（0–180）。首击后 `性能/首战结果` 看 done、load、setup、lead、hit、tick、feedback、held 和 peak；finally 执行 `性能/首战清理` 并回大厅 |
| 遇到周期性停顿 | GM `性能/编辑器心跳`，无参数 | 读最近一次主线程准备和上一笔后台写盘，配合 `runtime.frame-budget.state` 的 `loopTiming`，两者不能相加 |
| 无尽弹道等时对照 | GM `性能/齐射画面对照`，无参数 | 在隔离 Editor 无尽就绪后核对三对弹道的三个图层、四个时刻与独立退场。另用 `mathab.start` 的 `referenceFx` 切换计时。回大厅检查 `性能/分片状态` 的 `volleyHeld=0` |
| 无尽当帧反馈与备用 | `测试/无尽/endless.feedback` 无参数 | 按 sampleFrame 与 arena.feedbackFrame 对照三组 Written / Read 序号。看 ringOverwritten、textPeak、refilled、labelFormats、spatialBuilds，退场查 volleyHeld |
| 无尽空间桶 | `测试/无尽/endless.ecs-rules` 无参数 | 隔离检查死亡链头过滤、复活、跨桶与外场，临时世界不能污染玩家存档 |
| 行军阻挡行与固定步准备 | `测试/无尽/endless.march-blockers-check` 无参数 | 对照逐格、行预读、同一行重复请求与移动作废。只预备候选，当前槽复核存活与半格边界 |
| 成本历史与真实采用 | 编辑器 `性能/分片状态` 无参数 | 按 formation / march 前缀区分 P95Ms、RecentFit、Risk、Probe、AcceptedBatches、DiscardedBatches。blockerSteps 只计领取。检查换回合或重开后历史清空 |
| 从大厅开无尽隔离局 | GM `无尽/选择棋阵测试局`，或动作 `endless.enter` | GM 的 `arg0` 或动作的 `formation` 是 0 弩雨、1 炎环、2 守眼 |
| 无尽当前阶段、背景时钟、开始或暂停 | 动作 `endless.state`、`endless.backdrop`；GM `无尽/开始迎战`、`无尽/暂停或继续` | `{}`。背景查询对应 `无尽/背景状态`。暂停是切换动作，先读阶段再用 |
| 无尽领主换景和棋盘同步 | 从大厅执行 `无尽/选择棋阵测试局 0`，就绪后执行 `测试/无尽/endless.boss-reward`。编辑器要看逐帧画面时可直接执行 `无尽/换景连拍`，对应 `endless.crossing-capture` | 两个触发入口均无参数，每次都会在隔离局发放一次领主奖励。用 `无尽/背景状态` 查 `arena` 中的 `bossKills`、`stage`、`curtain`、`land` 和 `gridTo`。平时为 `idle`，主题 0 麦田、1 荒野、2 浅海。连拍另看 `captureDirectory` 与实际文件。结束用 `RevGame/返回主界面` |
| 围棋对战局面或剧情卡在哪 | GM `围棋对战/状态`、`剧情/状态` | `{}`。AI 需要结构化结果时用 `pvp.state`、`story.state` |
| 远征领奖换章时查消散进度与接续对白 | GM `测试/剧情/story.chapter-passage`，或动作 `story.chapter-passage` | `{}`。各周目领奖后都先转场，核对 `target`、`progress`、`background` 和 `surface`。揭幕时 `storyPlaying=false`、`blocked=true`。目标章未通关或已开启重放时 `storyPending=true`，揭幕后 `active=false`、`storyPlaying=true`，`episode` 对应目标章。已通关且关闭重放时 `storyPending=false`，揭幕后直接等 `campaign.round.ready`。 |
| 在远征棋盘手动播放章间消散 | GM `远征/预览章节转场`、`远征/停止转场预览` | 预览例 `{"arg0":3,"arg1":4}`。目标填 0 自动取下一章，第六章回看第一章。时长 0.5～10 秒，默认 2.55 秒。画面停留一秒后恢复当前章，停止命令无参数。查 `story.chapter-passage` 的 `preview`、`revealing` 和 `error`。 |
| 远征首回合按通关状态播放对白 | GM `测试/剧情/story.campaign-preferences-check`，或动作 `story.campaign-preferences-check` | `{}`。开发态用临时键核对 `success`、`unclearedPassageBothSettings`、`clearedPassageBothSettings`、`unclearedRoundOnePlays`、`clearedRoundOneSkips`、`roundTwoSkips` 和 `replayPersists`，完成清除键。章间交接用 `story.state` 区分正在播放的篇章和当前战斗章。 |
| 网页与 Windows 或安卓单边搜索 | 两端先用 `围棋对战/局域网`，空闲端用 `围棋对战/临时接收邀请`，另一端用 `围棋对战/搜索设备`、`围棋对战/附近设备` | 昵称分别传 `{"arg0":"白棋"}`、`{"arg0":"黑棋"}`。临时监听动作 `pvp.lan-listen` 传 `{"nickname":"白棋"}`，只在没有监听时使用。读 `pvp.state` 的 `lanBridgeReady` 和 `lanSearching`，仅搜索端为主动。用 `围棋对战/邀请设备` 传首参设备 ID，对端用 `围棋对战/处理邀请` 传首参 `true`，两端核对 `lanViaBridge` 和 `connected`。结束后返回主界面 |
| 直接约战和切回围棋 | 局域网页用 `围棋对战/决斗模式邀请 棋友甲`、`围棋对战/附近设备`、`围棋对战/邀请设备 1`，对端 `围棋对战/处理邀请 true` | 选择模式只搜索。通过 `围棋对战/状态` 核对发起方 `lanSearchDuel`、对端 `incomingDuel`，接受后双方 `duelId` 相同且非空，`hasGoBoard=false`。未接受时用 `围棋对战/搜索设备 棋友甲` 撤回并重搜围棋，等新行出现再邀请。拒绝用 `围棋对战/处理邀请 false`，主动撤回用 `围棋对战/取消邀请`，离场用 `围棋对战/返回大厅`。网页跨端决斗须使用新版桥。 |
| 双端决斗直达与清理 | 空闲 PvP 菜单用 `围棋对战/决斗邀请回归`，轮询 `围棋对战/决斗邀请回归状态` | 均无参数。隔离双端依次决斗、围棋、决斗重搜，拒绝后重邀，检查没有创建棋盘、两席选角、就绪、首次命中和同帧指纹。等 `complete`、`passed`、`cleaned` 均为真。提前停止用 `测试/围棋/pvp.test-cleanup`。 |
| 决斗打击反馈 | 新开本地人机决斗后用 `测试/决斗/pvp.duel-arena-check`、`测试/决斗/pvp.duel-arena-state`。可见回环双端局用 `围棋对战/鸦印准备`、`围棋对战/鸦印连招`、`围棋对战/鸦印结果` | 均无参数。空挥不触发命中。可见回环从空闲 PvP 菜单经 `测试/决斗/pvp.duel-prediction-view-check` 建立，完成选角并等待就绪。准备状态为 `ready` 后连招。用 `围棋对战/决斗状态` 分别核对 `contactActions` 和 `contactMask` 均为 63，音效开启时再查 `layeredHits`。结束用 `测试/围棋/pvp.test-cleanup` 和 `围棋对战/返回大厅`。 |
| 决斗六连动图 | Editor 在上述可见回环局准备到 `ready` 后，执行 `围棋对战/鸦印录制`，轮询 `围棋对战/鸦印录制状态`，均无参数 | 进入 Play 前用项目 RevCLI 的 `editor.wiki-view` 准备 1920×1080。录制命令本身会点击六招。等 `stage=passed` 且 `pending=0`，核对 `围棋对战/鸦印结果` 的 `detonated` 及 `围棋对战/决斗状态` 的 `hudComboPeak=6`、`secondHealth=193`。返回的 `directory` 下有编号 PNG 和实采时间轴 `frames.json`，由 RevMCP 的 `wiki.gif` 编码。沿上行清理后退出 Play，恢复原 Game View。 |
| 核对六连的声画卡点 | 同一次 `围棋对战/鸦印录制状态` 的 `cueCount` 与目录下的 `frames.json` | 开启游戏音效和闪光时，完整六连有 6 次起手、6 次命中、响指、破印回响和落地金环共 15 个节点。`cues` 保存实际首帧与音源采样，`cursorValid` 为真时看 `cursorDeltaMs`，正值代表画面落后。用 `framing` 核对两席位置、倍率和原画，用 `renderSync` 追查音频块与显示帧。音源游标反映游戏内时序，扬声器延时需要另测。 |
| 异步任务是否结束或取消 | GM `测试/跨帧状态`、`测试/取消跨帧` | 收到接单回执后等 `done=true`，再核对 `success` 和 `result` |
| 结束测试回大厅 | GM `RevGame/返回主界面` | `{}`。流程接单后等 `game.snapshot` 的 `screen=Home` 且 `ready=true` |

## 怎样省查询

1. 第一次连接实际实例、切换包或标签文档、域重载，或表中没有明确命令时用 `rev_discover`。用 `target` 加完整名字的辨识词和小 `limit` 核对。相同实例已经核过，命中本表且知道参数，就直接用完整名 `rev_call`。显式搜索可以省，RevMCP 内置的实时校验照常执行。
2. 同一实例的多步测试优先用一份 `rev_run`，把只读等待、后置断言和 `finally` 清理写在一起。页面重绑、场景就绪、修改局面和性能窗口结束仍要看当前回执。`until` 只用于已注册为只读的动作。
3. 如果提示动作没注册、参数错或运行态不符，只重新发现这个名字，先核对页面或包版本、隔离开关和阶段。不要用旧目录替已连接实例决定权限，也不要重放结果未知的变更。

例如「直达六章 Boss，20 弓箭手、攻击加 50%，开始计帧」可以先按表写下所有名字。等 `campaign.round.ready`，用 `campaign.board` 确认精确阵容并读回强化，再开始帧采样和正常开战。Boss 自然死亡及结算从实际盘面和快照断言，出错后先清理采样。

## 维护与耗时边界

新增或调整高频 GM 时同步更新对应意图、完整名字、参数、可运行环境和读回条件。常规注册查 `GameGmCommands*.cs`，动态 `测试/玩法组/action` 查 `GameGmCommands.TestActions.cs`，业务动作查相关模块的 `RevRuntimeAutomation.Register`。低频命令仍按实时目录定位，保持表小而好找。

速查表减少人工或 AI 为猜名称另外发出的查找请求。当前桥接实现中，单次游戏/GM 调用仍会发现实时能力，用于校验注册、参数及权限。同一文档上的 `rev_run` 则复用计划已经取得的目录，重新绑定网页会刷新检查点。

用当前 RevMCP 调度器做了 5 次同实例 GM 的离线对照，替换的只有传输端回执。每步先搜再执行、直接调用、合成一份计划，分别发起 **10、5、1 次能力查询**，三组均执行了 5 次 GM。这个对照只统计请求次数，实际耗时还受 Edge 桥接、地图加载和游戏等待影响。

## RevPatch 增量热更新

仅适用于有内置基线的 Windows 或 Android 客户端。命令由开发态 GM 登记，普通编辑器可编译、观察目录和测量，不能把编辑器当作已安装的 Player。GM 在大厅空闲时使用，跨帧完成请读 `热更新/当前版本` 中 busy=False、pending 和提示，不以接单作成功。

| 命令 | 参数及用法 |
|---|---|
| `热更新/当前版本`、`热更新/检查更新`、`热更新/下载更新` | 无参。先检查缺口再确认下载，完成后重启生效 |
| `热更新/取消下载`、`热更新/取消待更新` | 无参。分别停止在途请求、撤销待重启选择，不删除玩家存档 |
| `热更新/补丁列表`、`热更新/补丁详情 Endless.OpeningOrder` | 列表无参。详情参数为稳定 ID，查看内置、AOT 或解释路径 |
| `热更新/执行统计`、`热更新/性能对照 8192` | 统计默认只读，传 1 开、0 关，诊断后关掉。对照参数为每批次数 1024 至 65536，默认 8192。示例不授予真实热点接入资格 |
| `热更新/更新记录`、`热更新/回退版本`、`热更新/恢复内置版本` | 无参。查看记录或安排下次启动版本，回退不降低远端防重放批次 |
| `热更新/快速预览 192.168.1.20 8765`、`热更新/确认预览` | 仅原生测试包，地址为电脑私网 IPv4，端口默认 8765。关闭设置后试用，重开对应页，确认才保留；未确认退出会回退 |

完整范围见[增量热更新边界](revpatch.md)。
