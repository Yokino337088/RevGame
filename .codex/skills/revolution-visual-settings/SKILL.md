---
name: revolution-visual-settings
description: 在 Revolution 或 RevGame 中接入和排查 RevVisualSettings、画面与特效设置、独立画质和特效档位、设备推荐与热保护、动态背景和震动开关、最高可用帧率与垂直同步。用于检查选项失效、偏好丢失和表现预算。普通 Shader 制作或单纯测帧耗时另走技术美术或性能技能。
---

# 画面清晰度与特效预算

按需查[切画质时辨认输入、暂停与画面重影](references/practice-output.md)。

先问清楚要改变哪一层。对齐玩家操作、两项生效值、消费预算的代码和实际画面。纯文档、查接口和查代码不启动 Unity。

## 先查入口与边界

1. 读目标仓库 AGENTS.md。查 `Runtime/RevModel/RevVisualSettings.cs` 和本项目的构造点、`SetDevice`、`Changed`、`Flush`、`Dispose`。框架改动回 Revolution 源仓库，项目通过正式包同步。插件只提供操作知识，不能替旧快照装上运行时。
2. 记录要保留的东西。固定相同种子、棋阵、章节、波次与操作，要求命中、伤害、危险预警、结算与输入位置不随预算变化。分开验证档位变化、设备保护，以及关闭再打开。退出要归还相机、材质参数与事件订阅，隔离验证不改正式键。
3. 框架提供设备偏好与解析，不推断硬件、不设置帧率、不直接控制渲染。设备识别、热状态、像素下限、对象池预约和提示优先级归宿主。查 [框架教程](https://github.com/Yokino337088/Revolution/wiki/画质与特效偏好如何跟随设备) 和 [项目实践](https://github.com/Yokino337088/RevGame/wiki/高清画面与低特效怎样一起生效)。

## 热状态和主线程余量

排查热机后提前准备变少时，先区分画质生效档、帧率请求与可选计算额度。RevGame 的 `GameBattleDeviceSettings.OptionalWorkLimitMs` 读取已有热状态，安卓未知上限 1ms，状态 0 或 1 上限 2ms，状态 2 上限 0.25ms，状态 3 及以上停工。`BeginAdaptiveFrame` 还会按迟帧和剩余时间收紧。禁止把临时上限写回玩家选择、逐帧查询原生热服务，或因停工推迟出手。核对工程实际版本，参考 [动态调度](https://github.com/Yokino337088/Revolution/wiki/怎样按帧负载和使用期限调度主线程任务)。

## 接入顺序

- 每个会话由一个宿主持有 `new RevVisualSettings(key, recommended, initial)`。正式设备用非空独立键，隔离和预览用空键。旧设置只作首次默认值。推荐和设备输入只取 Low、Medium、High，只有玩家选择允许 Auto。不要在每次开面板时重建模型。
- 首次绘制分别读 Recommended、Choice 与 Effective。玩家操作时以 Choice 为起点构造 RevVisualOptions 或调用 WithEnabled，提交一次 Set。面板订阅 Changed，true 表示偏好提交，false 表示有效值或上限变化。相同选择不重复通知。切勿在刷新控件时再提交偏好。
- 宿主调用 SetDevice(自动画质, 自动特效, 临时上限)。每项独立解析，最后分别受同一上限约束。恢复许可后重算，禁止把 Effective 回写给 Choice。恢复自动用 Set(default)，会重开四种表现，保留音量和同步选项。关闭面板解绑并 Flush，退出时由宿主 Dispose。
- 消费端读 Effective.Enabled 和 EffectBudget，普通效果先算在播与异步预约，改低后让既有关键反馈收尾。关闭数字也要消费旧回执，处理已借到的池对象。只减少装饰，保留技能预警。调整世界尺寸时检查 UI 的分辨率、命中坐标、切场和原生回退。
- 帧率请求交给显示服务。检查 Windows 主动选择的垂直同步、Android 同分辨率峰值与系统限制、浏览器调度。不要用全局质量档携带的同步值改写请求。观察慢帧的阈值不能当作帧率上限。

## RevGame 在哪里查

以项目 Assets/GameScripts 为根。先搜符号并核对本次提交，避免复制旧参数。

| 现象 | 先读 |
| --- | --- |
| 重开丢失，或暂停菜单震动不同步 | Services/Progression/GameDisplaySettings、UI/Panels/Lobby/AudioSettingsPart.Visuals、Services/Endless/EndlessService.BindVisualSettings。正式键 RevGame.Settings.Visual.v1 |
| 选择高清却显示均衡 | Bootstrap/Startup/GameBattleDeviceSettings 的 PublishVisuals 和 AllowedTier，区分硬件上限、热状态未知和真实过热。检查 fixedTest |
| 换档没有像素差 | GameManualWorldScale、GameAndroidBattlePixelTrial 和网页画布预算。复核短边、渲染管线、相机目标与实际尺寸 |
| 额度与帧率混淆 | View/Board/Feedback/BoardView.Feedback、View/Endless/EndlessArena.CombatFx 对照 GameFramePacing。核对普通弹道与专用弹道，自动档沿用平台策略 |

## 验收与交付

自动化断言和回归默认由 Actions 执行。本地按本轮明确委托范围操作。编辑态用项目 RevCLI，Play 业务走 RevMCP，先 rev_discover 确认实例再核对实际注册。在隔离会话的 finally 恢复原值并退出，正式会话不使用写入命令。

| 开发态 GM | 用途 |
| --- | --- |
| `画面/预算规则检查` | 框架，无参。内存模型核对去重、保护和恢复 |
| `画面/档位保存检查` | RevGame，无参。检查 16 种组合与帧率请求，临时键保存一组并读回，最后删键 |
| `画面/设置预算 3 1 12` | 仅隔离会话。画质和特效各取 0 自动、1 低、2 中、3 高。第三参数可省，默认 0，按关闭位求和，背景 1、数字 2、震动 4、闪光 8。示例为高清、低特效，关震动和闪光。双自动全开为 `画面/设置预算 0 0 0` |
| `测试包/设备状态` | RevGame，无参。同 game.device-optimization.state。对照 qualityChoice、effectsChoice、qualityEffective、effectsEffective、visualLimit、manualWorldScale、actualTargetFrameRate、vSyncCount |

只在实测后报告性能变化。独立比较清晰度与特效，记录设备、实际像素、同负载 FPS、P95、GPU 时间和热状态。没有数据时标出缺测。发布文档先读 [Wiki 技能](../revolution-wiki/SKILL.md)，遵守媒体禁用和证据来源要求。
