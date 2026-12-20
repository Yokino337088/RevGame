using System;
using System.Reflection;
using Revolution.Editor;

namespace RevGame.Editor
{
    /// <summary>从活动编辑器调用项目书固定装配配方，资产写回由 Unity 序列化。</summary>
    public static class GameProjectOpenSourceBuildAction
    {
        [RevAutomationAction("game.project-book.configure", Environment = "edit", Keys = new string[0], Description = "装配项目开源书本和大厅入口，保留作者配置")]
        public static object Configure(RevAutomationRequest request)
        {
            Type build = Type.GetType("RevGame.Editor.GameProjectOpenSourceBuild, Assembly-CSharp-Editor", true);
            try
            {
                return new Result { text = (string)build.GetMethod("Configure").Invoke(null, null) };
            }
            catch (TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error.InnerException ?? error);
            }
        }

        /// <summary>原工程内只装配书册，复用原有两个主题图集。</summary>
        [RevAutomationAction("game.book.abbey", Environment = "edit", Keys = new string[0], Description = "装配晨露书阁两本书")]
        public static object Abbey(RevAutomationRequest request)
        {
            try
            {
                Type.GetType("RevGame.Editor.AbbeyBookBuild, Assembly-CSharp-Editor", true).GetMethod("Bake").Invoke(null, null);
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException(ex.InnerException?.ToString() ?? ex.Message, ex);
            }
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIYayaMemories");
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIProjectOpenSource");
            UnityEditor.AssetDatabase.SaveAssets();
            return new Result { text = "两本书已更新" };
        }

        /// <summary>仅在隔离预览场景揭开封面检查项目总览，不改变游戏场景或存档。</summary>
        [RevAutomationAction("game.book.preview-overview", Environment = "edit", Keys = new string[0], Description = "预览开源书总览")]
        public static object PreviewOverview(RevAutomationRequest request)
        {
            return GameUiPreviewAutomation.CapturePrefab("Assets/GameRes/UI/Panel/ProjectOpenSource/ProjectOpenSourcePanel.prefab",
                "Temp/Abbey/overview.png", 1920,1080,true, root =>
                {
                    root.transform.Find("Cover").gameObject.SetActive(false);
                    root.transform.Find("CoverTitle").gameObject.SetActive(false);
                });
        }

        /// <summary>在编辑态装配项目书的微信赞助入口。</summary>
        [RevAutomationAction("game.book.sponsor", Environment = "edit", Keys = new string[0], Description = "装配项目书赞助入口")]
        public static object Sponsor(RevAutomationRequest request)
        {
            try
            {
                Type.GetType("RevGame.Editor.AbbeyBookBuild, Assembly-CSharp-Editor", true).GetMethod("BakeSponsor").Invoke(null, null);
            }
            catch (TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.ToString() ?? error.Message, error);
            }
            return new Result { text = "赞助入口已装配" };
        }

        /// <summary>从正式预制体渲染赞助弹层，检查原图和交互文字。</summary>
        [RevAutomationAction("game.book.sponsor-preview", Environment = "edit", Keys = new string[0], Description = "预览赞助弹层")]
        public static object SponsorPreview(RevAutomationRequest request)
        {
            return GameUiPreviewAutomation.CapturePrefab("Assets/GameRes/UI/Panel/ProjectOpenSource/ProjectOpenSourcePanel.prefab",
                "Temp/Abbey/sponsor.png", 1920,1080,true, root =>
                {
                    root.transform.Find("Cover").gameObject.SetActive(false);
                    root.transform.Find("CoverTitle").gameObject.SetActive(false);
                    root.transform.Find("Sponsor").gameObject.SetActive(true);
                });
        }

        [Serializable]
        private sealed class Result
        {
            public string text;
        }
    }
}
