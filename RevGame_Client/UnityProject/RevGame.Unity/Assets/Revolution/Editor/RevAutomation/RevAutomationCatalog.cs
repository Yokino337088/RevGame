// 编辑器实际安装的能力目录。可选包只在真正注册后出现。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Revolution.Editor
{
    [Serializable]
    public sealed class RevAutomationCapability
    {
        public string id;
        public string description;
        public string environment;
        public string[] keys;
        public bool confirm;
        public bool resumesAfterReload;
        /// <summary>由 DTO 生成的输入 Schema，空值表示使用旧清单。</summary>
        public string inputSchemaJson;
        /// <summary>由 DTO 生成的输出 Schema，空值表示没有输出描述。</summary>
        public string outputSchemaJson;
        /// <summary>真实注册声明只读的扩展动作，旧动作仍可从清单补充。</summary>
        public bool readOnly;
    }

    public static class RevAutomationCatalog
    {
        // 离线 commands.json 用于 CLI 帮助，不能证明目标工程已安装扩展包。
        // 这里在 Unity 内通过 TypeCache 读取真实特性注册，再把实际能力回给 Agent。
        // 新增动作时：声明特性 → 校验 payload → 复用窗口背后的服务 → 返回结构化结果。
        // 与 CLI commands.json 的既有核心动作保持一致；新增动作使用特性注册。
        private static readonly RevAutomationCapability[] Builtins =
        {
            new RevAutomationCapability { id = "editor.status", description = "工程、Play、编译和 GM 状态", environment = "either", keys = new string[] {  } },
            new RevAutomationCapability { id = "editor.play", description = "进入 Play，可指定场景；等待两帧", environment = "live", keys = new string[] { "scene" } },
            new RevAutomationCapability { id = "editor.stop", description = "停止 Play", environment = "live", keys = new string[] {  } },
            new RevAutomationCapability { id = "editor.refresh", description = "刷新 AssetDatabase", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "editor.menus", description = "发现实际安装的 Revolution 菜单", environment = "either", keys = new string[] {  } },
            new RevAutomationCapability { id = "editor.menu", description = "打开六类工具窗口；执行操作用专用动作", environment = "live", keys = new string[] { "path" } },
            new RevAutomationCapability { id = "ab.config", description = "读取 AB 配置", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.configure", description = "局部修改 AB 配置字段", environment = "edit", keys = new string[] { "configJson" } },
            new RevAutomationCapability { id = "ab.scan", description = "读取分包布局", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.validate", description = "资源与平台 Shader 校验", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "batch.call", description = "同帧顺序执行最多 64 步，支持结构化参数、结果引用、断言及只校验", environment = "either", keys = new string[] { "steps", "stopOnError", "validateOnly" } },
            new RevAutomationCapability { id = "ab.build", description = "收集、校验、构建、映射与首包拷贝", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "ab.build-incremental", description = "显式 target；复用 Unity 缓存并生成完整主清单及映射，不发布、不修改团队配置", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "ab.publish-incremental", description = "显式 target；从已完成的构建增量替换 StreamingAssets，返回更新和移除计数", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "ab.map", description = "仅生成映射和路径常量", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.res-paths", description = "生成资源路径常量", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.sound-paths", description = "生成音效路径常量", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.check-map", description = "检查运行期映射一致性", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "ab.dependencies", description = "包依赖、共享资源、循环依赖", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.sizes", description = "按包估算源文件及其依赖源文件体积", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.artifacts", description = "列出实际打包文件与字节数", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "ab.snapshot", description = "记录当前布局为基准", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.diff", description = "比较基准与当前布局；baseline=last-build 表示与上次打包对比", environment = "edit", keys = new string[] { "baseline" } },
            new RevAutomationCapability { id = "ab.mark", description = "创建/移动资源到分包；空 bundle 清除显式标记", environment = "edit", keys = new string[] { "assets", "bundle" } },
            new RevAutomationCapability { id = "ab.mark-source", description = "查询资源的显式/继承标记来源", environment = "edit", keys = new string[] { "path" } },
            new RevAutomationCapability { id = "ab.rename", description = "按包名前缀改名或移动层级", environment = "edit", keys = new string[] { "bundle", "newBundle" } },
            new RevAutomationCapability { id = "ab.delete", description = "按包名前缀移除标记，资源仍保留", environment = "edit", keys = new string[] { "bundle" } },
            new RevAutomationCapability { id = "ab.clean-names", description = "清理闲置包名", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.sync", description = "强制同步标记和缓存", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "ab.overlay", description = "切换 Project 窗口包标记显示", environment = "edit", keys = new string[] { "enabled" } },
            new RevAutomationCapability { id = "ab.copy", description = "按已启用配置拷贝首包", environment = "edit", keys = new string[] { "target" } },
            new RevAutomationCapability { id = "ab.mode", description = "切换编辑器 AB 加载模式", environment = "edit", keys = new string[] { "enabled" } },
            new RevAutomationCapability { id = "excel.settings", description = "读取团队及个人导表设置", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "excel.configure", description = "修改团队及个人导表设置", environment = "edit", keys = new string[] { "configJson", "userConfigJson" } },
            new RevAutomationCapability { id = "excel.read", description = "读取并校验 Excel", environment = "edit", keys = new string[] { "sources", "recursive" } },
            new RevAutomationCapability { id = "excel.plan", description = "预览导出变更", environment = "edit", keys = new string[] { "sources", "recursive" } },
            new RevAutomationCapability { id = "excel.export", description = "全量或仅数据导出，移除旧表需要 confirm；skipInvalid 跳过有错的表继续导出", environment = "edit", keys = new string[] { "sources", "recursive", "dataOnly", "force", "skipInvalid" } },
            new RevAutomationCapability { id = "excel.mark", description = "标记配置表数据目录", environment = "edit", keys = new string[] { "bundle" } },
            new RevAutomationCapability { id = "excel.orphans", description = "列出旧数据文件", environment = "edit", keys = new string[] { "sources", "recursive" } },
            new RevAutomationCapability { id = "excel.clean", description = "移除已确认的旧数据文件", environment = "edit", keys = new string[] { "sources", "recursive" } },
            new RevAutomationCapability { id = "ui.scan", description = "扫描预制体控件及支持的事件", environment = "edit", keys = new string[] { "prefab" } },
            new RevAutomationCapability { id = "ui.preview", description = "预览面板代码", environment = "edit", keys = new string[] { "prefab", "className", "nameSpace", "outputFolder", "layer", "useAttributes", "controls" } },
            new RevAutomationCapability { id = "ui.generate", description = "生成面板代码；禁止覆盖业务文件", environment = "edit", keys = new string[] { "prefab", "className", "nameSpace", "outputFolder", "layer", "useAttributes", "controls" } },
            new RevAutomationCapability { id = "platform.resources", description = "首包 Resources 体积审计", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "platform.linkxml", description = "生成业务裁剪保护；覆盖手写文件需要 confirm", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "demo.ui-prefabs", description = "生成全部 UI 演示预制体", environment = "edit", keys = new string[] {  } },
            new RevAutomationCapability { id = "gm.list", description = "列出实际 GM 及参数、高危标记、注册错误；refresh=true 重新扫描", environment = "either", keys = new string[] { "refresh" } },
            new RevAutomationCapability { id = "gm.exec", description = "执行一条 GM；高危指令需要 confirm", environment = "live", keys = new string[] { "command", "catalogRevision" } },
            new RevAutomationCapability { id = "scenario.run", description = "通用业务循环、条件、断言、清理与采样", environment = "live", keys = new string[] { "name", "repeat", "warmup", "setup", "steps", "cleanup", "teardown", "stopOnFailure", "failOnUnityError", "thresholds" } },
        };

        [Serializable] private sealed class CatalogResult
        {
            public int protocol = 1;
            public string version = "2.0.0";
            public RevAutomationCapability[] actions;
            public string[] errors;
        }

        private sealed class Entry
        {
            public MethodInfo Method;
            public RevAutomationCapability Capability;
            public bool Invalid;
            /// <summary>类型化注册失败的原因，供目录检查给出可定位的诊断。</summary>
            public string ContractError;
        }

        // 动作特性在当前脚本域内固定。索引只存元数据，域重载后重建，不缓存业务结果。
        private static readonly Dictionary<string, RevAutomationCapability> BuiltinIndex =
            Builtins.ToDictionary(item => item.id, StringComparer.Ordinal);
        private static readonly Lazy<Dictionary<string, Entry>> Extensions =
            new Lazy<Dictionary<string, Entry>>(BuildExtensionIndex);

        /// <summary>发现当前域的显式注册，隔离重复、签名错误或 DTO 结构不受支持的动作。</summary>
        private static Dictionary<string, Entry> BuildExtensionIndex()
        {
            var result = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (MethodInfo method in TypeCache.GetMethodsWithAttribute<RevAutomationActionAttribute>())
            {
                var attr = method.GetCustomAttribute<RevAutomationActionAttribute>();
                string name = attr.Name ?? "";
                if (result.TryGetValue(name, out var existing))
                {
                    existing.Invalid = true;
                    continue;
                }
                var entry = new Entry
                {
                    Method = method,
                    Invalid = string.IsNullOrWhiteSpace(name) || !Valid(method) || BuiltinIndex.ContainsKey(name)
                };
                if (!entry.Invalid)
                {
                    try
                    {
                        entry.Capability = Describe(attr);
                    }
                    catch (ArgumentException error)
                    {
                        entry.Invalid = true;
                        entry.ContractError = error.Message;
                    }
                }
                result.Add(name, entry);
            }
            return result;
        }

        [RevAutomationAction("editor.capabilities", Environment = "either", Keys = new string[0], Description = "当前工程真正安装的动作、参数和运行条件")]
        public static object Discover(RevAutomationRequest request)
        {
            var entries = Extensions.Value;
            return new CatalogResult
            {
                actions = Builtins.Where(b => b.id != "demo.ui-prefabs" || TypeCache.GetMethodsWithAttribute<MenuItem>()
                    .Any(m => m.GetCustomAttributes<MenuItem>().Any(a => a.menuItem == "Revolution.Tools/Demo/生成 UI 演示预制体（全部）")))
                    .Concat(entries.Values.Where(entry => !entry.Invalid).Select(entry => entry.Capability))
                    .OrderBy(c => c.id, StringComparer.Ordinal).ToArray(),
                errors = entries.Where(pair => pair.Value.Invalid)
                    .Select(pair => string.IsNullOrEmpty(pair.Value.ContractError)
                        ? "重复或签名无效的自动化动作：" + pair.Key
                        : "动作契约无效：" + pair.Key + "，" + pair.Value.ContractError).ToArray()
            };
        }

        private static bool Valid(MethodInfo method) => method.IsStatic && method.ReturnType != typeof(void)
            && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(RevAutomationRequest);

        /// <summary>类型化动作直接从 DTO 导出参数键和 Schema，老动作继续读取原有 Keys。</summary>
        private static RevAutomationCapability Describe(RevAutomationActionAttribute attr)
        {
            var input = attr.InputType == null ? null : RevAutomationContract.Describe(attr.InputType);
            var output = attr.OutputType == null ? null : RevAutomationContract.Describe(attr.OutputType);
            return new RevAutomationCapability
            {
                id = attr.Name,
                description = attr.Description,
                environment = attr.Environment,
                keys = input == null ? attr.Keys : RevAutomationJson.Object(input["properties"]).Keys.ToArray(),
                inputSchemaJson = input == null ? null : RevAutomationJson.Write(input),
                outputSchemaJson = output == null ? null : RevAutomationJson.Write(output),
                confirm = attr.Confirm,
                resumesAfterReload = attr.ResumeAfterReload,
                readOnly = attr.ReadOnly
            };
        }

        /// <summary>
        /// 查询动作声明的运行环境（edit / either / live / play）。未登记返回 null。
        /// 批量执行要靠它判断某一步能不能在同一帧里安全跑完。
        /// </summary>
        public static string EnvironmentOf(string action)
        {
            return CapabilityOf(action)?.environment;
        }

        /// <summary>只读接口说明，供活动日志解释命令用途；未注册返回 null，不凭名字编造功能。</summary>
        public static string DescriptionOf(string action)
        {
            return CapabilityOf(action)?.description;
        }

        private static RevAutomationCapability CapabilityOf(string action)
        {
            if (string.IsNullOrEmpty(action))
            {
                return null;
            }
            if (BuiltinIndex.TryGetValue(action, out var builtin))
            {
                return builtin;
            }
            return Extensions.Value.TryGetValue(action, out var entry) && !entry.Invalid ? entry.Capability : null;
        }

        private static Entry FindExtension(string action)
        {
            if (string.IsNullOrEmpty(action) || !Extensions.Value.TryGetValue(action, out var entry))
            {
                return null;
            }
            if (entry.Invalid)
            {
                throw new InvalidOperationException("重复或签名无效的自动化动作：" + action);
            }
            return entry;
        }

        public static MethodInfo Extension(string action)
        {
            return FindExtension(action)?.Method;
        }

        public static void ValidatePayload(RevAutomationRequest request)
        {
            ValidatePayload(request, false);
        }

        internal static void ValidatePayload(RevAutomationRequest request, bool allowReferences)
        {
            var entry = FindExtension(request.action);
            RevAutomationPayload.Validate(request, entry?.Capability.keys ?? CapabilityOf(request.action)?.keys, allowReferences);
        }

        /// <summary>验证实际编辑器环境、显式许可和解析后的类型契约，然后调用业务动作。</summary>
        public static object Invoke(MethodInfo method, RevAutomationRequest request)
        {
            var attr = method.GetCustomAttribute<RevAutomationActionAttribute>();
            if (attr.Environment == "edit") { RevAutomationActions.RequireEditMode(); }
            if ((attr.Environment == "live" || attr.Environment == "play") && Application.isBatchMode)
            { throw new InvalidOperationException("此动作需要在线图形编辑器：" + request.action); }
            if (attr.Environment == "play" && (!EditorApplication.isPlaying || EditorApplication.isPaused))
            { throw new InvalidOperationException("此动作需要未暂停的 Play：" + request.action); }
            if (attr.Confirm && !request.confirm) { throw new InvalidOperationException("此动作需要 --confirm：" + request.action); }
            string schema = CapabilityOf(request.action)?.inputSchemaJson;
            if (!string.IsNullOrEmpty(schema))
            {
                var input = RevAutomationJson.Object(RevAutomationJson.Parse(schema));
                RevAutomationJson.Validate(RevAutomationJson.Parse(request.payloadJson), input);
            }
            try { return method.Invoke(null, new object[] { request }); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        public static RevAutomationOperation Resume(RevAutomationRequest request)
        {
            // 只有明确声明 ResumeAfterReload 的“等待型动作”允许恢复。
            // 普通导出/打包/业务变更不能在重载后再次 Invoke，否则可能重复产生副作用。
            var method = Extension(request.action);
            if (method == null || !method.GetCustomAttribute<RevAutomationActionAttribute>().ResumeAfterReload) { return null; }
            return Invoke(method, request) as RevAutomationOperation;
        }
    }
}
