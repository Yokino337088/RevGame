#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Core;

namespace RevGame.Bootstrap
{
    /// <summary>给 RevMCP 与 GM 复用的无副作用验证。通过真实策略用模拟硬件值核对各平台请求。</summary>
    internal static class GameDevicePolicyChecks
    {
        /// <summary>验证显示模式选择、反馈边界和 GPU 能力，失败时指出全部平台共用的具体契约。</summary>
        public static object Run()
        {
            double peak = GameBattleDevicePolicy.PeakCompatibleRefresh(60d, 1080, 2400, 1080, 2400, 120d);
            Check(peak == 120d, "安卓从同分辨率模式找到高刷");
            Check(GameBattleDevicePolicy.PeakCompatibleRefresh(peak, 1080, 2400, 1440, 3200, 165d) == peak,
                "高刷不要求变更显示分辨率");
            Check(GameBattleDevicePolicy.PeakCompatibleRefresh(peak, 1080, 2400, 1080, 2400, double.NaN) == peak,
                "无效显示模式保留已经确认的刷新率");
            Check(GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Android, 143.85d) == 144,
                "移动端按有效分数刷新率向上请求");
            Check(GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Android, 0d) == 60,
                "移动端暂缺显示读数时避免 Unity 的默认低帧");
            Check(GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Mobile, peak) == 120,
                "原生移动 Player 按报告的设备上限请求");
            Check(GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Windows, 144d) == -1 &&
                GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Other, 60d) == -1,
                "桌面无固定目标帧数");
            Check(GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Web, 60d) == -1,
                "网页随浏览器调度");

            var denseAndroid = GameBattleDevicePolicy.Create(GameBattlePlatform.Android, GameBattleGpuKind.Unknown,
                GameBattleDeviceTier.Economy, 45, 60d, false, nativeGpuEligible: true);
            Check(denseAndroid.AllowGpuInterpolation && denseAndroid.GpuMinimumSprites == 384,
                "有能力的移动显卡在渲染档下降时继续做密集插值");
            Check(denseAndroid.AndroidFrameRate == 60 && GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Android, peak) == 120,
                "实际刷新率可作观察口径，观察值不覆盖峰值请求");
            Check(GameBattleDevicePolicy.AndroidAverageGoal(120) == GameBattleDevicePolicy.AndroidAverageGoal(60) &&
                GameBattleDevicePolicy.QualityObservationRate(120) == 60 && GameBattleDevicePolicy.QualityObservationRate(45) == 45,
                "高刷峰值请求不会提高触发画质试降的参考线");
            var olderAndroid = GameBattleDevicePolicy.Create(GameBattlePlatform.Android, GameBattleGpuKind.Unknown,
                GameBattleDeviceTier.Balanced, 30, 60d, false, nativeGpuEligible: false);
            Check(!olderAndroid.AllowGpuInterpolation, "旧手机保留可运行的原生路线");

            var economyWeb = GameBattleDevicePolicy.Create(GameBattlePlatform.Web, GameBattleGpuKind.Unknown,
                GameBattleDeviceTier.Economy, 35, 60d, false, constrainedBrowser: true);
            var trialWeb = GameBattleDevicePolicy.Create(GameBattlePlatform.Web, GameBattleGpuKind.Unknown,
                GameBattleDeviceTier.Balanced, 35, 60d, false, constrainedBrowser: true);
            Check(!economyWeb.AllowGpuInterpolation && economyWeb.OrdinaryProjectileBudget(24, 18) == 18 &&
                trialWeb.OrdinaryProjectileBudget(24, 18) == 18 && economyWeb.WebPixelBudget != trialWeb.WebPixelBudget,
                "网页兼容路径保持不变，像素对照维持同一普通弹道量");

            var high = GameBattleDevicePolicy.Create(GameBattlePlatform.Windows, GameBattleGpuKind.Discrete,
                GameBattleDeviceTier.High, 45, 144d, false, nativeGpuEligible: true);
            Check(high.AllowGpuInterpolation && high.OrdinaryProjectileBudget(35, 26) == 35,
                "高端桌面保留完整反馈并允许同画质插值");
            var isolated = GameBattleDevicePolicy.Create(GameBattlePlatform.Android, GameBattleGpuKind.Unknown,
                GameBattleDeviceTier.Economy, 45, 120d, true, nativeGpuEligible: true);
            Check(!isolated.AllowGpuInterpolation && !isolated.LimitOrdinaryProjectiles &&
                isolated.AndroidFrameRate == 0, "固定基准保留绘制与采样输入");
            return new Dictionary<string, object>
            {
                ["passed"] = 15,
                ["androidPeak"] = peak,
                ["mobileRequest"] = GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Mobile, peak),
                ["desktopRequest"] = GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Windows, 144d),
                ["webRequest"] = GameBattleDevicePolicy.FrameRateRequest(GameBattlePlatform.Web, 60d),
                ["constrainedWebOrdinary"] = economyWeb.OrdinaryProjectileBudget(24, 18),
                ["denseAndroidGpu"] = denseAndroid.AllowGpuInterpolation
            };
        }

        /// <summary>将失败的策略契约直接传回 GM 或 RevMCP，避免用调用成功掩盖断言失败。</summary>
        private static void Check(bool passed, string contract)
        {
            if (!passed)
            {
                throw new InvalidOperationException("显示策略断言失败：" + contract);
            }
        }
    }
}
#endif
