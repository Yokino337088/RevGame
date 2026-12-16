# RevModel 数据模型

[画面与特效偏好](../../revolution-visual-settings/SKILL.md) 由 RevVisualSettings 保存 Choice，宿主用 SetDevice 计算 Effective。对照 RevGame 的 GameDisplaySettings、GameBattleDeviceSettings 和 GameFramePacing，检查保护解除、退出保存和帧率独立。

先找到业务真正决定数据改变的入口，以及数据要活到哪个阶段。共享的小状态交给 `RevModel`，一个事务内联动的字段用同一份 `unmanaged, IEquatable<T>` 快照提交。业务服务持有 `RevModelStore<T>`，只读方拿 `RevModelView<T>`。同一类型的测试实例、正式实例和房间实例各自创建。

## 选入口

- 本局数据用 `RevModel.CreateScoped(initial, scope)`，沿用目标局的实际 `RevScopeHandle`。域收尾撤销旧视图和监听。同步读用 `Read`；跨帧持有方用 `TryRead`，返回结果在主线程按原实例和版本 `TrySet`。
- 跨场景数据在拥有它的 `RevServices` 服务中创建，随服务 `Dispose`。持续保存用 `CreatePersistent(restore, save, mode, ...)`，复用原键、格式、迁移策略或 `RevFileSave` 槽位。立即、延迟合并与显式检查点按产品语义选。
- 从真实业务命令一次提交完整值。观察方读已提交快照，同一模型的通知或写入适配器内不再重入其写侧。现有网络、存档和 GM 动作使用同一业务许可与写入入口。
- 面板在 `OnOpen` 用 `CreateStateBinding(modelView)`、`Bind` 和 `Refresh`，后续提交触发字段更新，退出自动摘除。其它消费者持有 `Subscribe` 值类型句柄，在寿命结束时 `Dispose`。
- 配置继续走 `RevDataTableManager`。高密度棋盘、索引、对象池和实体组件列沿领域的数据布局，在提交点为消费者公开可验证的小快照。

## 开发与验收

1. 设计完核对只有一个权威写入口。列出读取方、版本失效条件、有效寿命、恢复方式、默认值和隔离测试键。
2. 核对相同值不触发保存和通知、多字段一次可见、旧版本拒绝、关窗解绑、退域清理和独立实例。持久模型检查老档恢复、同窗口写入合并及写入失败重试。
3. 计量热路径时先预热泛型及观察接线，确认分配计数可用。单列读、写、派发及标脏，分别记录冷初始化、UI 回调内部、编码和磁盘 I/O。刷新频率高时先核对事件次数和业务是否真的改变。
4. RevGame 参考 `GameAudioSettings`、`ScoreProgressStore`、`StoryProgress`、`YayaMemoryProgress` 和 `TutorialLogic`。回归用正常设置入口、隔离存档与真实棋盘教学入口，退出后确认新局能建立自己的模型。

[使用说明](https://github.com/Yokino337088/Revolution/blob/main/Revolution.Document/数据模型/RevModel使用说明.md) · [架构解析](https://github.com/Yokino337088/Revolution/blob/main/Revolution.Document/数据模型/RevModel架构解析.md)
