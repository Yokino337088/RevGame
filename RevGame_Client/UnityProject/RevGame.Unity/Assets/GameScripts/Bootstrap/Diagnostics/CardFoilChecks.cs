#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Endless;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RevGame.Bootstrap
{
    /// <summary>开发态用 UI 射线确认实际牌位，再向牌面表现组件送指针事件。</summary>
    internal static class CardFoilChecks
    {
        /// <summary>用于注销查询和指针动作的开发态所有者。</summary>
        private static readonly object Owner = new object();
        /// <summary>从 GM 菜单和 RevMCP 使用同一中文指令。</summary>
        private const string Command = "技术美术/卡牌流光";
        /// <summary>测试当前触发的真实卡。下次测试先发送离开，防止留下悬停姿态。</summary>
        private static CardFoilInteraction _previous;
        /// <summary>测试用的触摸编号。Unity 的实际触摸编号同样从零开始。</summary>
        private const int PreviewTouchId = 0;
        /// <summary>记录当前样本用手指按下还是鼠标进入，复位时发送对应的离场事件。</summary>
        private static bool _previousTouch;

        /// <summary>登记有限的本地卡位。坐标用卡内 0 至 1，移开动作用 area=exit。</summary>
        internal static void Register()
        {
            const string address = "\"area\":{\"type\":\"string\"},\"slot\":{\"type\":\"integer\",\"minimum\":0}";
            const string stateSchema = "{\"type\":\"object\",\"properties\":{" + address + "},\"required\":[\"area\",\"slot\"],\"additionalProperties\":false}";
            const string pointerSchema = "{\"type\":\"object\",\"properties\":{" + address +
                ",\"x\":{\"type\":\"number\",\"minimum\":0,\"maximum\":1},\"y\":{\"type\":\"number\",\"minimum\":0,\"maximum\":1}," +
                "\"gesture\":{\"type\":\"string\",\"enum\":[\"touch-down\",\"touch-move\"]}},\"required\":[\"area\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.card-foil.state", "读取一张现有卡的姿态、材质和网格更新次数",
                stateSchema, json =>
                {
                    var args = JsonUtility.FromJson<PointerArgs>(json);
                    return Snapshot(Find(args.area, args.slot));
                }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("game.card-foil.pointer", "射线确认卡位后派发鼠标或手指事件。gesture 可用 touch-down 或 touch-move，area=exit 归位",
                pointerSchema, json =>
                {
                    var args = JsonUtility.FromJson<PointerArgs>(json);
                    return Point(args.area, args.slot, args.x, args.y, args.gesture);
                }, owner: Owner);
            RevGM.Register(Command, "已打开的页面取样：campaign/endless/formation 槽号 x y [touch-down 或 touch-move]；exit 归位",
                args =>
                {
                    Point(args.Str(0), args.Int(1, 0), args.Float(2, .75f), args.Float(3, .75f), args.Str(4));
                    return "已派发卡牌指针事件";
                });
        }

        /// <summary>关闭开发会话前撤销悬停和注册，下一次 Play 重新绑定。</summary>
        internal static void Unregister()
        {
            Leave();
            RevGM.Unregister(Command);
            RevRuntimeAutomation.UnregisterAllOf(Owner);
        }

        /// <summary>仅从当前已经打开的游戏面板查找卡槽，不另造预览对象。</summary>
        private static CardFoilInteraction Find(string area, int slot)
        {
            RevUIPanel panel = area switch
            {
                "campaign" => RevUI.Get<PreparePanel>(),
                "endless" => RevUI.Get<EndlessHudPanel>(),
                "formation" => RevUI.Get<EndlessEntryPanel>(),
                _ => null
            };
            if (panel == null || !panel.isActiveAndEnabled)
            {
                throw new RevGMUsageException("请先打开目标手牌或无尽圣坛");
            }
            var slots = panel.GetComponentsInChildren<CardFoilInteraction>(true);
            if (slot < 0 || slot >= slots.Length || !slots[slot].isActiveAndEnabled)
            {
                throw new RevGMUsageException("所选卡槽不存在或当前未显示");
            }
            return slots[slot];
        }

        /// <summary>把卡内比例换为实际像素，并按命中的牌发给真实的表现回调。同一手指先按下再移动。</summary>
        private static object Point(string area, int slot, float x, float y, string gesture)
        {
            if (area == "exit")
            {
                Leave();
                return true;
            }
            if (x < 0f || x > 1f || y < 0f || y > 1f || EventSystem.current == null)
            {
                throw new RevGMUsageException("需要已运行的 EventSystem 以及 0 至 1 的卡内坐标");
            }
            CardFoilInteraction tile = Find(area, slot);
            bool touchDown = gesture == "touch-down";
            bool touchMove = gesture == "touch-move";
            bool touch = touchDown || touchMove;
            if (!string.IsNullOrEmpty(gesture) && !touch)
            {
                throw new RevGMUsageException("触摸取样使用 touch-down 或 touch-move");
            }
            if (touchMove && (!_previousTouch || _previous != tile))
            {
                throw new RevGMUsageException("请先在同一个手牌槽执行 touch-down");
            }

            Rect rect = tile.Card.rect;
            var local = new Vector3(Mathf.Lerp(rect.xMin, rect.xMax, x), Mathf.Lerp(rect.yMin, rect.yMax, y));
            Canvas canvas = tile.Face.canvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null :
                canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, tile.Card.TransformPoint(local));
            var pointer = new PointerEventData(EventSystem.current)
            {
                pointerId = touch ? PreviewTouchId : -1,
                position = screen,
                button = PointerEventData.InputButton.Left
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count == 0 || hits[0].gameObject.GetComponentInParent<CardFoilInteraction>() != tile)
            {
                throw new RevGMUsageException("该点由别的界面拦截，卡牌没有接到指针");
            }
            pointer.pointerCurrentRaycast = hits[0];
            pointer.pointerPressRaycast = hits[0];
            if (touchDown)
            {
                Leave();
                _previous = tile;
                _previousTouch = true;
                tile.OnPointerDown(pointer);
                return Snapshot(tile);
            }
            if (touchMove)
            {
                tile.OnPointerMove(pointer);
                return Snapshot(tile);
            }

            if (_previous != tile || _previousTouch)
            {
                Leave();
                _previous = tile;
                ExecuteEvents.Execute(tile.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            }
            ExecuteEvents.Execute(tile.gameObject, pointer, ExecuteEvents.pointerMoveHandler);
            return Snapshot(tile);
        }

        /// <summary>同时读固定命中范围、选中进度和悬停姿态，区分移开指针和真正取消选中。</summary>
        private static object Snapshot(CardFoilInteraction tile)
        {
            var face = tile.Selection >= .5f && tile.Highlight != null ? tile.Highlight : tile.Face;
            var icon = tile.Portrait;
            Rect rect = tile.Card.rect;
            return new Dictionary<string, object>
            {
                ["name"] = tile.name,
                ["shader"] = face.material.shader.name,
                ["woodFinish"] = face.material.HasProperty("_WoodSatin") && face.material.HasProperty("_WoodSheen"),
                ["faceSprite"] = face.sprite != null ? face.sprite.name : "",
                ["portraitSprite"] = icon != null && icon.sprite != null ? icon.sprite.name : "",
                ["width"] = rect.width,
                ["height"] = rect.height,
                ["selection"] = tile.Selection,
                ["displayScale"] = tile.DisplayScale,
                ["lift"] = tile.Lift,
                ["goldFrame"] = tile.Highlight != null && tile.Highlight.isActiveAndEnabled,
                ["weight"] = tile.Weight,
                ["x"] = tile.Tilt.x,
                ["y"] = tile.Tilt.y,
                ["layers"] = tile.LayerCount,
                ["vertexUpdates"] = tile.VertexUpdates
            };
        }

        /// <summary>按样本类型送鼠标离开或触摸松手。面板已经关闭时由 OnDisable 结束姿态。</summary>
        private static void Leave()
        {
            if (_previous != null && EventSystem.current != null)
            {
                var pointer = new PointerEventData(EventSystem.current)
                {
                    pointerId = _previousTouch ? PreviewTouchId : -1,
                    button = PointerEventData.InputButton.Left
                };
                if (_previousTouch)
                {
                    _previous.OnPointerUp(pointer);
                }
                else
                {
                    ExecuteEvents.Execute(_previous.gameObject, pointer, ExecuteEvents.pointerExitHandler);
                }
            }
            _previous = null;
            _previousTouch = false;
        }

        /// <summary>复用实际页面的卡位和归一化坐标。</summary>
        [Serializable]
        private sealed class PointerArgs
        {
            /// <summary>牌面来源，exit 表示退出悬停。</summary>
            public string area;
            /// <summary>当前页面的从零开始槽位。</summary>
            public int slot;
            /// <summary>从卡牌左边到右边的比例。</summary>
            public float x;
            /// <summary>从卡牌底边到顶边的比例。</summary>
            public float y;
            /// <summary>省略时用鼠标。touch-down 开始手指取样，touch-move 移动已经按下的手指。</summary>
            public string gesture;
        }
    }
}
#endif
