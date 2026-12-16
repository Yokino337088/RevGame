---
name: revolution-showtime
description: 在 Revolution 中编写、接入、热换和实测 ShowTime 的纯代码 2D／3D 演出。适用于角色、道具、镜头、待机、退场、动画、材质、粒子、前向帧、表情、交互预览卡片、三点布光、时域历史及用 RevCLI 或 MCP 做可复现的分镜验收。
---

# Revolution.ShowTime 纯代码演出

**本地自动化断言和回归按本轮明确委托执行。** 默认由 GitHub Actions 执行已配置的测试。本技能中的本地测试步骤用于用户委托的范围。 [框架最高开发规范](../revolution-framework/SKILL.md#最高开发规范)

先查本机目标工程是否已有 ShowTime 扩展和相应注册。技能可用不代表运行时已安装。缺少扩展时沿用现有演出入口，安装或更新依赖按用户授权和项目准入执行。

只控制演出拥有的场景对象和声音。业务流程用既有 FSM、RevScene、RevScope；视觉播放由 ShowTime 接管一份可归还的会话。已有导演系统也可以继续使用项目自己的正式运行路径。

1. 读目标 AGENTS.md，确定平台、玩家入口、最终构图、阶段与退出政策。若从既有展示移植，先看 [技术美术分镜和验证](../revolution-ta/references/showcase-production.md)。
2. 在加载期用 `RevShowTime.Create(...).Entrance(...).Idle(...).Exit(...).Build()` 缓存蓝图。段内秒数从零算，声明可并行。2D 选择 Sprite、正交尺寸或 CanvasGroup 参数；3D 选择本地变换、透视 FOV、实际动画和灯材质写入。避免同一 Animator 在同一时刻被另一个驱动器接管。
3. 用 `RevShowTime.Open(宿主)`、`RevShowTimeBindings.Set(槽名, 实物)` 和 `player.Play` 装配。多个实例共用蓝图，各持有自己的目标。普通属性轨换演员先验槽位再调用 `Play(新蓝图或原蓝图, 新绑定, keepPosition: true)`。宿主关闭时 `Dispose`，或把播放器交给 `RevScopeHandle.Own`。
4. 把 `Pause`、`Resume`、`Seek`、`Exit` 与 `Stop` 接给玩家实际入口。通知与声效用 `Cue`、`ScopedCue`、`Sound`，定位只重建该时刻的画面。回调需要自动清理时显式归还句柄。音频需要样本级精度时核对 DSP 排程，而非按动画帧号推算。
5. 开发态绑定 `RevShowTimeAutomation.Attach(player)` 并归还该注册对象。用户委托本地测试时，从在线目标发现 `showtime.state`、`showtime.control` 和 `演出/` GM。使用 [计划工具](scripts/showtime_plan.py) 生成样板验收序列，实际断言阶段、镜头、声源、换绑和退出。自定义工程沿玩家的正式入口准备播放器，并替换演示步骤。
6. 编译和已委托的真实 Play 走 [编辑器入口](../revolution-unity-editor/SKILL.md) 与 [验收流程](../revolution-ai-automation/SKILL.md)。记录目标工程、当前版本、样本和清理。确认正常与坏绑定都能回到预期状态，禁止用脚本写预期结果来造通过。

## 单一扩展的舞台接线

- 安装 ShowTime 0.2.0 后仍用同一个 `RevShowTime` 门面。先检查实际版本是否含 `Frame<T>` 和 `AttachStage`。按 [可选舞台能力](references/stage.md) 决定何时借卡片、接管灯位、留存颜色和重新绑定。
- 需要任意定位时优先用 `LightIntensity`、`LightColor`、`ShaderColor`、`BlendShape` 等属性轨。依赖上帧的项目解算用 `Frame<T>`，读取 `forwardOnly` 后才能决定能否定位。需要重采当前状态用 `showtime refresh`。
- 在 [RevCLI 与 GM 对照](references/automation.md) 查命令。为样板生成含失败收尾的计划可用 `python scripts/showtime_plan.py studio`，项目自身先发现实际被挂接的能力。按授权运行，不在正式包开放控制权限。

- [从零接入与常见故障](references/quickstart.md)
- [命令、阶段和测试边界](references/automation.md)
- [完整使用说明](https://github.com/Yokino337088/Revolution/blob/main/Revolution.Document/演出系统/演出系统使用说明.md)
