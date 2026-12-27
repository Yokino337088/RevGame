using System;
using System.IO;
using UnityEngine;
using UnityEngine.Scripting;

namespace Revolution
{
    /// <summary>把安装包自己的密钥、规则表和资源基线交给更新会话。玩家缓存不能冒充安装包。</summary>
    public static class RevPatchPlayer
    {
        /// <summary>打 Player 时的临时构建输入。资源清单由 RevBundleGroups 在同一份文本中独立读取。</summary>
        [Serializable, Preserve]
        private sealed class PlayerBase
        {
            /// <summary>云端逻辑发布公钥，只随安装包变更。</summary>
            public string modulus;
            /// <summary>局域网预览只接受另一把独立公钥，正式包不会使用它。</summary>
            public string lanModulus;
            /// <summary>本安装包已经原生编译的方法和对应的资源版本。</summary>
            public RevPatchRelease baseline;
        }

        /// <summary>关闭域重载时也要主动清空上一次 Play 的活动补丁，保留已登记的稳定方法入口。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPlayer()
        {
            RevPatch.Reset();
            RevPatch.CollectMetrics = false;
        }

        /// <summary>
        /// 宿主先注册所有生成桥，再准备离线包与 RevBundleGroups。确保在第一次读业务表之前等待本方法。
        /// 此入口只读随包文件与已经验签的本地缓存，不请求网络；Editor、WebGL 不读原生发布目录。
        /// </summary>
        public static async RevTask<RevPatchDelivery> OpenAsync(string latest, string rootTemplate, Func<bool> cancel = null)
        {
            string platform = Application.platform == RuntimePlatform.Android ? "Android" :
                Application.platform == RuntimePlatform.WindowsPlayer ? "PC" : null;
            if (platform == null)
            {
                return null;
            }
            var request = Resources.LoadAsync<TextAsset>("RevPatchBase");
            while (!request.isDone)
            {
                await RevTask.Yield();
            }
            if (!(request.asset is TextAsset data))
            {
                throw new InvalidDataException("本安装包缺少 RevPatch 更新基线，请用带基线的客户端。");
            }
            string text;
            try
            {
                text = data.text;
            }
            finally
            {
                Resources.UnloadAsset(data);
            }
            if (cancel?.Invoke() == true)
            {
                throw new OperationCanceledException();
            }
            var local = JsonUtility.FromJson<PlayerBase>(text);
            if (local?.baseline == null || local.baseline.platform != platform)
            {
                throw new InvalidDataException("内置更新表与实际平台不一致。");
            }
            // 渠道由编译标志决定，清单内的字段不能把正式包切换成预览包。
            var config = new RevPatchDeliveryConfig
            {
                Builtin = local.baseline,
                PublicKey = local.modulus,
                Latest = latest,
                RootTemplate = rootTemplate
            };
#if REV_AUTOMATION
            local.baseline.channel = "preview";
            config.PreviewKey = local.lanModulus;
#else
            local.baseline.channel = "release";
#endif
            var delivery = new RevPatchDelivery(config);
            RevBundleGroups.ConfigureUpdates(text, platform, local.baseline.resourceVersion);
            await delivery.InitializeAsync(cancel);
            return delivery;
        }
    }
}
