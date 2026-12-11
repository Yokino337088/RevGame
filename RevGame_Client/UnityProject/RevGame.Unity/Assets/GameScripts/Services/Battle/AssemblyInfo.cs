using System.Runtime.CompilerServices;

// 正式业务流程读取、恢复和验证远征回合快照，访问权限在编辑器和正式包保持一致。
[assembly: InternalsVisibleTo("RevGame.Runtime")]

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
// 启动程序集内的开发自动化共用远征测试夹具及强化租约。
[assembly: InternalsVisibleTo("RevGame.Bootstrap")]
#endif
