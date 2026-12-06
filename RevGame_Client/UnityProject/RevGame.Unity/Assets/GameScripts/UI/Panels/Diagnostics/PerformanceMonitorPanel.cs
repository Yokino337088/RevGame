// 性能面板只显示数据；采样、快捷键和测试会话由启动宿主的诊断服务管理。
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>集中处理性能监测器帧，供本面板调用。</summary>
    public sealed class PerformanceMonitorFrame
    {
        /// <summary>保存摘要，供本面板读取；保存详情，供本面板读取。</summary>
        public string Summary, Details;
    }

    /// <summary>性能监测器面板负责装配显示与按钮，业务状态从所属流程读取。</summary>
    [RevUIPanel("UI/Panel/Diagnostics", RevUILayer.Top, CacheMode = RevUICacheMode.DestroyOnClose, Mask = RevUIMaskMode.None, InBackStack = false)]
    public sealed class PerformanceMonitorPanel : RevUIPanel<PerformanceMonitorFrame>
    {
        /// <summary>由面板绑定阶段填入的摘要控件引用。</summary>
        [RevBind] private Text _summary;
        /// <summary>由面板绑定阶段填入的详情控件引用。</summary>
        [RevBind] private Text _details;
        /// <summary>由面板绑定阶段填入的手牌控件引用。</summary>
        [RevBind] private RectTransform _card;
        /// <summary>跟踪本面板的已展开是否成立。</summary>
        private bool _expanded = true;

        /// <summary>绑定预制体控件，在面板开始接收数据前完成事件和初始显示装配。</summary>
        protected override void OnBindView()
        {
            RevGame.UI.GameMobileLayout.EnableSafePanel(transform);
            // 控件由真实Prefab绑定；这里不采样或访问业务服务。
        }

        /// <summary>把当前面板数据同步到已经绑定的控件，供本帧显示。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null)
            {
                return;
            }
            _summary.text = Data.Summary;
            _details.text = Data.Details;
            _details.gameObject.SetActive(_expanded);
            _card.sizeDelta = new Vector2(620, _expanded ? 810 : 145);
        }

        /// <summary>执行折叠，处理本次本面板操作。</summary>
        [RevButtonClick("btnFold")]
        private void Fold()
        {
            _expanded = !_expanded;
            RefreshView();
        }

        /// <summary>关闭监测器。</summary>
        [RevButtonClick("btnClose")]
        private void CloseMonitor()
        {
            CloseSelf();
        }
    }
}
