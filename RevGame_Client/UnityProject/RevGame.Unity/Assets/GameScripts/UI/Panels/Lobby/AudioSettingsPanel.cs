using Revolution;
using UnityEngine.Scripting;

namespace RevGame.UI
{
    /// <summary>保留已发布设置预制体引用的脚本名与 GUID，实际按 AudioSettingsPart 生命周期运行。</summary>
    [Preserve]
    [RevUIPart(AudioSettingsPart.ResourceRoot, AudioSettingsPart.ResourceName)]
    public sealed class AudioSettingsPanel : AudioSettingsPart
    {
    }
}
