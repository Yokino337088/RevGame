using System.Runtime.CompilerServices;

// 编辑器复用 UI 输入模块选择，独立输入程序集复用运行时快照接线；两者都不进入业务公开门面。
[assembly: InternalsVisibleTo("Revolution.Editor")]
[assembly: InternalsVisibleTo("Revolution.InputSystem")]
