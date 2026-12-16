using System;
using System.Collections.Generic;
using Revolution.Editor;
using UnityEditor;
using UnityEditor.Compilation;

namespace RevGame.Editor
{
    /// <summary>验证 HTTP 在途工单跨脚本域恢复，只允许编辑态显式请求，不运行游戏或修改资源。</summary>
    public static class GameReloadAutomation
    {
        /// <summary>静态字段随脚本域重建，不能用跨域存活的进程号代替。</summary>
        private static readonly string Domain = Guid.NewGuid().ToString("N");

        /// <summary>只在第一次接单时请求编译。恢复入口只能等原请求，不能重放编译副作用。</summary>
        [RevAutomationAction("game.recovery.reload", Environment = "edit", Keys = new string[0],
            Confirm = true, ResumeAfterReload = true, Description = "一次主动编译并核对在途请求跨脚本域恢复")]
        public static object Reload(RevAutomationRequest request)
        {
            if (!request.memoryTransport || string.IsNullOrEmpty(request.id))
            {
                throw new InvalidOperationException("仅支持在线 HTTP 工单");
            }
            return new ReloadWait(request.id);
        }

        /// <summary>保存一次编译的起始域，跨域后只核对同一工单的终态。</summary>
        private sealed class ReloadWait : RevAutomationOperation
        {
            /// <summary>原工单身份，随最终回执返回。</summary>
            private readonly string _id;
            /// <summary>SessionState 在同一编辑器会话内跨域保留。</summary>
            private readonly string _key;
            /// <summary>提交编译时的脚本域标识。</summary>
            private readonly string _start;

            /// <summary>先登记后提交，避免恢复时再次触发完整重编。</summary>
            internal ReloadWait(string id)
            {
                _id = id;
                _key = "RevGame.ReloadProbe." + id;
                _start = SessionState.GetString(_key, "");
                if (_start.Length != 0)
                {
                    return;
                }
                _start = Domain;
                SessionState.SetString(_key, Domain);
                try
                {
                    CompilationPipeline.RequestScriptCompilation(RequestScriptCompilationOptions.CleanBuildCache);
                }
                catch
                {
                    SessionState.EraseString(_key);
                    throw;
                }
            }

            /// <summary>域真的更换后才放行。编译失败立即返回，不把旧域空闲当成功。</summary>
            public override bool Tick()
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                {
                    return false;
                }
                if (EditorUtility.scriptCompilationFailed)
                {
                    Success = false;
                    Message = "跨域验收期间脚本编译失败";
                    return true;
                }
                if (Domain == _start)
                {
                    return false;
                }
                Result = new Dictionary<string, object>
                {
                    ["requestId"] = _id, ["startDomain"] = _start, ["endDomain"] = Domain
                };
                return true;
            }

            /// <summary>正常领取、取消或超时都由原工单统一撤销记录。</summary>
            public override void Dispose()
            {
                SessionState.EraseString(_key);
            }
        }
    }
}
