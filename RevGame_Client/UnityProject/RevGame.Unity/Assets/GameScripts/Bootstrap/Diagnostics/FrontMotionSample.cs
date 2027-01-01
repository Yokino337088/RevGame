#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Diagnostics;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Bootstrap
{
    /// <summary>按需在可见局外页重播表现，不重新提交业务。窗口外不挂帧回调，也不使用 Unity Profiler。</summary>
    internal sealed class FrontMotionSample
    {
        /// <summary>同一时刻只允许一个临时观察窗口。</summary>
        private static FrontMotionSample _active;
        /// <summary>最近一次完成的汇总，不持有场景对象。</summary>
        private static string _last = "idle";
        /// <summary>本次测量的现有玩家界面。</summary>
        private readonly Transform _root;
        /// <summary>只在采样期间监听的可见图形。</summary>
        private readonly Graphic[] _graphics;
        /// <summary>测量目标，取自真实宿主。</summary>
        private readonly string _kind;
        /// <summary>计入统计的帧数。</summary>
        private int _frames;
        /// <summary>图形请求重建的次数，不等于绘制批次。</summary>
        private int _dirty;
        /// <summary>帧内画布回调起点。</summary>
        private long _start;
        /// <summary>同一帧多次触发时只取第一段。</summary>
        private int _lastFrame = -1;
        /// <summary>有效窗口内画布更新回调总时长。</summary>
        private long _ticks;
        /// <summary>重新收集和启动动效的总用时。</summary>
        private long _setup;
        /// <summary>排除预热阶段和两次播放之间的空白帧。</summary>
        private bool _record;

        /// <summary>在计时窗外取一次图形清单。</summary>
        private FrontMotionSample(Transform root, string kind)
        {
            _root = root;
            _kind = kind;
            _graphics = root.GetComponentsInChildren<Graphic>();
        }

        /// <summary>仅允许当前可见的大厅、玩家对战或设置页。查询和停止都不触发播放。</summary>
        internal static string Command(string action)
        {
            if (action == "stop")
            {
                Stop();
                return "stopped";
            }
            if (action == "state")
            {
                return _active == null ? _last : "sampling";
            }
            if (_active != null || !FrontMotion.Enabled)
            {
                throw new RevGMUsageException("请先结束采样并启用界面动画");
            }
            HomePanel home = RevUI.Get<HomePanel>();
            Pvp.PvpEntryPanel menu = RevUI.Get<Pvp.PvpEntryPanel>();
            AudioSettingsPart settings = home != null ? home.GetComponentInChildren<AudioSettingsPart>() : null;
            Transform root = null;
            string kind = "hall";
            if (action == "settings" && settings != null && settings.IsOpened)
            {
                root = settings.transform;
                kind = "dialog";
            }
            else if (action == "pvp" && menu != null && menu.IsOpened && !menu.IsCovered)
            {
                root = menu.transform;
                kind = "page";
            }
            else if (action == "home" && home != null && home.IsOpened && !home.IsCovered && settings == null)
            {
                root = home.transform;
            }
            if (root == null || !root.gameObject.activeInHierarchy || Busy(root))
            {
                throw new RevGMUsageException("请先打开对应页面并等待它落稳，再传 home、settings 或 pvp");
            }
            _last = "interrupted";
            _active = new FrontMotionSample(root, kind);
            _active.Run().Forget();
            return "sampling";
        }

        /// <summary>不能接管面板真正的开关流程。</summary>
        private static bool Busy(Transform root)
        {
            return root.TryGetComponent<FrontMotionPlayer>(out var player) && player.ActiveLayers != 0;
        }

        /// <summary>一轮预热，六轮相同入场。通过实例身份取消，不干涉宿主正在关闭的时间线。</summary>
        private async RevTask Run()
        {
            try
            {
                foreach (Graphic graphic in _graphics)
                {
                    graphic.RegisterDirtyVerticesCallback(Dirty);
                }
                Canvas.preWillRenderCanvases += Before;
                Canvas.willRenderCanvases += After;
                for (int i = 0; i <= 6; i++)
                {
                    await RevTask.Yield();
                    if (_active != this || _root == null || !_root.gameObject.activeInHierarchy || Busy(_root))
                    {
                        return;
                    }
                    _record = i != 0;
                    long start = Stopwatch.GetTimestamp();
                    FrontMotion.Open(_root, _kind, null);
                    if (_record)
                    {
                        _setup += Stopwatch.GetTimestamp() - start;
                    }
                    while (_active == this && _root != null && Busy(_root))
                    {
                        await RevTask.Yield();
                    }
                    _record = false;
                }
                if (_active == this && _root != null && _root.gameObject.activeInHierarchy)
                {
                    double ms = 1000.0 / Stopwatch.Frequency;
                    _last = $"page={_kind} graphics={_graphics.Length} repeats=6 frames={_frames} dirty={_dirty} " +
                        $"setupMsPerOpen={_setup * ms / 6:F3} canvasMsPerFrame={_ticks * ms / Math.Max(1, _frames):F3}";
                }
            }
            finally
            {
                if (_active == this)
                {
                    Stop();
                }
            }
        }

        /// <summary>按钮或图文自己更新也计入，双方均在静置同一页面时读取。</summary>
        private void Dirty()
        {
            if (_record)
            {
                _dirty++;
            }
        }

        /// <summary>只在临时采样窗口取时间戳。</summary>
        private void Before()
        {
            _start = _record && _lastFrame != Time.frameCount ? Stopwatch.GetTimestamp() : 0;
        }

        /// <summary>统计 uGUI 更新所在的回调区间，不把它当成整个 CPU 或 GPU 帧时。</summary>
        private void After()
        {
            if (_start != 0)
            {
                _ticks += Stopwatch.GetTimestamp() - _start;
                _frames++;
                _lastFrame = Time.frameCount;
                _start = 0;
            }
        }

        /// <summary>手动停止、退出和正常完成都立即撤下监听，未完成的局部动画自行落稳。</summary>
        internal static void Stop()
        {
            var sample = _active;
            if (sample == null)
            {
                return;
            }
            _active = null;
            Canvas.preWillRenderCanvases -= sample.Before;
            Canvas.willRenderCanvases -= sample.After;
            foreach (Graphic graphic in sample._graphics)
            {
                if (graphic != null)
                {
                    graphic.UnregisterDirtyVerticesCallback(sample.Dirty);
                }
            }
        }
    }
}
#endif
