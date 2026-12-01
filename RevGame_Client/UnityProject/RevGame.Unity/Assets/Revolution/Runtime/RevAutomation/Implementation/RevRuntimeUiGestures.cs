#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Revolution
{
    /// <summary>拖动的实际起终点。屏幕坐标左下为原点，省略起点时使用目标中心。</summary>
    [Serializable]
    public sealed class RevUIDragInput
    {
        /// <summary>目标实例 ID、完整层级路径和可选场景，用于定位或核对起点命中对象。</summary>
        [RevAutomationOptional] public string id;
        [RevAutomationOptional] public string objectPath;
        [RevAutomationOptional] public string scene;
        /// <summary>指定起点时填两个屏幕像素坐标。</summary>
        [RevAutomationOptional] public float[] screenPoint;
        /// <summary>结束位置的两个屏幕像素坐标。</summary>
        public float[] endPoint;
        /// <summary>拖动采样占用的 Unity 帧数，省略时使用 8 帧。</summary>
        [RevAutomationOptional] public int frames = 8;
    }

    /// <summary>一次真实的 UGUI 滚轮事件，投递给射线路径上的 Scroll 接收者。</summary>
    [Serializable]
    public sealed class RevUIScrollInput
    {
        /// <summary>目标实例 ID、完整层级路径和可选场景。</summary>
        [RevAutomationOptional] public string id;
        [RevAutomationOptional] public string objectPath;
        [RevAutomationOptional] public string scene;
        /// <summary>指定起点时填两个左下原点的屏幕像素坐标。</summary>
        [RevAutomationOptional] public float[] screenPoint;
        /// <summary>PointerEventData.scrollDelta 的水平、垂直值。</summary>
        public float[] delta;
    }

    internal static partial class RevRuntimeTools
    {
        /// <summary>登记 Editor Play 和开发版 Player 共用的界面手势。</summary>
        private static void RegisterGestures()
        {
            RevRuntimeAutomation.Register("ui.drag", "从实际 EventSystem 命中点跨 Unity 帧拖动，释放时执行正常的 UI 事件",
                RevAutomationJson.Write(RevAutomationContract.Describe(typeof(RevUIDragInput))), Drag);
            RevRuntimeAutomation.Register("ui.scroll", "向实际命中的 UGUI 滚动接收者投递滚轮事件",
                RevAutomationJson.Write(RevAutomationContract.Describe(typeof(RevUIScrollInput))), Scroll);
        }

        /// <summary>验证手势全部输入后才接管指针，错误参数不触发 Press。</summary>
        private static object Drag(string json)
        {
            var input = JsonUtility.FromJson<RevUIDragInput>(json);
            var end = Vector(input.endPoint, nameof(input.endPoint));
            CheckScreenPoint(end);
            if (input.frames < 1 || input.frames > 120)
            {
                throw new ArgumentException("frames 必须为 1..120");
            }

            var data = GesturePointer(input.id, input.objectPath, input.scene, input.screenPoint);
            float threshold = Mathf.Max(1f, EventSystem.current.pixelDragThreshold);
            if ((end - data.position).sqrMagnitude < threshold * threshold)
            {
                throw new ArgumentException("拖动距离短于当前 EventSystem 的拖动阈值");
            }
            var target = ExecuteEvents.GetEventHandler<IDragHandler>(data.pointerCurrentRaycast.gameObject);
            if (!target)
            {
                throw new InvalidOperationException("命中路径上没有活动的 UGUI Drag 接收者");
            }
            return new DragOperation(data, target, end, input.frames);
        }

        /// <summary>将滚轮交给上层实际接收者，例如列表中的子卡片可以将事件交给父列表。</summary>
        private static object Scroll(string json)
        {
            var input = JsonUtility.FromJson<RevUIScrollInput>(json);
            var delta = Vector(input.delta, nameof(input.delta));
            if (delta == Vector2.zero)
            {
                throw new ArgumentException("delta 不能全为零");
            }

            var data = GesturePointer(input.id, input.objectPath, input.scene, input.screenPoint);
            data.scrollDelta = delta;
            var hit = data.pointerCurrentRaycast.gameObject;
            var receiver = ExecuteEvents.GetEventHandler<IScrollHandler>(hit);
            if (!receiver)
            {
                throw new InvalidOperationException("命中路径上没有活动的 UGUI Scroll 接收者");
            }
            string path = HierarchyPath(receiver.transform);
            string hitPath = HierarchyPath(hit.transform);
            if (!ExecuteEvents.Execute(receiver, data, ExecuteEvents.scrollHandler))
            {
                throw new InvalidOperationException("滚轮事件没有接收者");
            }
            return new ScrollResult(path, hitPath, data.position, delta, Time.frameCount);
        }

        /// <summary>同一帧的滚轮回执，可作为下一步业务断言的定位依据。</summary>
        [Serializable]
        private sealed class ScrollResult
        {
            /// <summary>真实的接收者路径和顶层射线命中对象。</summary>
            public string receiverPath, hitPath;
            /// <summary>本次交互的屏幕位置及事件滚轮量。</summary>
            public Vector2 screenPoint, delta;
            /// <summary>投递发生时的 Unity 帧号。</summary>
            public int frame;

            /// <summary>保存事件进入控件前的定位数据，切场也能返回原接收者路径。</summary>
            public ScrollResult(string receiver, string hit, Vector2 point, Vector2 scroll, int number)
            {
                receiverPath = receiver;
                hitPath = hit;
                screenPoint = point;
                delta = scroll;
                frame = number;
            }
        }

        /// <summary>对齐 Canvas 后只接受真实 UGUI 射线，拒绝目标被其他层遮挡的情况。</summary>
        private static PointerEventData GesturePointer(string id, string path, string scene, float[] coordinates)
        {
            var system = EventSystem.current;
            if (!system)
            {
                throw new InvalidOperationException("当前场景没有活动 EventSystem");
            }
            var target = string.IsNullOrEmpty(id) && string.IsNullOrEmpty(path) ? null : Find(new Options { id = id, objectPath = path, scene = scene });
            if (!target && coordinates == null)
            {
                throw new ArgumentException("需要 id/objectPath 或 screenPoint");
            }
            Canvas.ForceUpdateCanvases();
            Vector2 point = coordinates == null ? ScreenPoint(target) : Vector(coordinates, "screenPoint");
            CheckScreenPoint(point);
            RaycastResult hit = Raycast(point);
            if (!hit.gameObject || !(hit.module is GraphicRaycaster))
            {
                throw new InvalidOperationException("起点未命中可交互的 UGUI 图形");
            }
            if (target && !hit.gameObject.transform.IsChildOf(target.transform))
            {
                throw new InvalidOperationException("指定目标未命中，起点被其他对象遮挡");
            }
            var selectable = hit.gameObject.GetComponentInParent<Selectable>();
            if (selectable && (!selectable.IsActive() || !selectable.IsInteractable()))
            {
                throw new InvalidOperationException("命中控件不可交互");
            }
            return new PointerEventData(system)
            {
                position = point, pressPosition = point, pointerId = -1,
                button = PointerEventData.InputButton.Left, pointerCurrentRaycast = hit, pointerPressRaycast = hit,
                rawPointerPress = hit.gameObject, useDragThreshold = false, eligibleForClick = false
            };
        }

        /// <summary>在进入 Unity 输入路径前检查数组形状和浮点有限性。</summary>
        private static Vector2 Vector(float[] coordinates, string field)
        {
            if (coordinates?.Length != 2 || coordinates.Any(value => float.IsNaN(value) || float.IsInfinity(value) || Mathf.Abs(value) > 1e7f))
            {
                throw new ArgumentException(field + " 需要两个有限坐标");
            }
            return new Vector2(coordinates[0], coordinates[1]);
        }

        /// <summary>屏幕手势在当前主显示区内开始及结束。</summary>
        private static void CheckScreenPoint(Vector2 point)
        {
            if (point.x < 0 || point.y < 0 || point.x >= Screen.width || point.y >= Screen.height)
            {
                throw new ArgumentException("手势坐标超出当前屏幕");
            }
        }

        /// <summary>手势接管一次 UI 指针，跨帧推进并在超时、取消或退出 Play 时结束拖动。</summary>
        private sealed class DragOperation : RevRuntimeOperation
        {
            /// <summary>贯穿 Press、Drag、Drop 与 EndDrag 的同一条事件数据。</summary>
            private readonly PointerEventData _data;
            /// <summary>发起手势的 EventSystem，切场后不会向其他系统投递旧指针。</summary>
            private readonly EventSystem _system;
            /// <summary>首帧命中的 Drag 接收者，移动到其他控件时保留这个身份。</summary>
            private readonly GameObject _target;
            /// <summary>请求的终点和计划采样帧数。</summary>
            private readonly Vector2 _end;
            private readonly int _frames;
            /// <summary>回执中的稳定路径，与接收者之后是否卸载无关。</summary>
            private readonly string _path, _hitPath;
            /// <summary>已投递样本数、开始帧和上一次投递的实际帧。</summary>
            private int _samples, _startedFrame, _lastFrame = -1;
            /// <summary>动作收尾至多执行一次。失败时也会释放已按下的指针。</summary>
            private bool _ended;

            /// <summary>验证在构造前完成。实际按下等第一次 Tick，以便桥接层先取得动作所有权。</summary>
            internal DragOperation(PointerEventData data, GameObject target, Vector2 end, int frames)
            {
                _data = data;
                _system = EventSystem.current;
                _target = target;
                _end = end;
                _frames = frames;
                _path = HierarchyPath(target.transform);
                _hitPath = HierarchyPath(data.pointerPressRaycast.gameObject.transform);
            }

            /// <summary>每个 Unity 帧最多投递一次。跨帧排队也不会在同一帧补发多个样本。</summary>
            public override bool Tick()
            {
                if (_ended)
                {
                    return true;
                }
                if (!_target || !_target.activeInHierarchy || _system != EventSystem.current)
                {
                    Success = false;
                    Message = "拖动期间原接收者或 EventSystem 已离开场景";
                    End(false);
                    return true;
                }

                int frame = Time.frameCount;
                if (_lastFrame == frame)
                {
                    return false;
                }
                _lastFrame = frame;
                if (_samples == 0 && !_data.dragging)
                {
                    _startedFrame = frame;
                    Begin();
                    return false;
                }

                Vector2 next = Vector2.Lerp(_data.pressPosition, _end, ++_samples / (float)_frames);
                _data.delta = next - _data.position;
                _data.position = next;
                _data.pointerCurrentRaycast = Raycast(next);
                if (!ExecuteEvents.Execute(_target, _data, ExecuteEvents.dragHandler))
                {
                    Success = false;
                    Message = "拖动接收者已停用，剩余样本未投递";
                    End(false);
                    return true;
                }
                if (_samples < _frames)
                {
                    return false;
                }

                string endHit = _data.pointerCurrentRaycast.gameObject ? HierarchyPath(_data.pointerCurrentRaycast.gameObject.transform) : null;
                End(true);
                Result = new System.Collections.Generic.Dictionary<string, object>
                {
                    ["receiverPath"] = _path, ["hitPath"] = _hitPath, ["endHitPath"] = endHit,
                    ["startPoint"] = new[] { _data.pressPosition.x, _data.pressPosition.y }, ["endPoint"] = new[] { _end.x, _end.y },
                    ["samples"] = _samples, ["startFrame"] = _startedFrame, ["endFrame"] = frame
                };
                return true;
            }

            /// <summary>按 UGUI 指针事件顺序开始拖动。鼠标按在子按钮上时解除它的 Click 资格。</summary>
            private void Begin()
            {
                var hit = _data.pointerPressRaycast.gameObject;
                _data.pointerPress = ExecuteEvents.ExecuteHierarchy(hit, _data, ExecuteEvents.pointerDownHandler);
                _data.pointerDrag = _target;
                ExecuteEvents.Execute(_target, _data, ExecuteEvents.initializePotentialDrag);
                _data.dragging = true;
                ExecuteEvents.Execute(_target, _data, ExecuteEvents.beginDragHandler);
                if (_data.pointerPress != _target)
                {
                    ReleasePress();
                }
            }

            /// <summary>解除控件的按下状态。此操作不会补发 Click。</summary>
            private void ReleasePress()
            {
                var press = _data.pointerPress;
                _data.pointerPress = null;
                if (press)
                {
                    ExecuteEvents.Execute(press, _data, ExecuteEvents.pointerUpHandler);
                }
            }

            /// <summary>正常完成支持 Drop。取消归还 Drag 状态，使用起点收尾以免把剩余距离当成一次滑动。</summary>
            private void End(bool drop)
            {
                if (_ended)
                {
                    return;
                }
                _ended = true;
                try
                {
                    ReleasePress();
                    if (drop && _data.pointerCurrentRaycast.gameObject)
                    {
                        ExecuteEvents.ExecuteHierarchy(_data.pointerCurrentRaycast.gameObject, _data, ExecuteEvents.dropHandler);
                    }
                }
                finally
                {
                    if (!drop)
                    {
                        _data.position = _data.pressPosition;
                        _data.delta = Vector2.zero;
                    }
                    if (_data.dragging && _target)
                    {
                        ExecuteEvents.Execute(_target, _data, ExecuteEvents.endDragHandler);
                    }
                    _data.dragging = false;
                    _data.pointerDrag = null;
                }
            }

            /// <summary>取消不再推进后续样本，也不回滚控件已经处理的位置变化。</summary>
            public override void Cancel()
            {
                base.Cancel();
                End(false);
            }

            /// <summary>异常或超时离开工单时同样释放指针。</summary>
            public override void Dispose() => End(false);
        }
    }
}
#endif