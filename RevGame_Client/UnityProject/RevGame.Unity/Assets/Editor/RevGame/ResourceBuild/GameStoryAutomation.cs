using System;
using System.Reflection;
using RevGame.Core;
using Revolution.Editor;

namespace RevGame.Editor
{
    /// <summary>显式MCP装配入口。程序集只能固定调用项目故事工具，不提供任意反射执行。</summary>
    public static class GameStoryAutomation
    {
        [RevAutomationAction("game.story.markdown-export", Environment = "edit", Keys = new string[0], Description = "从现有 StoryBook 首次导出剧情配置.md")]
        public static object ExportMarkdown(RevAutomationRequest request)
        {
            return InvokeMarkdown("Export", Array.Empty<object>());
        }

        [RevAutomationAction("game.story.markdown-sync", Environment = "edit", Keys = new[] { "checkOnly", "book" }, Description = "校验后把剧情配置.md写回现有 StoryBook")]
        public static object SyncMarkdown(RevAutomationRequest request)
        {
            return InvokeMarkdown("Sync", new object[] { request.payloadJson });
        }

        private static object InvokeMarkdown(string method, object[] arguments)
        {
            Type type = Type.GetType("RevGame.Editor.GameStoryMarkdown, Assembly-CSharp-Editor", true);
            try
            {
                return type.GetMethod(method, BindingFlags.Public | BindingFlags.Static).Invoke(null, arguments);
            }
            catch (TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error.InnerException ?? error);
            }
        }

        [RevAutomationAction("game.story.progress-check", Environment = "edit", Keys = new string[0], Description = "临时存档键验证首次开场/教学持久化及测试隔离")]
        public static object CheckProgress(RevAutomationRequest request)
        {
            Type type = Type.GetType("RevGame.Editor.GameStoryBuild, Assembly-CSharp-Editor", true);
            return new Result { text = (string)type.GetMethod("CheckProgress", BindingFlags.Public | BindingFlags.Static).Invoke(null, null) };
        }
        /// <summary>由编辑态工具选择下一次隔离 Play 的剧情进度和开放预览。</summary>
        [Serializable]
        private sealed class TestOptions
        {
            /// <summary>隔离会话的剧情完成位图，默认模拟新存档。</summary>
            public int flags;

            /// <summary>设为真时，在隔离内存档中走普通 Editor 的默认内容开放。</summary>
            public bool openContent;
        }

        /// <summary>为下次 Play 建立隔离选项，未指定开放时按真实的解锁进度回归。</summary>
        [RevAutomationAction("game.story.test-arm", Environment = "edit", Keys = new[] { "flags", "openContent" }, Description = "下次Play使用内存剧情进度；flags=0首次/1仅开场完成/3全完成，openContent=true验编辑器开放预览")]
        public static object Arm(RevAutomationRequest request)
        {
            var options = UnityEngine.JsonUtility.FromJson<TestOptions>(request.payloadJson);
            int flags = options == null ? 0 : options.flags;

            if (flags != 0 && flags != 1 && flags != 3)
            {
                throw new ArgumentException("flags只支持0、1、3");
            }
            UnityEditor.SessionState.SetBool(Consts.EditorStoryTestSession, true);
            UnityEditor.SessionState.SetBool(Consts.EditorStoryTestPreview, options?.openContent ?? false);
            UnityEditor.SessionState.SetInt("RevGame.Story.TestFlags", flags);
            return new Result { text = "isolated" };
        }
        /// <summary>退出回归后归还存档和内容开放选项。</summary>
        [RevAutomationAction("game.story.test-disarm", Environment = "edit", Keys = new string[0], Description = "退出测试后恢复正常启动存档选择")]
        public static object Disarm(RevAutomationRequest request)
        {
            UnityEditor.SessionState.EraseBool(Consts.EditorStoryTestSession);
            UnityEditor.SessionState.EraseBool(Consts.EditorStoryTestPreview);
            UnityEditor.SessionState.EraseInt("RevGame.Story.TestFlags");
            return new Result { text = "normal" };
        }
        [RevAutomationAction("game.story.configure", Environment = "edit", Keys = new string[0], Description = "创建剧情SO、下方对话框和真实棋盘引导并配置资源")]
        public static object Configure(RevAutomationRequest request)
        {
            Type type = Type.GetType("RevGame.Editor.GameStoryBuild, Assembly-CSharp-Editor", true);
            try
            {
                return new Result { text = (string)type.GetMethod("Configure", BindingFlags.Public | BindingFlags.Static).Invoke(null, null) };
            }
            catch (TargetInvocationException error)
            {
                // 保留真实资产门禁错误，MCP才知道哪个资源不合规，而不只看到“反射调用失败”。
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error.InnerException ?? error);
            }
        }
        [Serializable]
        private sealed class Result
        {
            public string text;
        }
    }
}
