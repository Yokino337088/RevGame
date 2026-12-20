#if UNITY_EDITOR
using System;
using System.Reflection;
using RevGame.Battle;
using RevGame.Endless;
using RevGame.Services;
using RevGame.UI;

namespace RevGame.View
{
    /// <summary>只在编辑器使用已测的少量非泛型入口，每次只解析一个，不调用攻击，不扫描程序集。</summary>
    internal static class OpeningEditorMethods
    {
        /// <summary>远征首击同步通知、伤害落实及反馈入口。执行顺序与游戏事件顺序无关。</summary>
        private static readonly (Type type, string name)[] Campaign =
        {
            (typeof(BattleService), "ResolveDamage"), (typeof(BattleService), "ExecuteDistinctAttack"),
            (typeof(BattleHudPanel), "OnScoreGranted"), (typeof(BattleService), "AwardHitScore"),
            (typeof(BoardView), "OnDamage"), (typeof(BoardView), "ArrangeFloatingText"),
            (typeof(PieceAttackRules), "CollectHits"), (typeof(BoardView), "FlushDamageTexts"),
            (typeof(BoardView), "PresentDamageText"), (typeof(BoardView), "OnPiecePattern"),
            (typeof(BattleService), "ApplyPieceSupport"), (typeof(BattleService), "StepPlayerAttack"),
            (typeof(BattleService), "StepSide"), (typeof(BattleService), "ResolveOneStep"),
            (typeof(BattleService), "EvaluateDamage"), (typeof(BoardView), "FlushProjectiles"),
            (typeof(BoardView), "FlushPiecePatterns"), (typeof(BoardView), "FlushAttackText"),
            (typeof(BoardView), "QueueProjectile"), (typeof(BoardView), "QueueDamageText"),
            (typeof(BattleService), "DistinctAttackFactor"), (typeof(BattleService), "Attack"),
            (typeof(BattleHudPanel), "PresentScoreSpark"), (typeof(ScoreSparkView), "Fly")
        };
        /// <summary>无尽只准备真实通知路径，不调用预览、测试或修改器。</summary>
        private static readonly (Type type, string name)[] Horde =
        {
            (typeof(BattleEffectView), "StartFlight"), (typeof(BattleEffectView), "StartFloatingText"),
            (typeof(BattleEffectView), "ShowPattern"), (typeof(BattleEffectView), "ConfigureText"),
            (typeof(BattleEffectView), "ShowDamage"), (typeof(BattleEffectView), "ShowAttack"),
            (typeof(EndlessArena), "PresentFx"), (typeof(EndlessArena), "PlayImpact"),
            (typeof(EndlessArena), "ReadDamage"), (typeof(EndlessArena), "FlushDamageTexts"),
            (typeof(EndlessService), "PlayerAttack"), (typeof(EndlessArena), "ReadImpacts"),
            (typeof(EndlessArena), "Spawn"), (typeof(EndlessService), "ResolveDeaths"),
            (typeof(EndlessService), "HitHorde"), (typeof(EndlessService), "KillHorde"),
            (typeof(EndlessService), "Area"), (typeof(EndlessService), "Chain")
        };
        /// <summary>同一脚本域只准备一次。重进 Play 未重载域时保留已经完成的游标。</summary>
        private static int _campaign;
        /// <summary>无尽的脚本域游标，和远征独立。</summary>
        private static int _horde;

        /// <summary>脚本域仍需首次准备的无尽入口数，只参与余量估计。</summary>
        internal static int HordeLeft => Horde.Length - _horde;

        /// <summary>调用方只在有预算时推进。没有匹配方法时跳过，正式功能不依赖此路径。</summary>
        internal static bool Next(bool endless)
        {
            var list = endless ? Horde : Campaign;
            int index = endless ? _horde : _campaign;
            if (index >= list.Length)
            {
                return false;
            }
            if (endless)
            {
                _horde++;
            }
            else
            {
                _campaign++;
            }
            var item = list[index];
            var method = item.type.GetMethod(item.name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (method != null && !method.ContainsGenericParameters)
            {
                method.MethodHandle.GetFunctionPointer();
            }
            return true;
        }
    }
}
#endif
