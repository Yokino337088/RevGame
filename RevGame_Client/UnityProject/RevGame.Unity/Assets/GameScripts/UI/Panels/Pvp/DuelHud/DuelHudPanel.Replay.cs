using System;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>本部分集中实现决斗局内信息栏面板中的回放相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class DuelHudPanel
    {
        /// <summary>结算中的保存动作，回放场景会隐藏。</summary>
        private Button _saveReplay;
        /// <summary>结算中打开本机回放目录的动作。</summary>
        private Button _openReplayLibrary;
        /// <summary>结算保存成功、等待确认或失败的实际结果。</summary>
        private Text _replayStatus;

        /// <summary>沿用结算预制体的固定位置和已保存状态图，重复打开档案不会重绑按钮。</summary>
        private void BindReplayActions()
        {
            Transform result = _result.transform;
            _saveReplay = result.Find("SaveDuelReplay").GetComponent<Button>();
            _openReplayLibrary = result.Find("DuelReplays").GetComponent<Button>();
            _replayStatus = result.Find("ReplayStatus").GetComponent<Text>();
            _saveReplay.onClick.AddListener(SaveReplay);
            _openReplayLibrary.onClick.AddListener(OpenReplayLibrary);
            ButtonFeedback.Attach(result, "Back", "SaveDuelReplay", "DuelReplays");
        }

        /// <summary>玩家在真实结算上确认为本机写档，失败可以重试。</summary>
        private void SaveReplay()
        {
            try
            {
                var service = RevServices.GetRequired<PvpService>();
                var archive = service.GetDuelReplayForSave();
                if (archive == null)
                {
                    _replayStatus.text = service.MissingReplayFrames > 0
                        ? "正在补齐录像，还差 " + service.MissingReplayFrames + " 帧"
                        : "完整终局尚未确认，暂不能保存";
                    return;
                }
                DuelReplayStore.Save(archive);
                _replayStatus.text = "已保存到决斗对局回放";
                _saveReplay.interactable = false;
            }
            catch (Exception error)
            {
                _replayStatus.text = "保存失败：" + error.Message;
            }
            finally
            {
                // 无论是等帧、失败或已写盘，只给状态文字一次局部反馈。
                FrontMotion.Enter(_replayStatus.transform, "float");
            }
        }

        /// <summary>打开与大厅共用的档案预制体，由结算 HUD 持有并回收。</summary>
        private void OpenReplayLibrary()
        {
            DuelReplayLibraryPart.Open(this);
        }

        /// <summary>键盘返回优先关闭列表，保留当前结算。</summary>
        internal bool CloseReplayLibrary()
        {
            var part = FindPart<DuelReplayLibraryPart>();
            if (part == null || !part.IsOpened)
            {
                return false;
            }
            part.Dismiss();
            return true;
        }

        /// <summary>回放保持只读 HUD、影院文字及返回控件，隐藏操控和再次保存。</summary>
        internal void ConfigureReplay()
        {
            MoveStick.gameObject.SetActive(false);
            Jump.gameObject.SetActive(false);
            Jab.gameObject.SetActive(false);
            Skill.gameObject.SetActive(false);
            SkillTwo.gameObject.SetActive(false);
            Ultimate.gameObject.SetActive(false);
            KeyboardGuide.SetActive(false);
            _reconnect.gameObject.SetActive(false);
            _saveReplay.gameObject.SetActive(false);
            _openReplayLibrary.gameObject.SetActive(false);
            var label = transform.Find("Back")?.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.text = "退出回放";
                FrontMotion.Enter(label.transform.parent, "panel");
            }
        }
    }
}
