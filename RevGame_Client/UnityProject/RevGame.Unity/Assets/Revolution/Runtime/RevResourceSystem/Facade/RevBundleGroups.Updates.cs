using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Revolution
{
    /// <summary>
    /// 为宿主的联合更新提供分阶段接口。资源模块只管理 AB，不解释代码，也不自行改写联合版本。
    /// Lite 保留未安装组，Full 仅覆盖和安装包不同的可选文件。两个版本都沿用首包的依赖图。
    /// </summary>
    public static partial class RevBundleGroups
    {
        /// <summary>开启联合更新时，完整包以离线包为底，差异包由当前路由优先读取。</summary>
        private static bool _updateFull;

        /// <summary>记录本次启动装配的基线，防止重复初始化把自己的解析委托再次串入。</summary>
        private static Delivery _updateBase;

        /// <summary>保存按文件内容去重之后真正要传输的清单，整个计划只属于当前检查或下载。</summary>
        private sealed class UpdatePlan
        {
            /// <summary>已经验签且和安装版结构一致的目标资源清单。</summary>
            internal Delivery Target;
            /// <summary>只含磁盘缺损并且玩家已安装过的文件。</summary>
            internal readonly List<Entry> Missing = new List<Entry>();
            /// <summary>待下载的完整文件字节数，重试续传复用已落盘的分片。</summary>
            internal long Bytes;
        }

        /// <summary>
        /// 离线缓存、InitializePlayerAsync 完成后调用。json 来自随包交付的可信资料，禁止传入远端文本。
        /// 只在冷启动挂接一次。Full 不会因此启用玩法入口分包下载，原有的本地依赖继续由首包解析器接管。
        /// </summary>
        public static void ConfigureUpdates(string json, string platform, string version)
        {
            if (Busy || (platform != "PC" && platform != "Android"))
            {
                throw new InvalidOperationException("当前不能装配资源更新。");
            }
            var plan = JsonUtility.FromJson<Manifest>(json)?.delivery;
            if (plan == null || plan.files == null || plan.version != version || !RevOfflineBundles.IsHash(version)
                || !RevOfflineBundles.IsHash(plan.compatibility) || string.IsNullOrEmpty(plan.modulus))
            {
                throw new InvalidDataException("内置资源更新清单不完整。");
            }
            if (_updateBase != null)
            {
                if (_updateBase.version != version || _updateBase.modulus != plan.modulus)
                {
                    throw new InvalidOperationException("不能在游戏运行中切换安装包基线。");
                }
                return;
            }
            // Lite 的内置目录已由 InitializePlayerAsync 校验。首次升级时以联合版本文件为唯一生效依据。
            if (Enabled)
            {
                if (_builtin.version != version || _builtin.compatibility != plan.compatibility || _builtin.modulus != plan.modulus)
                {
                    throw new InvalidDataException("分包和代码的安装基线不一致。");
                }
                _updateFull = false;
                _updateBase = _builtin;
            }
            else
            {
                _folder = platform == "PC" && !Application.isEditor
                    ? Path.Combine(Path.GetDirectoryName(Application.dataPath), "HotUpdate", "PC")
                    : Path.Combine(Application.persistentDataPath, "HotUpdate", platform);
                // 完整包没有被剥离的资源。不能把它们当作需要另行下载的可选文件。
                _updateFull = true;
                _builtin = _updateBase = plan;
                _previous = RevABLoader.BundlePathResolver;
                RevABLoader.BundlePathResolver = Resolve;
            }
            RestoreBuiltin();
        }

        /// <summary>检查版本与当前资源是否兼容，并累计当前确实缺少的已安装内容。不会写入活动版本。</summary>
        public static async RevTask<long> PlanUpdateAsync(string resources, string version, Func<bool> cancel)
        {
            BeginUpdate();
            try
            {
                var plan = await BuildUpdatePlanAsync(resources, version, cancel);
                return plan.Bytes;
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>
        /// 先重算缺失文件以接纳检查后的缓存变化，仍使用检查时的同一份签名清单。
        /// 落盘后不切换路由，由上层等逻辑和资源都到齐才提交统一的待激活版本。
        /// </summary>
        public static async RevTask StageUpdateAsync(string resources, string version, Action<long, long> progress, Func<bool> cancel)
        {
            BeginUpdate();
            try
            {
                var plan = await BuildUpdatePlanAsync(resources, version, cancel);
                if (plan.Missing.Count > 0)
                {
                    Directory.CreateDirectory(_folder);
                    await FetchBatchAsync(plan.Target.root, plan.Missing, plan.Bytes, progress, cancel);
                }
                CheckCancel(cancel);
                progress?.Invoke(plan.Bytes, plan.Bytes);
            }
            finally
            {
                Busy = false;
#if UNITY_EDITOR
                _abort = false;
#endif
            }
        }

        /// <summary>冷启动时只读本地。文件缺失不能让 Full 悄悄混用同名旧包，Lite 仍由玩法入口逐组把关。</summary>
        public static async RevTask MountUpdateAsync(string resources, string version)
        {
            BeginUpdate();
            try
            {
                var target = ReadUpdate(resources, version);
                var mounted = new Dictionary<string, string>(StringComparer.Ordinal);
                await RevOfflineBundles.DiskAsync(() =>
                {
                    for (int i = 0; i < target.files.Length; i++)
                    {
                        var file = target.files[i];
                        if (_updateFull && file.sha256 == _updateBase.files[i].sha256)
                        {
                            continue;
                        }
                        string path = Local(file);
                        if (ReuseOrVerify(path, file))
                        {
                            mounted.Add(file.name, path);
                        }
                        else if (_updateFull)
                        {
                            throw new InvalidDataException("完整包的更新文件缺失或损坏，已拒绝启用 " + file.name);
                        }
                    }
                });
                // 所有可能抛错的检查都完成后再替换。此时尚未读业务数据，也没有旧玩法句柄。
                Routes.Clear();
                foreach (var pair in mounted)
                {
                    Routes.Add(pair.Key, pair.Value);
                }
                _delivery = _updateFull ? null : target;
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>仅供启动恢复使用。移除本次覆盖，保留旧文件供重新下载和用户回退时复用。</summary>
        public static void RestoreBuiltin()
        {
            if (_updateBase == null)
            {
                return;
            }
            if (Busy)
            {
                throw new InvalidOperationException("下载中不能恢复资源基线。");
            }
            Routes.Clear();
            _delivery = _updateFull ? null : _updateBase;
        }

        /// <summary>沿用原有分包锁，防止预取、下载页和版本更新同时写同一断点。</summary>
        private static void BeginUpdate()
        {
            if (_updateBase == null || Busy)
            {
                throw new InvalidOperationException("资源基线未准备好，或另一个下载任务正在运行。");
            }
            Busy = true;
        }

        /// <summary>代码清单必须精确指定资源版本，下载地址、目录兼容性和每项内容还要通过资源公钥验证。</summary>
        private static Delivery ReadUpdate(string resources, string version)
        {
            var target = Verify(resources);
            if (target.version != version || !RevOfflineBundles.IsHash(version) ||
                !Uri.TryCreate(target.root, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 || uri.Query.Length > 0 ||
                !target.root.EndsWith("/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("联合版本与资源签名目录不一致。");
            }
            return target;
        }

        /// <summary>按物理文件确定保留范围。共享包只计算一次，未安装的章节不会因检查代码而被补齐。</summary>
        private static async RevTask<UpdatePlan> BuildUpdatePlanAsync(string resources, string version, Func<bool> cancel)
        {
            CheckCancel(cancel);
            var plan = new UpdatePlan { Target = ReadUpdate(resources, version) };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            await RevOfflineBundles.DiskAsync(() =>
            {
                for (int i = 0; i < plan.Target.files.Length; i++)
                {
                    var next = plan.Target.files[i];
                    // 校验过目录结构，所以下标对齐。Full 只能与内置包比较，Lite 要跟当前安装的版本比。
                    if (_updateFull ? next.sha256 == _updateBase.files[i].sha256 : !File.Exists(Local(_delivery.files[i])))
                    {
                        continue;
                    }
                    if (seen.Add(next.sha256) && !ReuseOrVerify(Local(next), next))
                    {
                        plan.Bytes = checked(plan.Bytes + next.size);
                        plan.Missing.Add(next);
                    }
                }
            });
            CheckCancel(cancel);
            return plan;
        }
    }
}
