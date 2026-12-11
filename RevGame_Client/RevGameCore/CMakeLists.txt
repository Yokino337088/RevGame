# 要求支持本文件目标属性和生成器表达式的 CMake 版本。
cmake_minimum_required(VERSION 3.20)
# 定义只包含 C++ 的原生工程，宿主和 Unity 可分别构建和引用产物。
project(RevGameCore LANGUAGES CXX)
# 把各原生翻译单元编成动态库，向外暴露 GameCoreExport 声明的 C ABI。
add_library(RevGameCore SHARED
    # C ABI 桥适配宿主句柄、输入输出环和检查点调用。
    Source/GameCoreExport.cpp
    # 世界模块负责开局检查、连续帧步进和快照。
    Source/DuelWorld.cpp
    # 检查点模块负责逐字节保存和恢复完整世界。
    Source/DuelCheckpoint.cpp
    # 伤害模块从双方当帧状态判定命中并统一扣血。
    Source/DuelDamage.cpp
    # 定点数学模块为双方坐标和运动提供确定的溢出与舍入行为。
    Source/FixedPoint.cpp
    # 随机模块保存每局独立且可恢复的抽样序列。
    Source/DeterministicRandom.cpp)
# 静态表达式和整数运算使用 C++17 规则编译。
target_compile_features(RevGameCore PRIVATE cxx_std_17)
# 只给库的编译过程添加原生头文件路径。
target_include_directories(RevGameCore PRIVATE Include)
# MSVC 使用静态运行库，Debug 对应静态调试版，便于宿主部署单份 DLL。
set_property(TARGET RevGameCore PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
# 为 MSVC 和其他编译器选择各自认识的参数。
if(MSVC)
    # 启用较完整的警告，并按 UTF-8 读取中文注释与源文件。
    target_compile_options(RevGameCore PRIVATE /W4 /utf-8)
else()
    # GCC 或 Clang 保留常见警告，并提示不符合标准的扩展。
    target_compile_options(RevGameCore PRIVATE -Wall -Wextra -Wpedantic)
endif()
# 注册可由 CTest 发现和执行的回归入口。
enable_testing()
# 将生产 C ABI 的覆盖场景编译为独立的检查程序。
add_executable(RevGameCoreChecks Tests/PipeChecks.cpp)
# 数学与随机实现另外编入测试程序，直接核对未通过 ABI 导出的数值接口。
target_sources(RevGameCoreChecks PRIVATE Source/FixedPoint.cpp Source/DeterministicRandom.cpp)
# 测试与生产库使用同一 C++17 语言基线。
target_compile_features(RevGameCoreChecks PRIVATE cxx_std_17)
# 只在 MSVC 上附加该编译器的源文件编码选项。
if(MSVC)
    # 明确以 UTF-8 解析含中文注释的测试和直接编入的源文件。
    target_compile_options(RevGameCoreChecks PRIVATE /utf-8)
endif()
# 测试引用与生产库相同的协议和公开头文件。
target_include_directories(RevGameCoreChecks PRIVATE Include)
# 让测试实际链接生产动态库，走同一份 GameCore 导出函数。
target_link_libraries(RevGameCoreChecks PRIVATE RevGameCore)
# 以 DuelPipe 名称登记该可执行程序，供 CI 使用 CTest 调度。
add_test(NAME DuelPipe COMMAND RevGameCoreChecks)
