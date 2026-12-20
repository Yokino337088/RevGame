using System;
using Revolution;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
namespace RevGame.Editor
{
    /// <summary>只公开固定无尽资产制作配方，不提供任意反射执行入口。</summary>
    public static class GameEndlessAutomation
    {
        /// <summary>先保存两份预制体，再将旧绿底移出战斗图集并核对无尽菜单的新增引用。</summary>
        [RevAutomationAction("game.endless.warm-art", Environment = "edit", Keys = new string[0], Description = "装配无尽暖褐底板及青白测试指令面板")]
        public static object WarmArt(RevAutomationRequest request)
        {
            var builder = Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true);
            builder.GetMethod("ImportWarmPlates").Invoke(null, null);
            builder.GetMethod("ImportGmSkin").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigureEndlessMenuAtlas();
            GameSpriteAtlasBuild.RefreshUsedAtlas("UIBattle");
            AssetDatabase.SaveAssets();
            return new Result { text = "已装配无尽三处底板与 GM 控件" };
        }

        /// <summary>只更新局内战斗控件，原面板保存成功后再按真实引用收集图集。</summary>
        [RevAutomationAction("game.endless.hud-art", Environment = "edit", Keys = new string[0],
            Description = "导入晨光棋院无尽战斗控件并更新无尽菜单图集")]
        public static object HudArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GameCombatUiBuild, Assembly-CSharp-Editor", true)
                .GetMethod("ImportEndlessHud").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigureEndlessMenuAtlas();
            AssetDatabase.SaveAssets();
            return new Result { text = "无尽战斗控件已装配" };
        }

        /// <summary>先写回无尽 HUD 的插画引用，再按预制体实际依赖收集图集成员。</summary>
        [RevAutomationAction("game.endless.pause-art", Environment = "edit", Keys = new string[0],
            Description = "从晨光棋院无字原图装配云庭沙漏暂停菜单，刷新无尽菜单图集")]
        public static object PauseArt(RevAutomationRequest request)
        {
            Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true)
                .GetMethod("ImportPauseArt").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigureEndlessMenuAtlas();
            AssetDatabase.SaveAssets();
            return new Result { text = "无尽暂停菜单已装配" };
        }

        /// <summary>渲染普通、长文案、保存重试三种排版。只设置预览副本，不触发对局和读写存档。</summary>
        [RevAutomationAction("game.endless.pause-preview", Environment = "edit", Keys = new string[0],
            Description = "离屏预览暂停菜单的三种画幅和震屏状态，输出到 Temp/EndlessPause")]
        public static object PausePreview(RevAutomationRequest request)
        {
            const string summary = "九路箭幕 · 万象眼阵 · 跃雷 Lv5 · 霜潮崩解";
            CapturePause("battle", 1920, 1080, summary, "继续战斗", false, false);
            CapturePause("wide", 2000, 900, "穿云弩 Lv5 · 灼心火 Lv5 · 守眼脉冲 Lv5\n跃雷 Lv5 · 寒息 Lv5 · 回锋 Lv5", "继续整备", true, false);
            CapturePause("retry", 1440, 1080, "存档未写入 · 可重试保存", "继续布阵", false, true);
            return new Result { text = "Temp/EndlessPause: battle.png, wide.png, retry.png" };
        }

        /// <summary>用与棋盘 HUD 相同的等比设计框摆放暂停页，隔离背景控件，便于核对文案与图标。</summary>
        private static void CapturePause(string name, int width, int height, string summary, string resume, bool shake, bool retry)
        {
            GameUiPreviewAutomation.CapturePrefab("Assets/GameRes/UI/Panel/Endless/EndlessHudPanel.prefab",
                "Temp/EndlessPause/" + name + ".png", width, height, true, hud =>
                {
                    Transform menu = hud.transform.Find("pauseMenu");
                    foreach (Transform child in hud.transform)
                    {
                        child.gameObject.SetActive(child == menu);
                    }
                    var design = new Vector2(1920f, 1080f);
                    Rect frame = RevUIViewport.FitDesignFrame(new Vector2(width, height), new Rect(0, 0, 1, 1), design);
                    RevUIViewport.ApplyDesignFrame((RectTransform)hud.transform, frame, design);
                    menu.Find("title").GetComponent<Text>().text = summary;
                    menu.Find("choice0/label").GetComponent<Text>().text = resume;
                    menu.Find("choice1/label").GetComponent<Text>().text = retry ? "重试保存并退出" : "保存并退出";
                    menu.Find("reroll/on").gameObject.SetActive(shake);
                    menu.Find("reroll/off").gameObject.SetActive(!shake);
                });
        }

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

        /// <summary>调用无尽背景配方。选阵流彩与局内三地可以分别制作。</summary>
        [RevAutomationAction("game.endless.backdrop", Environment = "edit", Keys = new[] { "step" },
            Description = "surfaces 烘焙局内序列帧与格纹，portal 更新选阵流彩，landscapes 装配局内三地和换景，prepare 及 install 用于重新烘焙")]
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

        /// <summary>先更新选阵页，再从真实依赖重建菜单图集，保留已停用的徽章原图。</summary>
        [RevAutomationAction("game.endless.formation-preview-layout", Environment = "edit", Keys = new string[0], Description = "在原无尽入口更新等比按钮和开局预览区域")]
        public static object FormationPreviewLayout(RevAutomationRequest request)
        {
            string result = (string)Type.GetType("RevGame.Editor.GameEndlessBuild, Assembly-CSharp-Editor", true)
                .GetMethod("AddEntryFormationPreview").Invoke(null, null);
            GameSpriteAtlasBuild.ConfigureEndlessMenuAtlas();
            return new Result { text = result };
        }

        /// <summary>兼容原有的流光制作命令，避免单独重配材质时恢复旧徽章。</summary>
        [RevAutomationAction("game.endless.formation-foil", Environment = "edit", Keys = new string[0],
            Description = "用局内木牌、主力棋子和立体流光重新装配无尽选阵页")]
        public static object FormationFoil(RevAutomationRequest request)
        {
            return FormationPreviewLayout(request);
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
