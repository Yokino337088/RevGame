using System;
using Revolution.Editor;

namespace RevGame.Editor
{
    /// <summary>固定设置制作与验收接口；资源构建程序集不能直接引用默认游戏程序集，通过固定类型转发。</summary>
    public static class GameAudioSettingsAutomation
    {
        [RevAutomationAction("game.audio-settings.configure", Environment = "edit", Keys = new string[0], Description = "制作声音设置预制体和三个场景UI入口")]
        public static object Configure(RevAutomationRequest request) { return Call("Configure"); }
        [RevAutomationAction("game.audio-settings.check", Environment = "edit", Keys = new string[0], Description = "隔离保存键验证玩家音量设置与默认120%")]
        public static object Check(RevAutomationRequest request) { return Call("CheckPersistence"); }
        [RevAutomationAction("game.audio-settings.preview", Environment = "edit", Keys = new string[0], Description = "隔离真实AB设置面板渲染与滑杆/静音回调检查，不切场景")]
        public static object Preview(RevAutomationRequest request) { return Call("Preview"); }
        /// <summary>沿用真实 PC 包的设置预制体，只出本次字体和间距的离屏画面。</summary>
        [RevAutomationAction("game.audio-settings.preview-layout", Environment = "edit", Keys = new string[0], Description = "真实PC包与运行时布局合并，离屏绘制声音设置和远征重放行")]
        public static object PreviewLayout(RevAutomationRequest request)
        {
            return Call("PreviewLayout");
        }
        [RevAutomationAction("game.audio-settings.slider-layout", Environment = "edit", Keys = new string[0], Description = "只调整已有声音滑杆尺寸，保留用户图片和其它控件布局")]
        public static object SliderLayout(RevAutomationRequest request) { return Call("AdjustSlider"); }

        /// <summary>在在线编辑器中更新正式声音设置预制体的两路滑杆。</summary>
        [RevAutomationAction("game.audio-settings.sfx-layout", Environment = "edit", Keys = new string[0], Description = "在原设置预制体追加独立的游戏音效滑杆")]
        public static object SfxLayout(RevAutomationRequest request)
        {
            return Call("AddSoundEffects");
        }
        /// <summary>为现有设置预制体追加桌面显示控制，保留音量控件。</summary>
        [RevAutomationAction("game.audio-settings.display-modes", Environment = "edit", Keys = new string[0], Description = "追加窗口和全屏设置按钮")]
        public static object DisplayModes(RevAutomationRequest request)
        {
            return Call("AddDisplayModes");
        }
        /// <summary>统一四种玩家设置入口的齿轮外观，保留设置面板内容和既有点击绑定。</summary>
        [RevAutomationAction("game.audio-settings.entry-skins", Environment = "edit", Keys = new string[0], Description = "应用大厅、选关、章节战斗和 Gal 剧情的绿色齿轮入口")]
        public static object EntrySkins(RevAutomationRequest request)
        {
            GameGalArtBuild.ConfigureSettingsEntry();
            return Call("ApplyEntrySkins");
        }
        private static object Call(string method)
        {
            Type type = Type.GetType("RevGame.Editor.GameAudioSettingsBuild, Assembly-CSharp-Editor", true);
            try { return new Result { text = (string)type.GetMethod(method).Invoke(null, null) }; }
            catch (System.Reflection.TargetInvocationException error) { throw error.InnerException ?? error; }
        }
        [Serializable] private sealed class Result { public string text; }
    }
}
