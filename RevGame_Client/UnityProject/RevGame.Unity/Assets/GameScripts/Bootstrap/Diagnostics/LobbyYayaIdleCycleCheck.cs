// 验收实际大厅 SpriteRenderer 的循环，不驱动时间、不更换素材，也不创建额外场景对象。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Globalization;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>开发态只读大厅待机采样。从首尾接缝开始连续观察三个完整周期，离开大厅结束工单。</summary>
    internal sealed class LobbyYayaIdleCycleCheck : RevRuntimeOperation
    {
        /// <summary>正式待机图集的一圈帧数。最后一帧下一步是第零帧。</summary>
        private const int FrameCount = 24;

        /// <summary>观察完整循环的个数，第一处接缝只用于对齐采样。</summary>
        private const int CycleCount = 3;

        /// <summary>本轮大厅场景实例。资源切走时禁止跨场景继续统计。</summary>
        private readonly LobbySceneView _lobby;

        /// <summary>实际播放的剪辑长度，单位秒。</summary>
        private readonly float _clipSeconds;

        /// <summary>Unity 资源中的正式帧采样率，单位为每秒帧数。</summary>
        private readonly float _clipRate;

        /// <summary>无过渡或主机挂起时用于防止采样无限等待的实时时间。</summary>
        private readonly double _deadline;

        /// <summary>上一张实际提交给 SpriteRenderer 的图片。</summary>
        private Sprite _previous;

        /// <summary>上一张图片的序号，-1 表示尚未读取。</summary>
        private int _previousFrame = -1;

        /// <summary>上一张图片实际出现的时刻，使用不受游戏时间缩放影响的秒数。</summary>
        private double _previousChange;

        /// <summary>首个可确认接缝的时刻，负数表示尚未对齐一圈。</summary>
        private double _firstSeam = -1;

        /// <summary>对齐后观察到的完整周期数。</summary>
        private int _wraps;

        /// <summary>对齐后真实更换的图片次数。</summary>
        private int _transitions;

        /// <summary>对齐后发生跳帧或倒序的次数。</summary>
        private int _outOfOrder;

        /// <summary>对齐后任意一帧的最长停留秒数。</summary>
        private double _maxHold;

        /// <summary>三次接缝上的最长实际停留秒数。</summary>
        private double _maxSeam;

        /// <summary>读取已经就绪的正式控制器；缺少实际循环时拒绝采样。</summary>
        internal LobbyYayaIdleCycleCheck()
        {
            _lobby = UnityEngine.Object.FindObjectOfType<LobbySceneView>();
            if (_lobby == null || !_lobby.TryGetYayaIdleForCheck(out Animator animator, out _))
            {
                throw new InvalidOperationException("请先回到鸦鸦已经显示的大厅");
            }

            var clips = animator.GetCurrentAnimatorClipInfo(0);
            if (clips.Length != 1 || clips[0].clip == null || !clips[0].clip.isLooping)
            {
                throw new InvalidOperationException("当前大厅没有正在循环的鸦鸦剪辑");
            }

            _clipSeconds = clips[0].clip.length;
            _clipRate = clips[0].clip.frameRate;
            _deadline = Time.realtimeSinceStartupAsDouble + (_clipSeconds * (CycleCount + 2)) + 2;
        }

        /// <summary>由工具宿主每帧读取真实 Sprite。提前离场、序列破损或者超时时写明确原因。</summary>
        public override bool Tick()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_lobby == null || !_lobby.TryGetYayaIdleForCheck(out _, out SpriteRenderer renderer))
            {
                return Fail("鸦鸦已离开大厅，无法继续采样");
            }
            if (now >= _deadline)
            {
                return Fail("等待三个完整待机周期超时");
            }

            Sprite frame = renderer.sprite;
            if (frame == _previous)
            {
                return false;
            }
            if (frame == null || !frame.name.StartsWith("frame_", StringComparison.Ordinal)
                || !int.TryParse(frame.name.Substring("frame_".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || index >= FrameCount)
            {
                return Fail("出现非正式待机序列的 Sprite");
            }

            bool seam = _previousFrame == FrameCount - 1 && index == 0;
            if (_firstSeam >= 0)
            {
                double hold = now - _previousChange;
                _maxHold = Math.Max(_maxHold, hold);
                _transitions++;
                if (index != (_previousFrame + 1) % FrameCount)
                {
                    _outOfOrder++;
                }
                if (seam)
                {
                    _maxSeam = Math.Max(_maxSeam, hold);
                    _wraps++;
                }
            }
            else if (seam)
            {
                _firstSeam = now;
            }
            _previous = frame;
            _previousFrame = index;
            _previousChange = now;

            if (_wraps < CycleCount)
            {
                return false;
            }
            Result = new Dictionary<string, object>
            {
                ["completedCycles"] = _wraps,
                ["transitions"] = _transitions,
                ["outOfOrder"] = _outOfOrder,
                ["periodSeconds"] = _clipSeconds,
                ["observedPeriodSeconds"] = (now - _firstSeam) / _wraps,
                ["frameRate"] = _clipRate,
                ["longestFrameMs"] = _maxHold * 1000,
                ["longestSeamMs"] = _maxSeam * 1000
            };
            if (_outOfOrder != 0)
            {
                return Fail("实际播放过程中观察到了跳帧或倒序");
            }
            return true;
        }

        /// <summary>将不能继续的情况交给既有 RevMCP/GM 跨帧回执，保留已完成的采样结果。</summary>
        private bool Fail(string message)
        {
            Success = false;
            Message = message;
            return true;
        }
    }
}
#endif

