using System;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    public sealed partial class DuelHudPanel
    {
        /// <summary>结算中的保存动作，回放场景会隐藏。</summary>
        private Button _saveReplay;
        /// <summary>结算中打开本机回放目录的动作。</summary>
        private Button _openReplayLibrary;
        /// <summary>结算保存成功、等待确认或失败的实际结果。</summary>
        private Text _replayStatus;

        /// <summary>装配结算的保存与查看动作，档案预制体等玩家打开时才加载。</summary>
        private void BindReplayActions()
        {
            Transform result = _result.transform;
            Button back = result.Find("Back").GetComponent<Button>();
            var native = (RectTransform)back.transform;
            Vector2 min = native.anchorMin;
            Vector2 max = native.anchorMax;
            float y0 = min.y;
            float y1 = max.y;
            _saveReplay = PvpTutorialControls.Button("SaveDuelReplay", back, result, "保存决斗回放",
                max.x + .015f, y0, max.x + .184f, y1, SaveReplay);
            _openReplayLibrary = PvpTutorialControls.Button("DuelReplays", back, result, "决斗对局回放",
                max.x + .197f, y0, max.x + .371f, y1, OpenReplayLibrary);
            _replayStatus = PvpTutorialControls.Rect("ReplayStatus", result,
                min.x, y0 - .065f, max.x + .38f, y0 - .010f).gameObject.AddComponent<Text>();
            _replayStatus.font = back.GetComponentInChildren<Text>(true).font;
            _replayStatus.color = new Color(1f, .94f, .77f);
            _replayStatus.fontSize = 26;
            _replayStatus.alignment = TextAnchor.MiddleCenter;
            _replayStatus.resizeTextForBestFit = true;
            _replayStatus.resizeTextMinSize = 15;
            _replayStatus.resizeTextMaxSize = 26;
            _replayStatus.supportRichText = false;
            _replayStatus.raycastTarget = false;
        }

        /// <summary>玩家在真实结算上确认为本机写档，失败可以重试。</summary>
        private void SaveReplay()
        {
            try
            {
                var archive = RevServices.GetRequired<PvpService>().GetDuelReplayForSave();
                if (archive == null)
                {
                    _replayStatus.text = "完整终局尚未确认，暂不能保存";
                    return;
                }
                DuelReplayStore.Save(archive);
                _replayStatus.text = "已保存到决斗对局回放";
                _saveReplay.GetComponentInChildren<Text>(true).text = "已保存";
                _saveReplay.interactable = false;
            }
            catch (Exception error)
            {
                _replayStatus.text = "保存失败：" + error.Message;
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
            part.ClosePart();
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
            }
        }
    }
}
