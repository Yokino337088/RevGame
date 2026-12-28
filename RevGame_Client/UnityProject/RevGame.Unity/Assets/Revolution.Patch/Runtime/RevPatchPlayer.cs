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
        public static RevTask<RevPatchDelivery> OpenAsync(string latest, string rootTemplate, Func<bool> cancel = null)
        {
            return OpenLocalAsync(latest, rootTemplate, false, cancel);
        }

        /// <summary>
        /// 只判定是否需要抢在首屏前恢复本机版本。首次安装连更新基线都不读，旧安装目录不代表本版有补丁。
        /// 这里只选择时机；外部记录仍要经过完整的冷启动校验，绝不凭文件存在就启用它。
        /// </summary>
        public static bool RequiresLocalRestore()
        {
            string platform = Application.platform == RuntimePlatform.Android ? "Android" :
                Application.platform == RuntimePlatform.WindowsPlayer ? "PC" : null;
            if (platform == null)
            {
                return false;
            }
            TextAsset asset = null;
            try
            {
                string root = Path.Combine(Application.persistentDataPath, "RevPatch");
                if (!Directory.Exists(Path.Combine(root, platform, Channel)))
                {
                    return false;
                }
                asset = Resources.Load<TextAsset>("RevPatchBase");
                var basis = asset == null ? null : JsonUtility.FromJson<PlayerBase>(asset.text)?.baseline;
                if (basis == null || basis.platform != platform)
                {
                    return false;
                }
                basis.channel = Channel;
                return RevPatchStore.HasJournal(root, basis);
            }
            catch (Exception error)
            {
                RevLog.Warn("无法探测本地更新，优先使用内置首屏。" + error.Message, "RevPatch");
                return false;
            }
            finally
            {
                if (asset != null)
                {
                    Resources.UnloadAsset(asset);
                }
            }
        }

        /// <summary>早期探测与真正挂载均只使用编译期渠道。</summary>
#if REV_AUTOMATION
        private const string Channel = "preview";
#else
        private const string Channel = "release";
#endif

        /// <summary>
        /// 有本机事务的原生 Player 必须在 RevInitialize 之前调用。没有事务时可先打开内置 Loading，再登记同版分包。
        /// 后一种调用只能启用手动更新服务，不能热切版本。两种路径都只读本机，不向发布地址发请求。
        /// </summary>
        public static async RevTask<RevPatchDelivery> PrepareLocalAsync(Action register, string latest, string rootTemplate,
            bool rescue = false, Action<float> progress = null, RevCancellationToken token = null, bool installedOnly = false)
        {
            if (register == null)
            {
                throw new ArgumentNullException(nameof(register));
            }
            if (installedOnly != RevInitialize.IsInitialized || (installedOnly && rescue))
            {
                throw new InvalidOperationException("恢复联合版本必须早于资源初始化，内置登记只能在初始化之后");
            }
            token?.ThrowIfCancelled();
            if (!installedOnly)
            {
                register();
            }
            if (Application.platform != RuntimePlatform.Android && Application.platform != RuntimePlatform.WindowsPlayer)
            {
                return null;
            }
            // Android 的原包解析器必须位于更新覆盖层下面。完整包与精简包都从同一顺序安装。
            if (Application.platform == RuntimePlatform.Android)
            {
                await RevOfflineBundles.PrepareAndroidAsync(progress, token);
                token?.ThrowIfCancelled();
            }
            if (installedOnly)
            {
                // Loading 已经持有内置资源时，绝不替换它的映射和依赖。分包先于补丁会话，后者坏了仍能按需下载。
                RevBundleGroups.LockInstalledCatalog();
                await RevBundleGroups.InitializePlayerAsync();
                token?.ThrowIfCancelled();
                register();
                return await OpenLocalAsync(latest, rootTemplate, false, () => token?.IsCancelled == true, true);
            }
            try
            {
                await RevBundleGroups.InitializePlayerAsync();
                token?.ThrowIfCancelled();
                return await OpenLocalAsync(latest, rootTemplate, rescue, () => token?.IsCancelled == true);
            }
            catch
            {
                // 还没有资源句柄，撤掉半装配的目录与补丁，调用方才能安全打开内置 Loading。
                RevPatch.Reset();
                RevBundleGroups.AbortLocalStartup();
                throw;
            }
        }

        /// <summary>资源基线由已安装程序提供。只有宿主明确指定的本地救援才放弃挂起版本。</summary>
        private static async RevTask<RevPatchDelivery> OpenLocalAsync(string latest, string rootTemplate, bool rescue, Func<bool> cancel, bool installedOnly = false)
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
            local.baseline.channel = Channel;
#if REV_AUTOMATION
            config.PreviewKey = local.lanModulus;
#endif
            var delivery = new RevPatchDelivery(config);
            RevBundleGroups.ConfigureUpdates(text, platform, local.baseline.resourceVersion);
            if (installedOnly)
            {
                delivery.AttachInstalled();
            }
            else
            {
                await delivery.InitializeLocalAsync(rescue, cancel);
            }
            return delivery;
        }
    }
}
