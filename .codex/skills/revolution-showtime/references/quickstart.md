# 让对象从画面外移动到舞台中央

先装与 ShowTime 同代的 Revolution 核心，再在 Unity Package Manager 的 Git URL 安装扩展。可使用普通 Unity 对象做宿主，无需 Timeline、Prefab 或自定义场景控制器。核心与扩展分开，通过 UPM 或发行包各装一份。

```text
https://github.com/Yokino337088/Revolution.git#package
https://github.com/Yokino337088/Revolution.git#showtime
```

```csharp
using Revolution.ShowTime;
using UnityEngine;

public sealed class EntranceExample : MonoBehaviour
{
    public Transform subject;
    private RevShowTimePlayer player;

    private static readonly RevShowTimeProgram Entrance = RevShowTime.Create("开场")
        .Entrance(1, lane => lane.Move("subject", 0, 1, Vector3.left * 2, Vector3.zero))
        .Idle(1, lane => lane.Scale("subject", 0, 1, Vector3.one, Vector3.one))
        .Build();

    private void OnEnable()
    {
        player = RevShowTime.Open(gameObject);
        player.Play(Entrance, new RevShowTimeBindings().Set("subject", subject));
    }

    private void OnDisable() => player?.Dispose();
}
```

`Entrance` 只声明一次，`Play` 才抓取对象原值。`subject` 用父节点的本地坐标，角色节点也可换成 UI RectTransform。想控制相机就把相机单独绑定，2D 用 `OrthographicSize`，3D 用 `FieldOfView`。背景、台灯与演员可分别绑定，同一阶段每条轨道共享局部时钟。

普通属性轨换皮肤或换背景时新建槽位表，调用 `player.Play(Entrance, nextBindings, keepPosition: true)`。缺槽位或组件类型不符会保留旧会话。新会话采样失败则归还已接管的属性并报告错误。定位和换演员只重建画面，不补发过去的声效或一次性通知。

界面淡入用 `Fade`，灯光强度和后处理权重可用 `Value` 接控制器已有的可读写属性。可用 `ShaderFloat` 写 Renderer 的属性块，停止后恢复槽的原覆盖。用独立演员承载 `Animation`、独立粒子系统承载 `Particles`。Playables 会还原所捕获的骨骼本地变换，复杂自定义动画属性应由专属演员的寿命或显式属性轨清理。

要写到真实游戏里，先定位哪个面板、流程或游戏域拥有演出。对面板在退出时释放；域生命周期用 `scope.Own(RevShowTime.Open(owner))`。重播、取消和切场都用同一个释放入口。
