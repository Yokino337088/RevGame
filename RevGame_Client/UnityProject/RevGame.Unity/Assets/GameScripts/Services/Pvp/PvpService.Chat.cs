using System;
using System.Collections.Generic;

namespace RevGame.Pvp
{
    /// <summary>只保存当前联机棋局最近三十条消息，身份取自收发方向。</summary>
    public sealed partial class PvpService
    {
        /// <summary>消息与棋谱分开，避免重放和存盘泄露聊天。</summary>
        internal readonly List<(bool Mine, string Body)> ChatLines = new List<(bool, string)>(30);
        /// <summary>换房时使旧回执失效。</summary>
        internal int ChatRoom { get; private set; }
        /// <summary>界面按版本更新文字。</summary>
        internal int ChatRevision { get; private set; }
        /// <summary>当前发送状态和失败提示。</summary>
        internal string ChatStatus { get; private set; } = "";
        /// <summary>限制本端连续发送。</summary>
        private double _nextSend;
        /// <summary>局域网接收端独立限速。</summary>
        private double _nextReceive;
        /// <summary>禁止在回放、断线、决斗和结算后聊天。</summary>
        internal bool CanChat => Mode != PvpConnectionMode.Local && Connected && !_disposed && !_leaving &&
            Core != null && Core.Phase != GoPhase.Finished && ReplayStep < 0 && DuelId.Length == 0;

        /// <summary>清空本局临时记录，跨房间不携带输入状态。</summary>
        private void ClearChat()
        {
            ChatRoom++;
            ChatLines.Clear();
            ChatStatus = "";
            _nextReceive = _nextSend = 0;
            ChatRevision++;
        }

        /// <summary>双方统一限制单行长度，富文本在展示层关闭。</summary>
        private static bool ValidChat(string body)
        {
            return !string.IsNullOrWhiteSpace(body) && body.Length <= 80 && !Array.Exists(body.ToCharArray(), char.IsControl);
        }

        /// <summary>限流后才更新界面，丢弃无效包。</summary>
        private void ReceiveChat(string body)
        {
            double now = _clock.Elapsed.TotalSeconds;
            if (CanChat && now >= _nextReceive && ValidChat(body))
            {
                _nextReceive = now + (Mode == PvpConnectionMode.Lan ? .25 : 0);
                AppendChat(false, body.Trim());
            }
        }

        /// <summary>滚动淘汰最早记录，不创建无限增长的 UI 列表。</summary>
        private void AppendChat(bool mine, string body)
        {
            if (ChatLines.Count == 30)
            {
                ChatLines.RemoveAt(0);
            }
            ChatLines.Add((mine, body));
            ChatRevision++;
            Revision++;
        }

        /// <summary>面板和 GM 共用发送入口，服务器确认或局域网入队后才显示本人消息。</summary>
        internal bool SendChat(string body)
        {
            double now = _clock.Elapsed.TotalSeconds;
            if (!CanChat || !ValidChat(body) || now < _nextSend || ChatStatus == "发送中")
            {
                return false;
            }
            _nextSend = now + .7;
            int room = ChatRoom;
            body = body.Trim();
            ChatStatus = "发送中";
            if (Mode == PvpConnectionMode.Server && _server?.Connected == true)
            {
                _server.Chat(RoomId, body, Complete);
                return true;
            }
            bool sent = Mode == PvpConnectionMode.Lan && Lan != null &&
                Lan.Send(UnityEngine.JsonUtility.ToJson(new PvpLanMessage { type = "chat", name = body }), out _);
            Complete(sent);
            return sent;

            // 不因聊天失败断开棋局，允许用户重试。
            void Complete(bool ok)
            {
                if (room != ChatRoom || _disposed)
                {
                    return;
                }
                ChatStatus = ok ? "" : "发送失败，请重试";
                if (ok)
                {
                    AppendChat(true, body);
                }
                else
                {
                    ChatRevision++;
                    Revision++;
                }
            }
        }
    }
}
