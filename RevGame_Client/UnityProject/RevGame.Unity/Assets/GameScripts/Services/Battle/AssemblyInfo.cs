using System.Runtime.CompilerServices;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
// 启动程序集内的开发自动化共用远征测试夹具及强化租约。
[assembly: InternalsVisibleTo("RevGame.Bootstrap")]
// 开发态的业务流程程序集负责设置隔离种子和进入指定章回，测试 Player 也会执行这两条流程。
[assembly: InternalsVisibleTo("RevGame.Runtime")]
#endif
