using System;
using Revolution.Editor;

namespace RevGame.Editor
{
    /// <summary>只暴露固定棋盘资产配置与验收入口；不允许外部指定任意反射目标。</summary>
    public static class GameBoardMagicAutomation
    {
        /// <summary>按 30 帧每秒定位取景时刻，选择相邻两章。输出目录由预览工具固定。</summary>
        [Serializable]
        private sealed class PassageArgs
        {
            /// <summary>出发章号，从 1 到 5。</summary>
            public int chapter;
            /// <summary>第一张画面的序号，零为完整旧景。</summary>
            public int first;
            /// <summary>本次顺序输出的画面数，默认只出一张。</summary>
            public int count = 1;
        }

        /// <summary>只将数值参数交给固定的编辑态绘制入口，不切换工作场景。</summary>
        [RevAutomationAction("game.chapter-passage.preview", Environment = "edit", Keys = new[] { "chapter", "first", "count" },
            Description = "用真实棋格和两章材质离屏预览纸片转场，按每秒30帧输出到 .codex/work")]
        public static object PreviewPassage(RevAutomationRequest request)
        {
            var args = UnityEngine.JsonUtility.FromJson<PassageArgs>(request.payloadJson);
            var type = Type.GetType("RevGame.Editor.GameChapterPassagePreview, Assembly-CSharp-Editor", true);
            try
            {
                return new Result { text = (string)type.GetMethod("Capture").Invoke(null, new object[] { args.chapter, args.first, args.count }) };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw error.InnerException ?? error;
            }
        }

        /// <summary>固定六章原材质离屏烘焙，并在预览场景比较真实棋格。</summary>
        [RevAutomationAction("game.board-magic.bake", Environment = "edit", Keys = new string[0], Description = "重烘六章格面双帧并对照原版")]
        public static object Bake(RevAutomationRequest request)
        {
            Type type = Type.GetType("RevGame.Editor.GameBoardMagicPreview, Assembly-CSharp-Editor", true);
            try
            {
                return new Result { text = (string)type.GetMethod("Bake").Invoke(null, null) };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw error.InnerException ?? error;
            }
        }

        [RevAutomationAction("game.board-magic.configure", Environment = "edit", Keys = new string[0], Description = "装配六章棋盘材质、绿色落点及眼睛序列帧并配置AB")]
        public static object Configure(RevAutomationRequest request)
        {
            Type type = Type.GetType("RevGame.Editor.GameBoardMagicBuild, Assembly-CSharp-Editor", true);
            try { return new Result { text = (string)type.GetMethod("Configure").Invoke(null, null) }; }
            catch (System.Reflection.TargetInvocationException error) { throw error.InnerException ?? error; }
        }
        [RevAutomationAction("game.board-magic.preview", Environment = "edit", Keys = new string[0], Description = "独立预览场景绘制六章真实棋格与绿色落点，不切换用户场景")]
        public static object Preview(RevAutomationRequest request)
        {
            Type type = Type.GetType("RevGame.Editor.GameBoardMagicPreview, Assembly-CSharp-Editor", true);
            try { return new Result { text = (string)type.GetMethod("Capture").Invoke(null, null) }; }
            catch (System.Reflection.TargetInvocationException error) { throw error.InnerException ?? error; }
        }
        [Serializable] private sealed class Result { public string text; }
    }
}
