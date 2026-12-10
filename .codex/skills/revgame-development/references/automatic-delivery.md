# RevGame 自动交付接入

- 场景由 GameFlow 提供当前玩法、目标场景、首屏就绪条件和业务提交回调，框架执行遮挡、预热租约、场景与就绪阶段、回收及终态发布。过场留在流程宿主，第一章返回时保留此前入场请求的资源退域快照。
- GameBootstrap 声明常驻服务依赖，GameFlow 声明冷启动配置表和规则校验。配置快照就绪才进入实际玩法，启动失败按本次加载归属释放。
- PvP 的房间快照用于标题、棋手显示和停一手、确认数子、重连的共同许可。回包仍由 PvpService 核对实际连接。关窗后组件不再写原面板。
- 无尽存档与纪录使用 RevFileSave，继续读取现有格式和备份。音量、桌面显示、积分、剧情及收藏进度通过 RevModel 管理运行态，继续读取原有 PlayerPrefs 键。音量和积分走延迟检查点，进度即时记账，桌面显示在明确检查点保存。设置页和大厅通过只读视图更新。
- 设置内容用 `AudioSettingsPart`，从现有设置资源键加载，由首页、选关或当前玩法面板持有。返回先交给打开的 Part，宿主退场同步归还租约。
- 无尽 HUD 在已有 `modal` 节点装配 `EndlessRunModalPart`，各阶段只交付标题、按钮文案和可用操作。Part 用 `NotifyHost()` 转发点击，规则、确认和保存由 HUD 和服务处理。
- 战斗教学的步骤和提示随实际战斗域创建与回收。隔离 Play 选择独立的进度和音量模型。需要观察、存档或复用相同接线时，先查 [RevModel 开发规范](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-framework/references/revmodel.md)。
- Editor 在相同 BuildTarget 下运行资源预检、实际资源归属检查和 `ui.binding-check`。复用包使用已存在的正式资源键，玩家可用性以真实 AB 冷启动检查为准。
- `tools/automation/first-chapter-delivery.json` 是已有真实断言与复位入口组成的项目计划。用户明确委托本地运行时，可在原工程 Play 的空闲大厅传给 `rev_run`，或由 `ship --verified --target StandaloneWindows64 --no-ab --verify-plan tools/automation/first-chapter-delivery.json` 管理编译、Play 与收尾。需要新版 AB 时，先完成源码和源资产预检、推送并核对 [GitHub Actions 的实际回写](gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)，再用回写的 PC 包并核对加载模式。
- RevGame 按单机发行形态使用随包 AB。框架同步以项目实际依赖为准，RevHotUpdate 仅由明确需要 CDN 资源热更新的项目接入。
