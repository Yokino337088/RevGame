# 少往返与性能诊断

## 连接

编辑器操作优先 RevCLI 常驻服务：`connect` 一次（内含 `daemon start`），之后 `rev.py ...` 只做一次本机转发。服务发现 CLI 代码或动作清单更新后会自动退出，该次调用转本地执行，下次 `connect` 再起新服务。同一工程、只读 `editor.status`、15 轮交替取样的中位数：无常驻 329ms，常驻 201ms，`curl` 直连 `/call` 130ms；`rev.cmd` 390ms 和 `py -3.13` 启动器 278ms 反而更慢，不要用。数字是单机一次测量，换环境需用 `tests/benchmark_daemon.py` 复测。

更新 Unity 桥后 `editor wait` 等编译完成、重新查契约。运行时 GM 用 `game` 命令直连；用 MCP 时，更新 Python 服务后重启该 MCP 会话。安装路径和解释器由用户/项目配置决定，不改其他工具的登录凭据。

Editor 桥支持合并提交与短等待时，短动作可以随 POST 直接返回终态，再单独确认领取。长动作超过短等待期限后，客户端用原 ID 继续查询。每段等待最多一秒，可取消的 MCP 调用最多 250ms。声明长连接能力的桥可在同一线程内复用 TCP，响应读完才继续发送；断线后丢弃连接，只查询原 ID。旧桥兼容原调用方式，HTTP 动作需要的临时文件使用系统临时目录。

设计对照采用 MCP Python SDK 在 POST 原通道交付 JSON 结果的做法，以及 urllib3 读完响应再复用连接、遇到 I/O 错误就丢弃连接的约束。Unity 对象仍通过 Editor Update 串行执行，HTTP 内存队列不必等兼容文件桥的目录扫描间隔。回执缓存借鉴 ttlcache 分离查找索引和过期顺序的设计，分别维护去重身份和可回收回执。 [MCP Python SDK](https://github.com/modelcontextprotocol/python-sdk/blob/main/src/mcp/server/streamable_http.py) · [urllib3 连接生命周期](https://github.com/urllib3/urllib3/blob/main/notes/connection-lifecycle.md) · [Coplay Unity MCP 主线程调度](https://github.com/CoplayDev/unity-mcp/pull/443) · [ttlcache 过期索引](https://github.com/jellydator/ttlcache/blob/v3/cache.go)

服务支持 `--compact-tools` 时可只暴露 `rev_discover`、`rev_call`、`rev_run` 三个稳定工具。此模式仅缩小 tools/list，不删除真实能力；先按关键词发现，拿返回的 ID、keys/inputSchema，再用 rev_call。旧版本不支持时省略该选项。

```text
python Revolution.RevMCP/rev_mcp.py --project RevolutionFrameWork_Unity --compact-tools serve
```

以上是仓库根目录下的 AI/CI 参考，不要求用户手敲。MCP 客户端路径确需固定时用占位符并明确工作目录。

## 查询与批量

- `rev_discover` 空参数完整发现；新版支持 `target/query/offset/limit`。显式发现不缓存结果，返回 unavailable 必须保留，不把离线清单当真实注册。
- Editor、game 和 GM 调用只查对应的能力目录；计划按步骤目标获取目录。Editor 目录在同会话和同脚本域中复用最多两秒。Editor Play 的 game 与 GM 共用带版本的注册表快照，业务执行前先核对版本。业务 get/state 每次真实执行。
- CLI/Player 会话操作不需要先查询 Unity 编辑器；GM/game 仍按真实本局注册表校验。
- `batch.call` 最多 64 步，默认遇错停止。用 `payload` 写结构化参数，通过 `{"$ref":"前序ID#/data/字段"}` 串接同帧结果。步骤可加 `expect`，回执提供各步 `elapsedMs`。用 `batch call --validate-only` 只检查结构。每步仍过参数和确认校验，跨帧、Play、编译及构建保持独立。
- 排查单个 UI 控件用 `ui.layout` 一次读取锚点、父链、CanvasGroup、Canvas 排序及实际纹理，Prefab Mode 使用当前实例 ID。投影只描述几何，业务点击用实际射线和运行时入口验证。
- Play 中查遮挡用 `ui.raycast` 返回 EventSystem 命中顺序和点击接收者。可以指定控件中心或屏幕点。先观察命中，再决定是否执行点击。
- 长任务可用 `call <动作> --detach` 提交，使用返回的 ID 执行 `job <ID> --wait`，或加 `--cancel` 请求取消。客户端等待超时后可继续查原 ID，首次领取终态后立即删除临时回执。若 Editor 会话变化或回执过期，先核对业务状态。
- 验证脚本域重载时，在编辑态调用 `editor.reload-domain`。若关闭了自动刷新，再使用 `editor.refresh` 让 Unity 处理已排队的重载。以心跳中原会话不变且 `domainId` 变化为准，再使用原工单 ID 领取已执行的结果。
- `rev_run` 保留跨帧等待、状态断言和 finally；不可为了省往返改成 batch 或并发变更。

## 证据与活动日志

普通查询和计划直接返回结果。活动日志在现有有界账本查看。用户明确要求报告时，按指定文档路径使用本次必要画面生成 HTML。

RevMCP 把已脱敏的 Agent 活动放入有界队列，业务线程可以立即继续。独立发送线程最多合并 8 条同一订阅的事件，短批次最多等 10 ms。旧桥使用原有单条 HTTP 路由，发送仍在后台。队列堵塞时优先保留新事件，失败的批次不重放。会话关闭时给后台队列有限的收尾时间。

新桥使用 Editor 会话、脚本域和窗口订阅编号确认活动的接收方。`Running` 和终态使用同一活动 ID，窗口更新原有行。需要验证实时性时，通过 `editor.activity` 在计划仍运行时找到 `Running`，计划返回后再核对同一 ID 的终态。性能对照保持实际窗口开启、同一 Editor 实例、同一条只读动作，分别测单步和八步计划。HTTP 工单和窗口诊断事件使用各自的生命周期，监测项目工单文件时核对 `jobs`、`inbox`、`detached-jobs` 与旧恢复文件。

RevGame 本机活动窗口开启时，新旧客户端共用同一 Unity 会话并交替取样。每组 24 次 `editor.status` 的中位数从 219.3 ms 降到 131.7 ms，P95 从 422.2 ms 降到 350.4 ms。每组 6 份八步计划的中位数从 1876.8 ms 降到 1280.2 ms。验证了执行中的 `Running`、同一 ID 的 `Succeeded`、失败状态和 0 个新增项目工单事件。这组数据仅覆盖当前 Editor 只读负载。

完成通知、按目标发现和内存日志联合测试时，同一个 RevGame Editor 保持活动窗口打开。以 0.9.60 为对照，每组 32 次 `editor.status` 的平均业务 HTTP 请求数从 8.12 降到 3.41，P50 从 176.0 ms 降到 95.5 ms，P95 从 566.0 ms 降到 381.6 ms。每组 8 份八步计划的平均业务请求数从 60.25 降到 25.50，P50 从 2106.7 ms 降到 1124.5 ms，P95 从 2326.8 ms 降到 1162.8 ms。关闭窗口后的 12 次单次调用和一份八步计划共发送 0 个窗口活动上报请求。

活动窗口读取账本而非向 MCP 自查。最近 500 项、最多 64 个日志流、每次 Poll 共享 256 KiB / 128 行预算，积压跨刷新消化；缓存行说明和筛选结果，只绘制视口内控件，不在 OnGUI 读盘。无变化不主动持续 Repaint。半行 UTF-8 等下次完整后解析，坏行不阻塞后续事件。

`editor.activity` 查询已打开窗口中的实时活动。Unity 用定长内存队列保存待消费快照，一次读取最多 16 条。`pending=true` 表示还有未消费事件。窗口最多显示 500 行。关闭最后一个活动窗口后清空队列并发布未订阅状态，RevMCP 停止向此窗口发送活动数据。

完成通知、按目标发现和内存日志联合测试时，RevGame 同一开窗 Editor 的每组 32 次 `editor.status` 交替取样。相较 0.9.60，候选版 P50 从 176.0 ms 降到 95.5 ms，P95 从 566.0 ms 降到 381.6 ms，平均业务 HTTP 请求数从 8.12 降至 3.41。每组 8 个八步计划的 P50 从 2106.7 ms 降到 1124.5 ms，P95 从 2326.8 ms 降到 1162.8 ms。关闭窗口后执行 12 次调用和一份八步计划，窗口活动上报请求为 0。此对照仅覆盖该机的 Editor 只读工作量。

合并提交与复用连接采用同一个开窗 RevGame Editor 完成四组交替对照，每组 24 次 `editor.status`。0.9.61 的 P50 和 P95 为 125.1 ms 和 337.5 ms。只合并提交时为 123.7 ms 和 331.2 ms，只复用连接时为 116.6 ms 和 339.3 ms，两项合用时为 114.3 ms 和 300.1 ms。业务 HTTP 请求均值从 3.88 降到 2.50，合用组预热后没有新建业务 TCP。8 步计划每组 8 份，业务 HTTP 请求均值从 25.88 降到 17.25，端到端耗时在本组样本中基本持平。

账本另做进程内对照。预热 3500 个已确认身份后，交替测量 800 笔提交、完成、查询和确认，累计耗时从 575.05 ms 降到 1.90 ms。该数字只反映账本本身。实际 RevGame 的隔离 Play 中，丢弃真实 GM 的 POST 终态响应后，客户端只提交一次，再按原 ID 查询和确认，得到实际大厅状态。

## 固定输入复测

使用当前安装版本的 `Revolution.RevMCP/tests/benchmark_unity.py`，显式传工程、样本数和被忽略的输出目录。它走真实 stdio→Unity，只读 editor.status；不会开关编辑器或 Play。

```text
python Revolution.RevMCP/tests/benchmark_unity.py --project RevolutionFrameWork_Unity --samples 20 --output .codex/work/mcp-benchmark/stdio.json
```

分别记录 tools/list、第一条冷调用、mean、median、P95 和所有样本。修改前后同一个编辑器、相同输入、相同窗口状态，不同时跑另一任务。窗口卡顿另测开启/关闭；Python耗时不代表渲染帧时间，离线 reader/虚拟行测试不代表整机 UI 已验收。没有有效基线只报告本次读数与结构性成本，不能编加速倍数。
