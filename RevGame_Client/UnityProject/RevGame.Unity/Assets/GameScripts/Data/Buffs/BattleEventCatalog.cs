// ============================================================
// BattleEventCatalog.cs —— 八种战斗事件的标识、名称和效果参数。
// 名称、稀有分组、效果量都来自 Excel（配置表/增益与事件配置.xlsx 的 BattleEventConfig / EventRotationConfig）。
// 事件只从这张表选择，日志、图标和 GM 使用同一个标识，避免各写一套字符串。
// ============================================================
using System.Collections.Generic;

namespace RevGame.Data
{
    /// <summary>列出配置装配用战斗事件种类区分的各个取值。</summary>
    public enum BattleEventKind
    {
        /// <summary>表示战斗事件种类的补兵取值。</summary>
        Reinforcement,
        /// <summary>表示战斗事件种类的气取值。</summary>
        Liberty,
        /// <summary>表示战斗事件种类的治疗取值。</summary>
        Heal,
        /// <summary>表示战斗事件种类的连击取值。</summary>
        Combo,
        /// <summary>表示战斗事件种类的眼位取值。</summary>
        Eye,
        /// <summary>表示战斗事件种类的中断连锁取值。</summary>
        BreakChain,
        /// <summary>表示战斗事件种类的传送取值。</summary>
        Teleport,
        /// <summary>表示战斗事件种类的火炮取值。</summary>
        Artillery,
        /// <summary>表示战斗事件种类的攻击取值。</summary>
        Attack,
        /// <summary>表示战斗事件种类的防御取值。</summary>
        Defense,
        /// <summary>表示战斗事件种类的加速取值。</summary>
        Haste,
        /// <summary>表示战斗事件种类的活力取值。</summary>
        Vitality
    }

    /// <summary>集中处理战斗事件配置目录，供配置装配调用。</summary>
    public static class BattleEventCatalog
    {
        /// <summary>事件中文名（同时是弹幕表 Event_&lt;名称&gt; 的后缀）。</summary>
        public static string NameOf(BattleEventKind kind)
        {
            return DefOf(kind).Name;
        }

        /// <summary>事件的效果参数（Amount/Cap 的含义见 Excel 说明页）。</summary>
        public static BattleEventDef DefOf(BattleEventKind kind)
        {
            return GameConfig.Current.Events[kind];
        }

        /// <summary>通关辅助开启时按顺序轮换的事件序列（EventRotationConfig，同一事件可出现多次）。</summary>
        internal static IReadOnlyList<BattleEventKind> Rotation => GameConfig.Current.EventRotation;

        /// <summary>关闭通关辅助时的随机池：IsRare=false 的普通组 / IsRare=true 的稀有组，组内保持表内顺序。</summary>
        internal static IReadOnlyList<BattleEventKind> Pool(bool rare)
        {
            return rare ? GameConfig.Current.RareEvents : GameConfig.Current.CommonEvents;
        }
    }
}
