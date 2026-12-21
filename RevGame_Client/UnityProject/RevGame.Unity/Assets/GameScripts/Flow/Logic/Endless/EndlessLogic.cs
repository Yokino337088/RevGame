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
        /// <summary>本域复用的派发检查，避免服务层依赖流程和 HUD。</summary>
        private System.Func<bool> _validMarch;
        /// <summary>申报的服务只在本域内使用。</summary>
        private EndlessService _offeredService;

        /// <summary>跨过换景、暂停、固定步或局次边界的可选任务必须作废。</summary>
        private bool CanAdvanceMarch()
        {
            return IsRunning && _offeredService != null && _offeredService.MarchStillCurrent() &&
                ReferenceEquals(_offeredService, RevServices.Get<EndlessService>()) &&
                RevServices.Get<GameFlow>()?.IsGameplayBlocked == false && RevUI.Get<EndlessHudPanel>()?.LandscapeBusy != true;
        }

        /// <summary>布阵期申请静态矩形，交火期预排队形，均不推进战斗时钟。</summary>
        protected override void OnTick(float deltaTime)
        {
            if (!RevServices.GetRequired<GameFlow>().IsGameplayBlocked && RevUI.Get<EndlessHudPanel>()?.LandscapeBusy != true)
            {
                _offeredService = RevServices.GetRequired<EndlessService>();
                _validMarch ??= CanAdvanceMarch;
                _offeredService.PrepareMarch(UnityEngine.Time.frameCount, _step, _validMarch);
            }
        }

        /// <summary>全屏换景时暂停当前无尽域的固定步，揭幕后沿下个正常节拍恢复，避免遮挡期间扣血。</summary>
        private void Step()
        {
            if (!RevServices.GetRequired<GameFlow>().IsGameplayBlocked && RevUI.Get<EndlessHudPanel>()?.LandscapeBusy != true)
            {
                RevServices.GetRequired<EndlessService>().Tick(_step);
            }
        }
        /// <summary>在停止回调中更新场景流程相关状态。</summary>
        protected override void OnStop()
        {
            _offeredService = null;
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
