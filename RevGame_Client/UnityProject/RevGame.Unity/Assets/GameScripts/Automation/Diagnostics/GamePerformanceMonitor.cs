// 开发/内部性能包诊断服务。与Bootstrap同寿命，公开Rev门面接线；关闭面板不关闭AI持有的测量。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Text;
using RevGame.Core;
using RevGame.Flow;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEngine;

namespace RevGame.Automation
{
    /// <summary>负责采集并刷新开发态性能面板的服务，退出时释放按键、每帧监听和计时器。</summary>
    public sealed class GamePerformanceMonitor : IDisposable
    {
        /// <summary>在 RevInput 中注册开发态性能面板开关的动作名。</summary>
        private const string ToggleAction = "RevGame.Performance.Toggle";
        /// <summary>_opening 防止重复发起开窗，_disposed 标记服务已释放，_autoOpen 记录开发态自动打开状态。</summary>
        private bool _opening, _disposed, _autoOpen;
        /// <summary>反复拼装性能指标文字的缓冲，避免每次刷新另建字符串构建器。</summary>
        private readonly StringBuilder _text = new StringBuilder(2048);

        /// <summary>绑定 F8 和周期刷新，再登记开发态读取与打开面板的入口。</summary>
        public GamePerformanceMonitor()
        {
            RevInput.Bind(ToggleAction, RevKey.F8);
            RevMono.AddUpdate(UpdateInput, owner: this);
            RevTimer.Every(.5f, Publish, domain: RevTimeDomain.Unscaled, owner: this);
            _autoOpen = Array.IndexOf(Environment.GetCommandLineArgs(), "-revPerformance") >= 0;
            const string schema = "{\"type\":\"object\",\"properties\":{\"visible\":{\"type\":\"boolean\"}},\"required\":[\"visible\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.performance.panel", "打开/隐藏真机性能面板；accepted后查panel-state", schema, json =>
            {
                SetVisible(JsonUtility.FromJson<PanelOptions>(json).visible);
                return new PanelResult { accepted = true };
            }, owner: this);
            RevRuntimeAutomation.Register("game.performance.panel-state", "只读面板可见/开屏状态", "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}", _ =>
                new PanelResult { visible = RevUI.Get<PerformanceMonitorPanel>()?.IsOpened == true, opening = _opening }, readOnly: true, owner: this);
        }

        /// <summary>性能面板可见性命令接收的参数。</summary>
        [Serializable] private sealed class PanelOptions
        {
            /// <summary>调用者希望面板开还是关。</summary>
            public bool visible;
        }
        /// <summary>性能面板开关回执，与真实落屏状态一起报告。</summary>
        [Serializable] private sealed class PanelResult
        {
            /// <summary>accepted 表示开关请求已接受，visible 表示面板已可见，opening 表示开窗仍在途。</summary>
            public bool accepted, visible, opening;
        }

        /// <summary>在当前场景适合展示性能面板时处理 F8 和自动开窗。</summary>
        private void UpdateInput()
        {
            GameFlow flow = RevServices.Get<GameFlow>();
            bool ready = flow != null && flow.Screen != GameScreen.Exit && !flow.IsTransitioning;
            if (!ready)
            {
                return;
            }
            if (_autoOpen || RevInput.Pressed(ToggleAction))
            {
                _autoOpen = false;
                SetVisible(RevUI.Get<PerformanceMonitorPanel>()?.IsOpened != true);
            }
        }

        /// <summary>根据目标可见性打开或关闭面板，开窗过程中重复请求由开窗锁保护。</summary>
        public void SetVisible(bool visible)
        {
            if (!visible)
            {
                RevUI.Close<PerformanceMonitorPanel>();
                return;
            }
            if (_opening || _disposed)
            {
                return;
            }
            RevRuntimeAutomation.EnablePerformance();
            _opening = true;
            RevUI.Open<PerformanceMonitorPanel>(panel =>
            {
                _opening = false;
                if (_disposed)
                {
                    RevUI.Close<PerformanceMonitorPanel>();
                    return;
                }
                if (panel == null)
                {
                    RevLog.Error("性能面板加载失败，请检查真实AB映射", "RevGame");
                    return;
                }
                Publish();
            });
        }

        /// <summary>仅对实际打开的面板刷新实时快照，并复用文本缓冲填充指标列表。</summary>
        private void Publish()
        {
            PerformanceMonitorPanel panel = RevUI.Get<PerformanceMonitorPanel>();
            if (panel == null || !panel.IsOpened)
            {
                return;
            }
            RevPerformanceSnapshot s = RevRuntimeAutomation.PerformanceSnapshot();
            _text.Clear();
            _text.Append(s.backend).Append(s.development ? " · 开发构建" : " · 发布构建").Append(" · ").Append(s.editor ? "编辑器" : "独立游戏").AppendLine();
            _text.Append(s.resolution).Append("  垂直同步 ").Append(s.vSyncCount).Append("  帧率上限 ").Append(s.targetFrameRate).Append(s.focused ? "  前台" : "  后台").AppendLine();
            _text.Append("帧时中位／95%／99%：").Append(s.p50Ms.ToString("F2")).Append(" / ").Append(s.p95Ms.ToString("F2")).Append(" / ").Append(s.p99Ms.ToString("F2")).AppendLine(" 毫秒");
            _text.Append("显卡耗时：").Append(s.gpuMs < 0 ? "不可用" : s.gpuMs.ToString("F2") + " 毫秒").Append("  最慢：").Append(s.maxMs.ToString("F2")).AppendLine(" 毫秒");
            foreach (RevPerformanceMetric metric in s.metrics)
            {
                _text.Append(MetricLabel(metric.name));
                _text.Append(": ");
                if (!metric.available)
                {
                    _text.AppendLine("不可用");
                }
                else if (metric.unit == "bytes")
                {
                    _text.Append((metric.value / 1024).ToString("F1")).AppendLine(" 千字节");
                }
                else
                {
                    _text.Append(metric.value.ToString(metric.unit == "ms" ? "F2" : "F0")).Append(' ').AppendLine(metric.unit == "ms" ? "毫秒" : "次");
                }
            }
            var battle = RevServices.Get<IBattleService>();
            if (battle != null)
            {
                _text.Append("棋子（我方／敌方）：").Append(battle.PlayerPieces.Count).Append(" / ").Append(battle.EnemyPieces.Count).AppendLine();
            }
            _text.AppendLine(s.gpu).Append("不可用＝当前构建不提供；正式采样时请隐藏面板");
            panel.SetData(new PerformanceMonitorFrame { Summary = "性能监测 · F8 开关\n" + s.fps.ToString("F1") + " 帧／秒  ·  " + s.frames + " 帧样本", Details = _text.ToString() });
        }

        /// <summary>将采样工具的指标键映射成界面上易读的中文名称。</summary>
        private static string MetricLabel(string name)
        {
            switch (name)
            {
                case "Draw Calls Count": return "绘制调用";
                case "Total Batches Count": return "总绘制批次";
                case "SetPass Calls Count": return "着色通道切换";
                case "Triangles Count": return "三角形";
                case "Vertices Count": return "顶点";
                case "Dynamic Batches Count": return "动态合批";
                case "Static Batches Count": return "静态合批";
                case "Instanced Batches Count": return "实例化批次";
                case "GC Allocated In Frame": return "本帧托管分配";
                case "Total Used Memory": return "已用内存";
                case "Total Reserved Memory": return "保留内存";
                case "GC Used Memory": return "托管堆已用";
                case "Main Thread": return "主线程";
                case "Render Thread": return "渲染线程";
                default: return "其他计数器";
            }
        }

        /// <summary>注销性能面板的每帧监听、定时更新和开关动作。</summary>
        public void Dispose()
        {
            _disposed = true;
            RevMono.RemoveAllOf(this);
            RevTimer.CancelAllOf(this);
            RevInput.RemoveAction(ToggleAction);
            RevRuntimeAutomation.UnregisterAllOf(this);
            RevUI.Close<PerformanceMonitorPanel>();
        }
    }
}
#endif
