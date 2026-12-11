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
    /// <summary>开发态通过实际 UI 射线验证牌位，给同一 EventSystem 监听器送鼠标位置。不会调用业务按钮。</summary>
    internal static class CardFoilChecks
    {
        /// <summary>用于注销查询和指针动作的开发态所有者。</summary>
        private static readonly object Owner = new object();
        /// <summary>从 GM 菜单和 RevMCP 使用同一中文指令。</summary>
        private const string Command = "技术美术/卡牌流光";
        /// <summary>测试当前触发的真实卡。下次测试先发送离开，防止留下悬停姿态。</summary>
        private static CardFoilInteraction _previous;

        /// <summary>登记有限的本地卡位。坐标用卡内 0 至 1，移开动作用 area=exit。</summary>
        internal static void Register()
        {
            const string address = "\"area\":{\"type\":\"string\"},\"slot\":{\"type\":\"integer\",\"minimum\":0}";
            const string stateSchema = "{\"type\":\"object\",\"properties\":{" + address + "},\"required\":[\"area\",\"slot\"],\"additionalProperties\":false}";
            const string pointerSchema = "{\"type\":\"object\",\"properties\":{" + address +
                ",\"x\":{\"type\":\"number\",\"minimum\":0,\"maximum\":1},\"y\":{\"type\":\"number\",\"minimum\":0,\"maximum\":1}},\"required\":[\"area\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("game.card-foil.state", "读取一张现有卡的姿态、材质和网格更新次数",
                stateSchema, json =>
                {
                    var args = JsonUtility.FromJson<PointerArgs>(json);
                    return Snapshot(Find(args.area, args.slot));
                }, readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("game.card-foil.pointer", "射线确认卡位后派发悬停与移动，area=exit 移开",
                pointerSchema, json =>
                {
                    var args = JsonUtility.FromJson<PointerArgs>(json);
                    return Point(args.area, args.slot, args.x, args.y);
                }, owner: Owner);
            RevGM.Register(Command, "已打开的页面取样：campaign/endless/formation 槽号 x y；exit 移开",
                args =>
                {
                    Point(args.Str(0), args.Int(1, 0), args.Float(2, .75f), args.Float(3, .75f));
                    return "已派发卡牌鼠标事件";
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

        /// <summary>把卡内比例换为实际像素，确保最上方射线命中该卡，再使用玩家悬停会收到的事件。</summary>
        private static object Point(string area, int slot, float x, float y)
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
            Rect rect = tile.Card.rect;
            var local = new Vector3(Mathf.Lerp(rect.xMin, rect.xMax, x), Mathf.Lerp(rect.yMin, rect.yMax, y));
            Canvas canvas = tile.Face.canvas;
            Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null :
                canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, tile.Card.TransformPoint(local));
            var pointer = new PointerEventData(EventSystem.current) { pointerId = -1, position = screen };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count == 0 || hits[0].gameObject.GetComponentInParent<CardFoilInteraction>() != tile)
            {
                throw new RevGMUsageException("该点由别的界面拦截，卡牌没有接到指针");
            }
            pointer.pointerCurrentRaycast = hits[0];
            if (_previous != tile)
            {
                Leave();
                _previous = tile;
                ExecuteEvents.Execute(tile.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            }
            ExecuteEvents.Execute(tile.gameObject, pointer, ExecuteEvents.pointerMoveHandler);
            return Snapshot(tile);
        }

        /// <summary>只读返回累计网格提交和当帧姿态。对比两次空闲快照可观察是否还有重建。</summary>
        private static object Snapshot(CardFoilInteraction tile)
        {
            return new Dictionary<string, object>
            {
                ["name"] = tile.name,
                ["shader"] = tile.Face.material.shader.name,
                ["woodFinish"] = tile.WoodFinish,
                ["weight"] = tile.Weight,
                ["x"] = tile.Tilt.x,
                ["y"] = tile.Tilt.y,
                ["layers"] = tile.LayerCount,
                ["vertexUpdates"] = tile.VertexUpdates
            };
        }

        /// <summary>通过离开事件走同一归位逻辑。如果面板已经关闭，它的 OnDisable 已复位。</summary>
        private static void Leave()
        {
            if (_previous != null && EventSystem.current != null)
            {
                ExecuteEvents.Execute(_previous.gameObject, new PointerEventData(EventSystem.current) { pointerId = -1 },
                    ExecuteEvents.pointerExitHandler);
            }
            _previous = null;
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
        }
    }
}
#endif
