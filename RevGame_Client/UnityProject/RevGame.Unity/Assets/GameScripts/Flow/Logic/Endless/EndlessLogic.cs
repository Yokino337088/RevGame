using RevGame.Core;
using RevGame.Flow;
using Revolution;
namespace RevGame.Endless
{
    /// <summary>无尽固定节拍，归专用域。过场门禁与服务阶段共同控制推进，不修改全局Time.timeScale。</summary>
    [RevLogic(GameDomain.Endless)]
    public sealed class EndlessLogic : RevLogicBase
    {
        /// <summary>保存步骤，供场景流程读取。</summary>
        private float _step;
        /// <summary>在开始回调中更新场景流程相关状态。</summary>
        protected override void OnStart()
        {
            _step = EndlessConfig.Value("SimulationStep");
            Every(_step, Step);
            RevEvent.AddEventListener(RevAppLifecycle.Paused, OnSuspending, owner: this);
            RevEvent.AddEventListener(RevAppLifecycle.Quitting, OnSuspending, owner: this);
        }
        /// <summary>执行步骤，处理本次场景流程操作。</summary>
        private void Step()
        {
            if (!RevServices.GetRequired<GameFlow>().IsGameplayBlocked)
            {
                RevServices.GetRequired<EndlessService>().Tick(_step);
            }
        }
        /// <summary>在停止回调中更新场景流程相关状态。</summary>
        protected override void OnStop()
        {
            RevEvent.RemoveAllByOwner(this);
            // 正常返回前保存由按钮显式决定；退出不覆盖已经写入的完整快照。
            RevServices.Get<EndlessService>()?.Dispose();
        }
        /// <summary>后台时保存已交付的可玩局，结算只补写失败文件，避免覆盖已归档的旧版存档。</summary>
        private void OnSuspending()
        {
            var service = RevServices.GetRequired<EndlessService>();
            if (RevServices.GetRequired<GameFlow>().IsTransitioning || service.Run == null)
            {
                return;
            }
            if (service.Run.phase == EndlessPhase.Result)
            {
                service.RetryResultSave();
                return;
            }
            if (service.Run.phase == EndlessPhase.Fighting)
            {
                service.Pause();
            }
            service.Save();
        }
    }
}
