#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Flow;
using RevGame.UI;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>测试包常驻的 GM 入口。三指和 F10 走同一开关，监听与注册随启动宿主一起释放。</summary>
    internal sealed class GameGmPanelLauncher : IDisposable
    {
        /// <summary>桌面和无多点触控的测试环境也能用同一面板。</summary>
        private const string ToggleAction = "RevGame.GM.Toggle";
        /// <summary>第一指与第三指按下的最大间隔，避免长按玩法操作误开面板。</summary>
        private const float PressWindow = .25f;
        /// <summary>当前一组连续触点的起始时间。全部手指抬起才重置。</summary>
        private float _firstPress = -1f;
        /// <summary>记录这一组全新按下的手指数量，切回前台时仍按住屏幕的触点不会计入新手势。</summary>
        private int _freshPresses;
        /// <summary>一组触点只能开关一次，移动、放开或第四指加入时不再重复触发。</summary>
        private bool _consumed;
        /// <summary>后台异步装配唯一的一张面板票据，防止多次触发重复操作。</summary>
        private RevUIOpenTicket _opening;

        /// <summary>登记键盘、触控轮询和仅用于检查面板的实际运行时入口。</summary>
        public GameGmPanelLauncher()
        {
            RevInput.Bind(ToggleAction, RevKey.F10);
            RevMono.AddUpdate(UpdateInput, owner: this);
            const string empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.gm-panel.toggle", "与三指和 F10 共用测试指令面板的开关", empty,
                _ => new Dictionary<string, object> { ["accepted"] = Toggle() }, owner: this);
            RevRuntimeAutomation.Register("game.gm-panel.state", "只读测试指令面板匹配结果、选中项和回执", empty,
                _ => RevUI.Get<GameGmPanel>()?.GetTestState() ?? new Dictionary<string, object> { ["visible"] = false },
                readOnly: true, owner: this);
        }

        /// <summary>在一小段时间内同时按住三指时触发。键盘额外提供一个无需模拟触控的入口。</summary>
        private void UpdateInput()
        {
            if (RevInput.Pressed(ToggleAction))
            {
                Toggle();
            }
            int count = Input.touchCount;
            if (count == 0 || !Application.isFocused)
            {
                _firstPress = -1f;
                _freshPresses = 0;
                _consumed = false;
                return;
            }
            if (_consumed)
            {
                return;
            }
            int held = 0;
            int began = 0;
            for (int i = 0; i < count; i++)
            {
                TouchPhase phase = Input.GetTouch(i).phase;
                if (phase == TouchPhase.Began)
                {
                    began++;
                }
                if (phase != TouchPhase.Ended && phase != TouchPhase.Canceled)
                {
                    held++;
                }
            }
            float now = Time.unscaledTime;
            _freshPresses += began;
            if (_firstPress < 0f && began > 0)
            {
                _firstPress = now;
            }
            if (_freshPresses > 3 || held > 3 || (_firstPress >= 0f && now - _firstPress > PressWindow))
            {
                _consumed = true;
            }
            else if (count == 3 && held == 3 && _freshPresses == 3 && began > 0)
            {
                _consumed = true;
                Toggle();
            }
        }

        /// <summary>从当前稳定场景打开全局顶层面板，由 Revolution 负责取消和切场回收。</summary>
        private bool Toggle()
        {
            GameFlow flow = RevServices.Get<GameFlow>();
            if (flow == null || flow.IsTransitioning || flow.Screen == Core.GameScreen.Exit || _opening?.Status == RevUIOpenStatus.Pending)
            {
                return false;
            }
            if (RevUI.IsOpen<GameGmPanel>())
            {
                RevUI.Close<GameGmPanel>();
            }
            else
            {
                _opening = RevUI.OpenTracked<GameGmPanel>();
            }
            return true;
        }

        /// <summary>先撤去输入与运行时登记，再取消仍在装配的面板并关闭当前窗口。</summary>
        public void Dispose()
        {
            RevInput.Unbind(ToggleAction);
            RevMono.RemoveAllOf(this);
            RevRuntimeAutomation.UnregisterAllOf(this);
            if (_opening?.Status == RevUIOpenStatus.Pending)
            {
                RevUI.CancelOpen(_opening.Id);
            }
            RevUI.Close<GameGmPanel>();
        }
    }
}
#endif
