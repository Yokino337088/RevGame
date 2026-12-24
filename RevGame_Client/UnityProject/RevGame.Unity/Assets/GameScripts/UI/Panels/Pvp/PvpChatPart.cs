using System;
using Revolution;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>展开聊天的节点级窗口，收起保留草稿，换房由宿主清空。</summary>
    internal sealed class PvpChatPart : RevUIPart
    {
        /// <summary>输入框只在窗口打开期间持有输入焦点。</summary>
        [RevBind("message")] private InputField _field;
        /// <summary>发送中或失败说明，仅写入标题右侧。</summary>
        [RevBind("collapse/notice")] private Text _notice;
        /// <summary>发送前从当前房间校验身份和限速。</summary>
        private PvpService _service;
        /// <summary>返回键与标题点击使用同一收起动作。</summary>
        private Action _collapse;

        /// <summary>宿主动态装配完成后只绑定一次，复用窗口时不叠加回调。</summary>
        protected override void OnBindView()
        {
            _field.characterLimit = 80;
            _field.lineType = InputField.LineType.SingleLine;
            if (UnityEngine.Application.isEditor || UnityEngine.Application.platform == UnityEngine.RuntimePlatform.WindowsPlayer ||
                UnityEngine.Application.platform == UnityEngine.RuntimePlatform.WebGLPlayer)
            {
                PvpAgentSettingsPanel.BindCaret(_field);
                // 只在原生提交时发送，点击别处、收起和取消编辑均保留草稿。
                _field.onSubmit.AddListener(SubmitLine);
            }
        }

        /// <summary>输入法仍在组合候选字时，回车交给输入法处理。</summary>
        private void SubmitLine(string body)
        {
            if (IsOpened && !_field.wasCanceled && !string.IsNullOrWhiteSpace(body) &&
                string.IsNullOrEmpty(UnityEngine.Input.compositionString))
            {
                Send();
            }
        }

        /// <summary>宿主换房后更换会话。</summary>
        internal void Configure(PvpService service, Action collapse)
        {
            _service = service;
            _collapse = collapse;
        }

        /// <summary>仍在同一局时只关闭键盘。</summary>
        internal void ReleaseFocus()
        {
            _field.DeactivateInputField();
        }

        /// <summary>不把临时消息带入下一局。</summary>
        internal void ClearDraft()
        {
            _field.text = "";
        }

        /// <summary>消息版本变化时刷新发送回执。</summary>
        internal void RefreshStatus()
        {
            _notice.text = _service.ChatStatus;
        }

        /// <summary>发送失败时保持原文以便重试。</summary>
        [RevButtonClick("send")]
        private void Send()
        {
            if (!_service.SendChat(_field.text))
            {
                _notice.text = "请检查内容或稍后再试";
                return;
            }
            ClearDraft();
            RefreshStatus();
        }

        /// <summary>收起后由宿主恢复常驻消息和按钮。</summary>
        [RevButtonClick("collapse")]
        private void Collapse()
        {
            _collapse?.Invoke();
        }

        /// <summary>先关闭聊天，不退出棋局。</summary>
        protected override bool OnPartBack()
        {
            Collapse();
            return true;
        }

        /// <summary>宿主关闭或窗口收起时均释放系统键盘。</summary>
        protected override void OnPartClose()
        {
            ReleaseFocus();
        }
    }
}
