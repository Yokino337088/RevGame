# RevShader 参数绑定开发规范

当游戏状态需要改变一个 Renderer 的 Shader 参数时，让表现宿主持有绑定或缓冲。先查目标 Shader 的属性名、存储类型、默认值和取样空间，并确认同一绘制目标当前由谁写入。

| 场景 | 用法 |
| --- | --- |
| 新人接一个对象或一次模型订阅 | `RevShader.Bind(renderer)`，写 `Parameters` 后 `Apply()`，或用 `Follow(view, Project)` |
| 同一 Shader 的大量特效和高频表现 | 准备一个 `RevShaderBlock`，按对象填好整组参数后 `ApplyTo(renderer)`。更换参数组合时 `Clear()` |
| 已有一份专用 UI 材质 | 用同一组 `RevShader.Id` 缓存属性号，由当前 UI 宿主提交 |
| UI 需要从共享模板分出自己的材质 | 装配时 `RevShader.OwnMaterial(template)` 一次。先恢复 Canvas 引用，再释放克隆 |
| 材质第一个槽要独立覆盖 | `RevShader.Bind(renderer, 0)`，只在接管时核对实际材质数和原有覆盖 |

## 生命周期和热路径

- 属性号在字段上缓存。可序列化名称在装配时换成 ID。Float/Range 用 `SetFloat`，ShaderLab Integer 用 `SetInteger`，需要颜色语义用 `SetColor`，UV 与通道数据用 `SetVector`。
- 缓冲可以直接声明在字段里，原生参数块在主线程首次实际读写时创建。每个参数槽约定单个写入者。一个绑定可接多个业务输入，最终由同一投影填写完整参数。绑定期内由该宿主统一提交和恢复。材质槽的覆盖优先于 Renderer 级覆盖，独立槽接管时继承其有效初值。
- 同一 tick 写完再提交一次。批量特效复用已有块。把字典分配、名称解析、材质克隆、监听登记和原值抓取放到装配期。
- `Follow` 读同一份 RevModel 已提交快照，立即投影初值，变化才重投影。投影只写表现数据，范围约束仍由业务决定。纯事件可继续用已有 RevEvent，由表现 owner 在回调里提交。解除绑定时退订、恢复覆盖，再归还资源。
- 使用对象池时，在出池建立绑定、回池归还，或由池的统一写入方调用 `RevShader.ClearOverrides`。使用 RevScope 时可用 `scope.Own(RevShader.Bind(renderer))`。素材、纹理、AB 和材质模板仍由业务资源所有者管理。
- 在 URP/HDRP 中，MaterialPropertyBlock 会影响 SRP Batcher 的可用性。大量对象对照实际批次和整帧。Shader 关键字、Pass 选择、混合和深度写入来自项目材质及渲染配置。

## 验收

先在实际目标查属性值和渲染层，再用固定输入检查可见变化、共享对象隔离、重复状态、退出恢复和真机兼容。改资产时检查实际平台包。实际帧率和 GPU 计时使用目标环境和固定负载。

框架演示在 `RevAutomationDemo` 的开发态 Play 中运行 `Shader演示/上色 0.85`、`Shader演示/还原`、`Shader演示/清理`。RevMCP 可发现同名 GM 和 `demo.shader.state`，核对 `publishedLevel`、`marker`、`rightUnchanged` 和退出后的 `active=false`。

[单 Renderer 与模型联动 C# 模板](../templates/RevShaderFloatView.cs.txt) · [模块使用说明](https://github.com/Yokino337088/Revolution/blob/main/Revolution.Document/着色参数/RevShader使用说明.md) · [架构解析](https://github.com/Yokino337088/Revolution/blob/main/Revolution.Document/着色参数/RevShader架构解析.md)
