using System;
using Revolution;
using UnityEngine;

namespace RevGame.UI
{
    /// <summary>局外动效入口。只在原有显示图形上做短时顶点变换，布局和输入归原来的宿主。</summary>
    internal static class FrontMotion
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>仅开发态预览，切换表现参数不会更改当前平台或解锁受限玩法。</summary>
        internal static string Preview = "auto";
#endif

        /// <summary>只读当前动效配置，正式包始终按实际设备分流。</summary>
        private static string Profile
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                if (Preview != "auto")
                {
                    return Preview;
                }
#endif
                return Application.platform == RuntimePlatform.WebGLPlayer ? "webgl" :
                    UnityEngine.Device.Application.isMobilePlatform ? "phone" : "windows";
            }
        }

        /// <summary>网页优先使用短时轨道，鼠标与触屏再按本次事件区分。</summary>
        internal static bool Web => Profile == "webgl";

        /// <summary>原生手机与编辑器的设备模拟使用触控参数。</summary>
        internal static bool Phone => Profile == "phone";

        /// <summary>开发态允许独立检查无弹跳的短淡变，不引入新设置项。</summary>
        internal static bool Reduced => Profile == "reduce";

        /// <summary>框架关闭 UI 动效时直接交付终态，不能阻塞开关回执。</summary>
        internal static bool Enabled => RevUISetting.UIAnimationsEnabled && Application.isPlaying;

        /// <summary>与三端设计稿相同的阻尼比。网页收敛最快，触控保留更多松手余量。</summary>
        internal static float Damping => Web ? .825f : Phone ? .64f : .715f;

        /// <summary>每个可见层的入场延迟，整组上限另由播放器约束。</summary>
        internal static float Stagger => Web ? .013f : Phone ? .029f : .023f;

        /// <summary>弹簧按归一化进度采样。输入初速为单位时长内的位移，尾段平滑消除残余。</summary>
        internal static float Spring(float progress, float initialVelocity = 0f)
        {
            SpringPair(progress, out float curve, out float carry);
            return curve + initialVelocity * carry;
        }

        /// <summary>同一次采样同时得出静止起步与惯性响应，按钮不再做两轮三角和指数计算。</summary>
        internal static void SpringPair(float progress, out float curve, out float carry)
        {
            if (progress <= 0f || progress >= 1f)
            {
                curve = Mathf.Clamp01(progress);
                carry = 0f;
                return;
            }
            const float rate = 6.35f;
            float z = Damping;
            float w = rate * Mathf.Sqrt(1f - z * z) / z;
            float envelope = Mathf.Exp(-rate * progress) * Mathf.SmoothStep(1f, 0f, (progress - .78f) / .22f);
            carry = envelope / w * Mathf.Sin(w * progress);
            curve = 1f - envelope * Mathf.Cos(w * progress) - rate * carry;
        }

        /// <summary>按 Windows、WebGL、手机的顺序读取每对开关时长，单位为秒。</summary>
        internal static float Duration(string kind, bool open)
        {
            if (Reduced && kind != "system")
            {
                return open ? .12f : .09f;
            }
            switch (kind)
            {
                case "hall": return Seconds(open, 382, 182, 274, 138, 426, 216);
                case "page": return Seconds(open, 348, 202, 250, 154, 398, 232);
                case "grid": return Seconds(open, 382, 192, 266, 150, 428, 236);
                case "dialog": return Seconds(open, 302, 165, 224, 136, 365, 212);
                case "sheet": return Seconds(open, 326, 180, 238, 144, 408, 228);
                case "pop": return Seconds(open, 264, 149, 196, 120, 320, 184);
                case "route": return Seconds(open, 280, 172, 212, 130, 346, 202);
                case "tabs": return Seconds(open, 216, 164, 166, 126, 270, 195);
                case "list": return Seconds(open, 346, 180, 236, 132, 386, 203);
                case "duet": return Seconds(open, 370, 195, 264, 145, 410, 226);
                case "book": return Seconds(open, 910, 1190, 910, 1190, 910, 1190);
                case "talk": return Seconds(open, 311, 170, 224, 135, 366, 196);
                case "banner": return Seconds(open, 268, 160, 200, 120, 315, 190);
                case "float": return Seconds(open, 198, 138, 155, 112, 235, 156);
                case "cover": return Seconds(open, 180, 350, 145, 350, 210, 350);
                case "result": return Seconds(open, 410, 204, 290, 158, 450, 245);
                case "panel": return Seconds(open, 246, 149, 190, 122, 302, 185);
                case "system": return Seconds(open, 0, 0, 0, 0, 0, 0);
                default: return Duration("dialog", open);
            }
        }

        /// <summary>保留稿件的毫秒整数，交给 DOTween 前才统一换算。</summary>
        private static float Seconds(bool open, int winIn, int winOut, int webIn, int webOut, int phoneIn, int phoneOut)
        {
            int ms = Web ? (open ? webIn : webOut) : Phone ? (open ? phoneIn : phoneOut) : (open ? winIn : winOut);
            return ms * .001f;
        }

        /// <summary>进入正式面板。早于数据交付的面板先由宿主填好文案，避免空白先弹入。</summary>
        internal static void Open(Transform root, string kind, Action onDone)
        {
            Play(root, kind, true, true, onDone);
        }

        /// <summary>退出正式面板。完成回调仍由原面板的关闭钩子接管。</summary>
        internal static void Close(Transform root, string kind, Action onDone)
        {
            Play(root, kind, false, true, onDone);
        }

        /// <summary>局部显露只影响这个节点下的可见图形，不改变父级尺寸。</summary>
        internal static void Enter(Transform part, string kind)
        {
            Play(part, kind, true, false, null);
        }

        /// <summary>局部收回。由原宿主在完成通知中决定隐藏、销毁或复用。</summary>
        internal static void Exit(Transform part, string kind, Action done)
        {
            Play(part, kind, false, false, done);
        }

        /// <summary>显式清理不触发过期回调。对象池复用和强制交接时均可调用。</summary>
        internal static void Reset(Transform part)
        {
            if (part != null && part.TryGetComponent<FrontMotionPlayer>(out var player))
            {
                player.Cancel();
            }
        }

        /// <summary>为原有根复用播放器。只在进场发现按钮，停用、无图形和全局关动画均同步收尾。</summary>
        private static void Play(Transform root, string kind, bool open, bool panel, Action done)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Motion.Play");
#endif
            if (root == null || !root.gameObject.activeInHierarchy)
            {
                done?.Invoke();
                return;
            }
            FrontFrameTrace.Mark("attach");
            if (open)
            {
                ButtonFeedback.AttachTree(root);
            }
            if (!Enabled || kind == "system")
            {
                Reset(root);
                done?.Invoke();
                return;
            }
            if (!root.TryGetComponent<FrontMotionPlayer>(out var player))
            {
                player = root.gameObject.AddComponent<FrontMotionPlayer>();
            }
            FrontFrameTrace.Mark("collect");
            player.Play(kind, open, panel, done);
            FrontFrameTrace.Mark("started");
        }
    }
}
