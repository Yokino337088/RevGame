using System;
using Revolution.Editor;
namespace RevGame.Editor
{
    /// <summary>只公开固定无尽资产制作配方，不提供任意反射执行入口。</summary>
    public static class GameEndlessAutomation
    {
        /// <summary>按固定无尽配方保存经验条的铜边和对齐后的槽位。</summary>
        [RevAutomationAction("game.endless.experience-art", Environment = "edit", Keys = new string[0],
            Description = "在原无尽 HUD 对齐经验条底槽与实际填充")]
        public static object ConfigureExperienceBar(RevAutomationRequest request)
        {
            try
            {
                return new Result
                {
                    text = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true)
                        .GetMethod("ApplyExperienceBarArt").Invoke(null, null)
                };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error);
            }
        }

        /// <summary>调用无尽背景配方。landscapes 仅更新三地背景和转场，完整制作仍支持两步烘焙。</summary>
        [RevAutomationAction("game.endless.backdrop", Environment = "edit", Keys = new[] { "step" },
            Description = "landscapes 装配无尽三地和换景，prepare 及 install 用于重新烘焙")]
        public static object ConfigureBackdrop(RevAutomationRequest request)
        {
            try
            {
                return new Result
                {
                    text = (string)Type.GetType("RevGame.Editor.GameEndlessBackdropBuild, Assembly-CSharp-Editor", true)
                        .GetMethod("Configure").Invoke(null, new object[] { request.payloadJson })
                };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error);
            }
        }

        /// <summary>调用固定项目配方导入素材与修改原预制体；跨程序集只桥接已知方法，不执行外部脚本。</summary>
        [RevAutomationAction("game.endless.interaction", Environment = "edit", Keys = new string[0], Description = "装配手牌弹性曲线箭头、拖曳与长型突刺剑气，保留预制体GUID")]
        public static object Interaction(RevAutomationRequest request)
        {
            return new Result
            {
                text = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true).GetMethod("BuildInteraction").Invoke(null, null)
            };
        }

        /// <summary>从在线编辑器更新无尽入口的棋阵、操作按钮比例和开局预览布局。</summary>
        [RevAutomationAction("game.endless.formation-preview-layout", Environment = "edit", Keys = new string[0], Description = "在原无尽入口更新等比按钮和开局预览区域")]
        public static object FormationPreviewLayout(RevAutomationRequest request)
        {
            return new Result
            {
                text = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true)
                    .GetMethod("AddEntryFormationPreview").Invoke(null, null)
            };
        }

        /// <summary>用原无尽入口 prefab 保存三张选阵卡的材质，其他预制体和场景无需重建。</summary>
        [RevAutomationAction("game.endless.formation-foil", Environment = "edit", Keys = new string[0],
            Description = "将无尽圣坛三张棋阵卡接入现有箔面材质")]
        public static object FormationFoil(RevAutomationRequest request)
        {
            return new Result
            {
                text = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true)
                    .GetMethod("SaveFormationFoil").Invoke(null, null)
            };
        }

        /// <summary>调用固定预制体配方，更新通用弹窗、无尽经验条和围棋对局的迁移节点。</summary>
        [RevAutomationAction("game.message-box.art", Environment = "edit", Keys = new string[0],
            Description = "保存共用确认框和无尽经验条，更新围棋对局中已迁移的节点")]
        public static object ConfigureMessageBox(RevAutomationRequest request)
        {
            try
            {
                return new Result
                {
                    text = (string)Type.GetType("RevGame.Editor.GameMessageBoxBuild, Assembly-CSharp-Editor", true)
                        .GetMethod("Configure").Invoke(null, null)
                };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error);
            }
        }

        [RevAutomationAction("game.endless.publish", Environment = "edit", Keys = new string[0], Description = "通过项目已有发布入口复制已构建PC资源到StreamingAssets")]
        public static object Publish(RevAutomationRequest request)
        {
            return new Result
            {
                text = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true).GetMethod("Publish").Invoke(null, null)
            };
        }
        [Serializable] private sealed class Result
        {
            public string text;
        }
        [RevAutomationAction("game.endless.build", Environment = "edit", Keys = new string[0], Description = "制作无尽独立场景、HUD、入口、棋盘和共享Shader材质")]
        public static object Build(RevAutomationRequest request)
        {
            try
            {
                return new Result
                {
                    text = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true).GetMethod("Build").Invoke(null, null)
                };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.ToString() ?? error.ToString());
            }
        }
    }
}
