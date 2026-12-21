#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
namespace RevGame.Endless
{
    /// <summary>仅开发环境的窄入口。动作调用真实玩家服务，查询结构化只读；测试新局强制隔离保存。</summary>
    public static class EndlessAutomation
    {
        /// <summary>保存所有者，供诊断用例读取。</summary>
        private static readonly object Owner = new object();
        /// <summary>空状态使用的固定文字或标识。</summary>
        private const string Empty = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
        /// <summary>在隔离无尽局的暂停页验收开关，注册和注销使用同一个完整命令名。</summary>
        private const string ScreenShakeCommand = "无尽/屏幕抖动";
        /// <summary>只读查看实际渲染的按钮和滑块，不更改暂停或存档状态。</summary>
        private const string PauseViewCommand = "无尽/暂停界面";
        /// <summary>供诊断用例执行业务操作和读取状态的服务引用。</summary>
        private static EndlessService Service
        {
            get
            {
                return RevServices.GetRequired<EndlessService>();
            }
        }
        /// <summary>启动时登记无尽入口、暂停界面查询、隔离震屏开关及规则检查。退出时统一注销。</summary>
        public static void Register()
        {
#if UNITY_EDITOR
            // 真实场地中仅隔离局允许替换棋阵。结束走无尽返回大厅，场地释放时清理探针。
            RevGM.Register("性能/无尽渲染造局", "隔离布阵局建立二十四道三星剑气、十二盾与四百八十敌", _ =>
            {
                Service.PrepareRenderLoad();
                return "ready";
            });
            // 仅在隔离局对照方形与外切几何，离场自动恢复。
            RevGM.Register("性能/剑气几何", "true 试用外切十六边形，false 恢复原四角",
                args => UnityEngine.Object.FindObjectOfType<EndlessArena>().CompareAuraGeometry(Service, args.Bool(0, false)),
                RevGMArg.Bool("外切", false));
            // 读取实际序列帧透明度，返回每帧保留面积。
            RevGM.Register("性能/敌群裁边", "true 测量并收缩透明边，false 恢复原图",
                args => RevAutomationJson.Write(UnityEngine.Object.FindObjectOfType<EndlessArena>().CompareCrop(Service, args.Bool(0, false))),
                RevGMArg.Bool("裁边", false));
            // 同一组屏外轨迹对比完整提交和保守剔除。
            RevGM.Register("性能/敌群视口", "先 false 留下屏外参照，再 true 开启剔除。重新造局恢复位置",
                args => UnityEngine.Object.FindObjectOfType<EndlessArena>().CompareViewport(Service, args.Bool(0, true)),
                RevGMArg.Bool("裁剪", true));
            RevGM.Register("性能/无尽渲染采样", "按实际场景网格轮转测量五组 GPU 时间戳",
                _ => RevAutomationJson.Write(UnityEngine.Object.FindObjectOfType<EndlessArena>().StartRenderProbe(Service)));
            // 隔离对照只替换离屏材质，零分辨率为同一相位的原始路径。
            RevGM.Register("性能/剑气分层", "0 原图，256 四向，257 单通道，258 独立方向，259 隐式采样，260 单通道圆内，261 原图圆内，262 正式材质，512 至 4096 二次幂为双通道。相位毫秒，闪光百分数",
                args => RevAutomationJson.Write(UnityEngine.Object.FindObjectOfType<EndlessArena>().StartRenderProbe(Service,
                    args.Int(0, 0), args.Int(1, 1250), args.Int(2, 0))), RevGMArg.Int("分辨率", 0), RevGMArg.Int("相位", 1250), RevGMArg.Int("闪光", 0));
            RevGM.Register("性能/无尽渲染结果", "读取最近一轮 GPU 分层毫秒数",
                _ => RevAutomationJson.Write(UnityEngine.Object.FindObjectOfType<EndlessArena>()?.ProbeResult));
#endif
            RevGM.Register(PauseViewCommand, "只读查看暂停界面是否显示、三个按钮文字和屏幕抖动滑块", args => PauseView());
            RevGM.Register("无尽/进入测试局", "从大厅经正式流程进入固定种子隔离无尽局", args =>
            {
                if (!RevServices.GetRequired<GameFlow>().EnterEndless(0, 0, 1101, false, true))
                {
                    throw new RevGMUsageException(RevServices.GetRequired<GameFlow>().LastError);
                }
                return "已接受；需等待Screen=Endless且IsTransitioning=false";
            }
            );
            RevGM.Register("无尽/继续测试局", "从大厅恢复隔离测试存档，不访问玩家存档", args =>
            {
                if (!RevServices.GetRequired<GameFlow>().EnterEndless(0, 0, 1101, true, true))
                {
                    throw new RevGMUsageException(RevServices.GetRequired<GameFlow>().LastError);
                }
                return "已接受恢复请求";
            }
            );
            RevGM.Register(ScreenShakeCommand, "隔离无尽局暂停后切换屏幕抖动，1 开启，0 关闭", args =>
            {
                int enabled = args.Int(0);
                if (enabled != 0 && enabled != 1)
                {
                    throw new RevGMUsageException("用法：无尽/屏幕抖动 0（关闭）或 1（开启）");
                }
                var flow = RevServices.GetRequired<GameFlow>();
                if (flow.Screen != GameScreen.Endless || flow.IsTransitioning || !Service.Isolated)
                {
                    throw new RevGMUsageException("请先使用无尽/进入测试局，在过场结束后暂停");
                }
                if (!Service.SetScreenShake(enabled == 1))
                {
                    throw new RevGMUsageException(Service.LastError);
                }
                return Service.Run.shake ? "屏幕抖动已开启" : "屏幕抖动已关闭";
            }, RevGMArg.IntRequired("开关"));
            RevRuntimeAutomation.Register("endless.state", "只读无尽流程、模型、资源和计时摘要", Empty, _ => State(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("endless.backdrop", "读取选阵循环位置、局内三地底图、换景段落、覆盖进度、棋格换色与保护矩形", Empty,
                _ => Backdrop(), readOnly: true, owner: Owner);
#if UNITY_EDITOR
            RevRuntimeAutomation.Register("endless.crossing-capture", "隔离局沿领主奖励入口触发下一地并连拍本轮换景", Empty, _ =>
            {
                var arena = UnityEngine.Object.FindObjectOfType<EndlessArena>();
                if (arena == null)
                {
                    throw new InvalidOperationException("请先进入无尽隔离局");
                }
                return arena.CaptureNextLandscape(Service);
            }, owner: Owner);
#endif
            RevRuntimeAutomation.Register("endless.start", "玩家整备完成后开始迎战", Empty, _ => Accepted(Service.StartWave()), owner: Owner);
            RevRuntimeAutomation.Register("endless.pause", "玩家暂停或恢复", Empty, _ => Accepted(Service.Pause()), owner: Owner);
            RevRuntimeAutomation.Register("endless.rearrange", "玩家本分钟慢速改阵", Empty, _ => Accepted(Service.Rearrange()), owner: Owner);
            RevRuntimeAutomation.Register("endless.save-exit", "完整保存隔离局后经正式流程返回大厅", Empty, _ =>
            {
                return Accepted(Service.Isolated && Service.Save() && RevServices.GetRequired<GameFlow>().ReturnHome());
            }
            , owner: Owner);
            RevRuntimeAutomation.Register("endless.finish", "经正式结算入口结束本局，重复调用幂等", Empty, _ =>
            {
                Service.Finish();
                return State();
            }
            , owner: Owner);
            RevRuntimeAutomation.Register("endless.home", "正式返回大厅并收回无尽域", Empty, _ => Accepted(RevServices.GetRequired<GameFlow>().ReturnHome()), owner: Owner);
            const string indexSchema = "{\"type\":\"object\",\"properties\":{\"index\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":5}},\"required\":[\"index\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.card", "选择实际手牌", indexSchema, json => Accepted(Service.SelectCard(JsonUtility.FromJson<IndexArgs>(json).index)), owner: Owner);
            RevRuntimeAutomation.Register("endless.choose", "选择当前升级项", indexSchema, json => Accepted(Service.Choose(JsonUtility.FromJson<IndexArgs>(json).index)), owner: Owner);
            RevRuntimeAutomation.Register("endless.evolve", "满足配方后真实消耗核心进化", indexSchema, json => Accepted(Service.Evolve(JsonUtility.FromJson<IndexArgs>(json).index)), owner: Owner);
            const string cellSchema = "{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8},\"y\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8}},\"required\":[\"x\",\"y\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.cell", "正式棋盘点击入口，非法占格不扣牌", cellSchema, json =>
            {
                var p = JsonUtility.FromJson<CellArgs>(json);
                return Accepted(Service.ClickCell(p.x, p.y));
            }
            , owner: Owner);
            const string stressSchema = "{\"type\":\"object\",\"properties\":{\"enemies\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":1024},\"backgroundCheckpoints\":{\"type\":\"boolean\"}},\"required\":[\"enemies\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.stress", "隔离压力局沿正式出生入口创建指定敌数，可显式对照后台内存检查点",
                stressSchema, json =>
                {
                    StressArgs options = JsonUtility.FromJson<StressArgs>(json);
                    return Accepted(Service.DebugStress(options.enemies, options.backgroundCheckpoints));
                }, owner: Owner);
            RevRuntimeAutomation.Register("endless.thrust-preview", "隔离横向四格目标真实刺客突刺与美术预览", Empty, _ => Service.PreviewThrust(), owner: Owner);
            RevRuntimeAutomation.Register("endless.card-rules", "单卡随机/指定升级与非法手牌原子性检查", Empty, _ => EndlessService.CheckCardRules(), owner: Owner);
            RevRuntimeAutomation.Register("endless.upgrade-preview", "隔离局建立两枚同名主力，验真实箭头吸附与松手升级", Empty, _ => Service.PreviewUpgradeDrag(), owner: Owner);
            RevRuntimeAutomation.Register("endless.durability-rules", "隔离检查Boss生命防御倍率与真实减伤", Empty, _ => Service.CheckBossDurability(), owner: Owner);
            const string firePreviewSchema = "{\"type\":\"object\",\"properties\":{\"endless\":{\"type\":\"boolean\"}},\"required\":[\"endless\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.fire-preview", "隔离视觉夹具重播火法范围，不提交伤害；核对两个模式参数与排序", firePreviewSchema, json => UnityEngine.Object.FindObjectOfType<EndlessArena>().PreviewFire(JsonUtility.FromJson<FirePreviewArgs>(json).endless), owner: Owner);
            RevRuntimeAutomation.Register("endless.fire-state", "只读当前火焰租约真实透明度、排序与Shader", Empty, _ => UnityEngine.Object.FindObjectOfType<EndlessArena>()?.FireVisualSnapshot(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("endless.audio-rules", "固定10秒1000请求验证生产声音控频门禁，玩家密集帮手低频", Empty, _ => RevGame.View.GameAudioRateChecks.Run(), owner: Owner);
            const string captureSchema = "{\"type\":\"object\",\"properties\":{\"mode\":{\"type\":\"string\",\"enum\":[\"upgrade\",\"thrust\",\"fire-endless\",\"fire-campaign\"]}},\"required\":[\"mode\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.visual-capture", "隔离连拍真实升级拖曳/突刺/火焰16帧，原始证据写忽略目录", captureSchema, json => EndlessVisualCapture.Begin(JsonUtility.FromJson<CaptureArgs>(json).mode), owner: Owner);
            RevRuntimeAutomation.Register("endless.visual-capture-state", "只读连拍完成、错误和清理结果", Empty, _ => EndlessVisualCapture.State(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("campaign.fire-check", "隔离大厅正式进入六章，核对火法0.70透明度与排序7并连拍，完成归池返回", Empty, _ => RevGame.View.GameCampaignFireCheck.Begin(), owner: Owner);
            RevRuntimeAutomation.Register("campaign.fire-check-state", "只读六章火焰视觉参数、连拍和归池返回结果", Empty, _ => RevGame.View.GameCampaignFireCheck.State(), readOnly: true, owner: Owner);
            const string dragSchema = "{\"type\":\"object\",\"properties\":{\"index\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":3},\"x\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8},\"y\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8}},\"required\":[\"index\",\"x\",\"y\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.drag-begin", "隔离局通过EventSystem开始真实手牌拖曳", dragSchema, json =>
            {
                var p = JsonUtility.FromJson<DragArgs>(json);
                return EndlessDragInput.Begin(p.index, p.x, p.y);
            }, owner: Owner);
            RevRuntimeAutomation.Register("endless.drag-move", "移动已按下的指针，手牌固定箭头弹性跟随", dragSchema, json =>
            {
                var p = JsonUtility.FromJson<DragArgs>(json);
                return EndlessDragInput.Move(p.x, p.y);
            }, owner: Owner);
            RevRuntimeAutomation.Register("endless.drag-end", "真实松手事件，只提交一次打牌", Empty, _ => EndlessDragInput.End(), owner: Owner);
            RevRuntimeAutomation.Register("endless.drag-state", "只读箭头/手势和手牌固定状态", Empty, _ => EndlessDragInput.State(), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("endless.drag-cancel", "取消测试手势，非法屏外松开保留手牌", Empty, _ =>
            {
                EndlessDragInput.Cancel();
                return EndlessDragInput.State();
            }, owner: Owner);
            RevRuntimeAutomation.Register("endless.ecs-rules", "隔离验证80格部署、一格升星、盘外Boss总预算、空间桶复用与存档", Empty, _ => EndlessService.CheckEcsRules(), owner: Owner);
#if UNITY_EDITOR
            RevRuntimeAutomation.Register("endless.horde-presentation-check", "隔离验证敌潮插值、生命周期及顶点外观流复用", Empty, _ => EndlessHordePresentationChecks.Run(), owner: Owner);
            RevRuntimeAutomation.Register("endless.horde-geometry-benchmark", "对照敌潮 CPU 串行与并行顶点准备，核对真实 Mesh 的位置和外观", Empty,
                _ => EndlessHordePresentationChecks.CompareCpuGeometry(), owner: Owner);
            RevRuntimeAutomation.Register("endless.effect-batches-check", "用临时网格验证局部特效的顶点通道、局部更新和退场复用", Empty, _ => EndlessEffectBatchChecks.Run(), owner: Owner);
            RevRuntimeAutomation.Register("endless.guard-view-check", "对照棋子显示绑定与实时棋盘，检查盾牌护盾的绘制名单及索引", Empty, _ =>
                UnityEngine.Object.FindObjectOfType<EndlessArena>()?.CheckGuardSelection(Service), readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("endless.guard-selection-bench", "Editor 隔离局对同一演员名单交替量重建与缓存命中", Empty, _ =>
            {
                if (!Service.Isolated || Service.Run == null)
                {
                    throw new System.InvalidOperationException("仅在已进入的隔离无尽局执行");
                }
                return UnityEngine.Object.FindObjectOfType<EndlessArena>()?.BenchmarkGuardSelection(Service);
            }, owner: Owner);
#endif
            const string hordeModeSchema = "{\"type\":\"object\",\"properties\":{\"mode\":{\"type\":\"string\",\"enum\":[\"auto\",\"cpu\",\"gpu\"]}},\"required\":[\"mode\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.horde-vertex-mode", "隔离局比较 CPU 或 GPU 顶点插值，auto 恢复策略", hordeModeSchema, SetHordeVertexMode, owner: Owner);
            const string hordeCpuSchema = "{\"type\":\"object\",\"properties\":{\"mode\":{\"type\":\"string\",\"enum\":[\"auto\",\"main\",\"jobs\"]}},\"required\":[\"mode\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.horde-cpu-geometry", "隔离局对照主线程或工作线程的 CPU 敌潮顶点准备", hordeCpuSchema, SetHordeCpuMode, owner: Owner);
            const string hordeUploadSchema = "{\"type\":\"object\",\"properties\":{\"mode\":{\"type\":\"string\",\"enum\":[\"changed\",\"full\"]}},\"required\":[\"mode\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.horde-upload-mode", "隔离局对照变更区间上传或整段上传，保留原画面和战斗输入",
                hordeUploadSchema, SetHordeUploadMode, owner: Owner);
            RevRuntimeAutomation.Register("endless.horde-vertex-state", "只读实际插值路径、可画方块数和累计提交字节", Empty,
                _ => UnityEngine.Object.FindObjectOfType<EndlessArena>()?.HordePresentationMetrics() ?? new Dictionary<string, object>(),
                readOnly: true, owner: Owner);
            RevRuntimeAutomation.Register("endless.save-recovery-check", "使用临时目录验证无尽棋局和战绩的备份恢复", Empty, _ => EndlessService.CheckSaveRecovery(), owner: Owner);
#if UNITY_EDITOR || UNITY_ANDROID
            // 固定满池的同步/后台对照使用独立文件槽，不访问玩家档案。
            RevRuntimeAutomation.Register("endless.checkpoint-bench", "同输入对比满池同步保存、后台提交与可观察的落盘耗时",
                Empty, _ => EndlessService.BenchmarkFullPoolCheckpoints(), owner: Owner);
#endif
            RevRuntimeAutomation.Register("endless.ecs-benchmark", "固定240/1024实体全扫描与空间桶查询CPU对照", Empty, _ => EndlessService.BenchmarkEcs(), owner: Owner);
            RevRuntimeAutomation.Register("endless.march-blockers-check", "同一棋盘对照敌潮逐格查询和行缓存，验证占格变化并计时",
                Empty, _ => EndlessService.CheckMarchBlockers(), owner: Owner);
            RevRuntimeAutomation.Register("endless.rules", "隔离实例验证占格、暂停、存档随机源、上限和重复结算", Empty, _ => EndlessChecks.Run(), owner: Owner);
            RevRuntimeAutomation.Register("endless.boss-rules", "隔离实例跑完六章领主：招式归属、专属技周期、献祭潮掉血与预警一致性", Empty, _ => EndlessService.CheckBossSkills(), owner: Owner);
            const string chapterSchema = "{\"type\":\"object\",\"properties\":{\"chapter\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6}},\"required\":[\"chapter\"],\"additionalProperties\":false}";
#if UNITY_EDITOR
            // 只用隔离的无尽实例验证一次性中断和同章重试，不向玩家存档写入。
            RevRuntimeAutomation.Register("endless.art-fault", "中断下一次领主外观加载一次", Empty,
                _ => Accepted(Service.Isolated && UnityEngine.Object.FindObjectOfType<EndlessArena>()?.ArmBossFailure() == true), owner: Owner);
            RevRuntimeAutomation.Register("endless.art-state", "读取领主外观重试、图集与配置租约", Empty,
                _ => UnityEngine.Object.FindObjectOfType<EndlessArena>()?.BossLeaseState(), readOnly: true, owner: Owner);
#endif

            RevRuntimeAutomation.Register("endless.boss-spawn", "隔离局立刻召唤指定章节的领主，正式局拒绝", chapterSchema, json => Accepted(Service.DebugSpawnBoss(JsonUtility.FromJson<ChapterArgs>(json).chapter)), owner: Owner);
            RevRuntimeAutomation.Register("endless.music", "只读BGM轮播状态与内存中实际存在的曲目", Empty, _ => UnityEngine.Object.FindObjectOfType<EndlessArena>()?.MusicSnapshot(), readOnly: true, owner: Owner);
            const string seekSchema = "{\"type\":\"object\",\"properties\":{\"remaining\":{\"type\":\"number\",\"minimum\":0,\"maximum\":600}},\"required\":[\"remaining\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.music-seek", "把当前曲目跳到结尾前若干秒，只用于验证切歌，不改变任何玩法", seekSchema, json =>
            {
                UnityEngine.Object.FindObjectOfType<EndlessArena>()?.DebugSeekMusic(JsonUtility.FromJson<SeekArgs>(json).remaining);
                return Accepted(true);
            }
            , owner: Owner);
            RevRuntimeAutomation.Register("endless.extended-rules", "独立规则夹具：身份转换、Boss破阵、六配方、有限巡回、损坏存档及画质一致性", Empty, _ => EndlessService.CheckExtendedRules(), owner: Owner);
            const string formationSchema = "{\"type\":\"object\",\"properties\":{\"formation\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":2}},\"required\":[\"formation\"],\"additionalProperties\":false}";
            RevRuntimeAutomation.Register("endless.enter", "从大厅经正式流程进入指定棋阵的固定种子隔离测试局（0弩雨 1炎环 2守眼）", formationSchema, json =>
            {
                return Accepted(RevServices.GetRequired<GameFlow>().EnterEndless(JsonUtility.FromJson<FormationArgs>(json).formation, 0, 1101, false, true));
            }
            , owner: Owner);
            RevRuntimeAutomation.Register("endless.guard-rules", "隔离验证54棋连发索敌、穿透、炮架、搭档与箭雨，覆盖盾击、突刺、补牌、驻守及主动调阵", Empty, _ => EndlessService.CheckGuardRules(), owner: Owner);
            RevRuntimeAutomation.Register("endless.boss-reward", "隔离局立刻走一次击杀领主的真实奖励（随机增益+大横幅），正式局拒绝", Empty, _ => Accepted(Service.DebugBossReward()), owner: Owner);
            RevRuntimeAutomation.Register("endless.snowball-rules", "隔离实例验证波次血攻成长、一步连刷与上限、10波领主来袭横幅、领主奖励随机累加与彩色横幅、增益接入伤害攻速范围生命", Empty, _ => EndlessService.CheckSnowballRules(), owner: Owner);
            RevRuntimeAutomation.Register("endless.feedback", "只读：六章同款战斗反馈的在播/累计次数、绿色落子提示格数、外围敌人出生口分布", Empty, _ => Feedback(), readOnly: true, owner: Owner);
        }
        /// <summary>只允许在隔离局切换显示路径。着色器或设备不支持时明确拒绝，保持当前画面。</summary>
        private static object SetHordeVertexMode(string json)
        {
            var arena = UnityEngine.Object.FindObjectOfType<EndlessArena>();
            string mode = JsonUtility.FromJson<HordeVertexModeArgs>(json)?.mode;
            bool? enabled;
            switch (mode)
            {
                case "auto": enabled = null; break;
                case "cpu": enabled = false; break;
                case "gpu": enabled = true; break;
                default: return new Dictionary<string, object> { ["accepted"] = false, ["reason"] = "仅支持 auto、cpu、gpu" };
            }
            bool accepted = Service.Isolated && arena != null && arena.OverrideHordeGpuForChecks(enabled);
            return new Dictionary<string, object>
            {
                ["accepted"] = accepted,
                ["reason"] = accepted ? "" : "需要已就绪的隔离无尽和对应设备与 Shader 能力",
                ["mode"] = mode
            };
        }

        /// <summary>只允许隔离局覆盖 CPU 顶点准备。没有工作线程时保留原策略并报告拒绝。</summary>
        private static object SetHordeCpuMode(string json)
        {
            var arena = UnityEngine.Object.FindObjectOfType<EndlessArena>();
            string mode = JsonUtility.FromJson<HordeVertexModeArgs>(json)?.mode;
            bool? enabled;
            switch (mode)
            {
                case "auto": enabled = null; break;
                case "main": enabled = false; break;
                case "jobs": enabled = true; break;
                default: return new Dictionary<string, object> { ["accepted"] = false, ["reason"] = "仅支持 auto、main、jobs" };
            }
            return Accepted(Service.Isolated && arena != null && arena.OverrideHordeCpuJobsForChecks(enabled));
        }

        /// <summary>隔离局切换新旧上传口径。正式局或无竞技场时拒绝申请。</summary>
        private static object SetHordeUploadMode(string json)
        {
            var arena = UnityEngine.Object.FindObjectOfType<EndlessArena>();
            string mode = JsonUtility.FromJson<HordeVertexModeArgs>(json)?.mode;
            bool accepted = (mode == "changed" || mode == "full") && Service.Isolated && arena != null
                && arena.OverrideHordeUploadsForChecks(mode == "full");
            return new Dictionary<string, object>
            {
                ["accepted"] = accepted,
                ["reason"] = accepted ? "" : "需要已就绪的隔离无尽，模式为 changed 或 full",
                ["mode"] = mode
            };
        }

        /// <summary>开发态隔离对照的白名单参数。动作先验证模式，竞技场退出时清除覆盖。</summary>
        [Serializable]
        private sealed class HordeVertexModeArgs
        {
            /// <summary>auto 恢复策略，其余值指定动作各自支持的表现路径。退出自动清除覆盖。</summary>
            public string mode;
        }
        /// <summary>
        /// 表现验收用的只读快照。arena 部分来自 EndlessArena.FeedbackSnapshot；
        /// lanes 部分直接数服务里的外围敌人：左右各占几只、各铺了几行、有没有不在横线上或从上下门来的。
        /// </summary>
        private static object Feedback()
        {
            EndlessRun run = Service.Run;
            int left = 0, right = 0, otherGates = 0, offRow = 0;
            var leftRows = new HashSet<int>();
            var rightRows = new HashSet<int>();
            if (run != null)
            {
                for (int i = 0; i < Service.Horde.Length; i++)
                {
                    EndlessHorde h = Service.Horde[i];
                    if (!h.active)
                    {
                        continue;
                    }
                    int row = Mathf.RoundToInt(h.y);
                    if (Mathf.Abs(h.y - row) > .01f)
                    {
                        offRow++;
                    }
                    if (h.gate == 0)
                    {
                        left++;
                        leftRows.Add(row);
                    }
                    else if (h.gate == 1)
                    {
                        right++;
                        rightRows.Add(row);
                    }
                    else
                    {
                        otherGates++;
                    }
                }
            }
            return new Dictionary<string, object>
            {
                // 只读当前面板的租期计数，不把未打开的 HUD 当成零次刷新。
                ["labelFormats"] = RevUI.Get<EndlessHudPanel>()?.LabelFormats,
                ["stableCardSlots"] = RevUI.Get<EndlessHudPanel>()?.StableCardSlots,
                ["spatialBuilds"] = Service.World?.SpatialBuilds, ["sampleFrame"] = Time.frameCount,
                ["deathWritten"] = Service.DeathSerial, ["impactWritten"] = Service.ImpactSerial, ["damageWritten"] = Service.DamageSerial,
                ["arena"] = UnityEngine.Object.FindObjectOfType<EndlessArena>()?.FeedbackSnapshot(),
                ["hordeLeft"] = left, ["hordeRight"] = right, ["hordeOtherGates"] = otherGates, ["hordeOffRow"] = offRow,
                ["leftRows"] = leftRows.Count, ["rightRows"] = rightRows.Count,
                ["comboCasts"] = Service.ComboCasts, ["guardZones"] = GuardZones(), ["handLimit"] = EndlessConfig.Count("HandLimit"), ["banner"] = Service.Banner, ["bannerSerial"] = Service.BannerSerial, ["majorBanner"] = Service.MajorBanner, ["majorBannerSerial"] = Service.MajorBannerSerial, ["wave"] = Service.WaveNumber, ["boons"] = Service.BoonCount,
                ["phase"] = run == null ? "None" : run.phase.ToString(),
                ["selectedCard"] = run?.selectedCard ?? -1, ["selectedUnit"] = run?.selectedUnit ?? -1
            };
        }
        /// <summary>从实际 HUD 取值，避免把模型已经暂停误报为画面已经出现。</summary>
        public static string PauseView()
        {
            Transform menu = RevUI.Get<EndlessHudPanel>()?.transform.Find("pauseMenu");
            if (menu == null || !menu.gameObject.activeInHierarchy)
            {
                return "visible=false";
            }
            return "visible=true,summary=" + menu.Find("title").GetComponent<Text>().text
                + ",resume=" + menu.Find("choice0/label").GetComponent<Text>().text
                + ",save=" + menu.Find("choice1/label").GetComponent<Text>().text
                + ",finish=" + menu.Find("choice2/label").GetComponent<Text>().text
                + ",on=" + menu.Find("reroll/on").gameObject.activeInHierarchy
                + ",off=" + menu.Find("reroll/off").gameObject.activeInHierarchy;
        }

        /// <summary>撤销本模块登记的运行时动作、暂停界面查询和 GM，退出开发会话不保留旧入口。</summary>
        public static void Unregister()
        {
            EndlessDragInput.Cancel();
            RevRuntimeAutomation.UnregisterAllOf(Owner);
            RevGM.Unregister("无尽/进入测试局");
            RevGM.Unregister("无尽/继续测试局");
            RevGM.Unregister(ScreenShakeCommand);
            RevGM.Unregister(PauseViewCommand);
        }
        /// <summary>返回诊断用例的已接单结果。</summary>
        private static object Accepted(bool value)
        {
            return new Dictionary<string, object>
            {
                ["accepted"] = value, ["reason"] = value ? "" : Service.LastError
            };
        }
        /// <summary>读取真实选阵材质的循环位置和局内贴图，便于区分两套背景并核对释放。</summary>
        private static object Backdrop()
        {
            var panel = RevUI.Get<EndlessEntryPanel>();
            RawImage portal = panel != null && panel.IsOpened ? panel.transform.Find("templeArt").GetComponent<RawImage>() : null;
            // Unity 在编辑器里会用未赋值的对象占位。通过 Unity 的空值比较后才能读名称。
            Texture art = portal != null ? portal.texture : null;
            Texture mask = portal != null && portal.material.HasProperty("_MotionMask") ? portal.material.GetTexture("_MotionMask") : null;
            return new Dictionary<string, object>
            {
                ["entry"] = portal != null ? new Dictionary<string, object>
                {
                    ["shader"] = portal.material.shader.name,
                    ["cycleSeconds"] = portal.material.HasProperty("_Cycle")
                        ? portal.material.GetFloat("_Cycle") * EndlessEntryPanel.CycleSeconds : -1f,
                    ["art"] = art != null ? art.name : "",
                    ["mask"] = mask != null ? mask.name : "",
                    ["hasPlate"] = portal.transform.parent.Find("entry") != null,
                    ["raycast"] = portal.raycastTarget
                } : null,
                ["arena"] = UnityEngine.Object.FindObjectOfType<EndlessArena>()?.BackdropForCheck()
            };
        }

        /// <summary>汇总无尽当前局的状态，包含由暂停页写入的震屏偏好供只读验收。</summary>
        public static object State()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            var s = Service;
            var r = s.Run;
            return new Dictionary<string, object>
            {
                ["screen"] = flow.Screen.ToString(), ["transitioning"] = flow.IsTransitioning,
                ["error"] = flow.LastError, ["phase"] = r == null ? "None" : r.phase.ToString(),
                ["screenShakeEnabled"] = r?.shake,
                ["runId"] = r?.runId ?? "", ["formation"] = r?.formation ?? -1,
                ["seconds"] = r?.seconds ?? 0, ["heart"] = r?.heart ?? 0, ["score"] = r?.score ?? 0,
                ["players"] = s.PlayerCount(), ["hand"] = r?.hand.Count ?? 0, ["horde"] = r == null ? 0 : s.HordeCount(),
                ["level"] = r?.level ?? 0, ["kills"] = r?.kills ?? 0, ["circuit"] = r?.circuit ?? 0,
                ["experience"] = r?.xp ?? 0, ["experienceNeeded"] = r == null ? 0 : s.ExperienceNeeded(),
                ["experienceView"] = RevUI.Get<EndlessHudPanel>()?.ExperienceViewForCheck(),
                ["wave"] = s.WaveNumber, ["boons"] = s.BoonCount, ["bossKills"] = r?.bossKills ?? 0, ["cardPlays"] = s.CardPlaySerial, ["cardAction"] = s.LastCardAction, ["cardTarget"] = s.LastCardTarget,
                ["selectedCard"] = r?.selectedCard ?? -1, ["selectedUnit"] = r?.selectedUnit ?? -1,
                ["isolated"] = s.Isolated, ["settled"] = r?.settled ?? false, ["random"] = r?.random ?? 0,
                ["tickCount"] = s.TickCount, ["tickTotalMs"] = s.TickMilliseconds, ["tickMaxMs"] = s.MaxTickMilliseconds,
                ["simulationTiming"] = s.World.SimulationTiming(),
                ["reusedMarchSlots"] = s.ReusedMarchSlots, ["invalidMarchSlots"] = s.InvalidMarchSlots,
                ["checkpoints"] = s.DebugCheckpointState(),
                ["units"] = s.Units.Count, ["logicCount"] = RevLogic.Count, ["pool"] = RevPool.DumpStats(),
                ["hasEnemies"] = r != null && (s.HordeCount() > 0 || s.Occupied(GameSide.Enemy) > 0),
                ["hasKills"] = r != null && r.kills + r.invaderKills > 0,
                ["seed"] = r?.seed ?? 0,
                ["heartReady"] = UnityEngine.Object.FindObjectOfType<EndlessArena>()?.HeartReady ?? false,
                ["boardLayout"] = RevGame.UI.GameMobileLayout.InspectBoardControls(RevUI.Get<EndlessHudPanel>()?.transform,
                    Camera.main, new Rect(-.5f, -.5f, 9f, 9f),
                    "level", "boss", "tip", "pause", "start", "boon", "banner",
                    "bottom/card0", "bottom/card1", "bottom/card2", "bottom/card3"),
                ["bossOutside"] = s.BossUnit()?.Outside ?? false, ["ecsCandidates"] = s.World.CandidateChecks,
                ["ecsBuilds"] = s.World.SpatialBuilds, ["enemyCapacity"] = s.Horde.Length,
                ["densityScale"] = r == null ? 1 : s.WaveDensityScale(), ["speedScale"] = r == null ? 1 : s.WaveSpeedScale(),
                ["bossChapter"] = s.BossUnit()?.BossChapter ?? 0, ["bossHp"] = s.BossUnit()?.Piece.Hp ?? 0, ["bossSkill"] = s.BossUnit() == null ? "" : ((BossSkillKind)s.BossUnit().ChapterSkill).ToString(),
                ["bossCasts"] = s.BossUnit()?.SkillCasts ?? 0, ["bossCastSerial"] = s.BossCastSerial, ["bossBanner"] = s.BossBanner,
                ["performance"] = RevUI.Get<EndlessHudPanel>()?.PerformanceSnapshot()
            };
        }
        /// <summary>按实际站位统计存活近战及覆盖的区数。反馈里的 assigned 和 held 都对应原地驻守的主力。</summary>
        private static object GuardZones()
        {
            var service = Service;
            int stationed = 0;
            var zones = new HashSet<int>();
            foreach (EndlessUnit u in service.Units)
            {
                if (u.Piece.Side != GameSide.Player || !u.Piece.IsAlive || !EndlessService.IsMelee(u.Piece.Def.Kind) || u.Stone || u.Summoned)
                {
                    continue;
                }
                stationed++;
                zones.Add(EndlessService.ZoneOf(service.ActorPosition(u)));
            }
            return new Dictionary<string, object>
            {
                ["assigned"] = stationed, ["distinctZones"] = zones.Count, ["held"] = stationed
            };
        }
        /// <summary>视觉夹具的模式参数，仅控制显示透明度，不允许通过它改变伤害。</summary>
        [Serializable]
        private sealed class FirePreviewArgs
        {
            /// <summary>跟踪诊断用例的无尽模式是否成立。</summary>
            public bool endless;
        }
        /// <summary>只允许固定表现白名单，不接收路径、代码或任意反射目标。</summary>
        [Serializable]
        private sealed class CaptureArgs
        {
            /// <summary>连拍场景模式，用来选择升级拖拽、突刺、无尽火焰或远征火焰。</summary>
            public string mode;
        }
        /// <summary>集中保存拖拽参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable] private sealed class DragArgs
        {
            /// <summary>保存索引，供诊断用例读取；诊断用例使用的 X 轴坐标；诊断用例使用的 Y 轴坐标。</summary>
            public int index, x, y;
        }
        /// <summary>隔离造局的请求，可单独切换自动检查点的编码线程。</summary>
        [Serializable]
        private sealed class StressArgs
        {
            /// <summary>走正式出生入口创建的敌人数。</summary>
            public int enemies;
            /// <summary>真表示后台编码且只提交到内存。留空保留同步隔离档。</summary>
            public bool backgroundCheckpoints;
        }
        /// <summary>集中保存阵型参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable] private sealed class FormationArgs
        {
            /// <summary>保存阵型，供诊断用例读取。</summary>
            public int formation;
        }
        /// <summary>集中保存索引参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable] private sealed class IndexArgs
        {
            /// <summary>保存索引，供诊断用例读取。</summary>
            public int index;
        }
        /// <summary>集中保存章节参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable] private sealed class ChapterArgs
        {
            /// <summary>保存章节，供诊断用例读取。</summary>
            public int chapter;
        }
        /// <summary>集中保存定位参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable] private sealed class SeekArgs
        {
            /// <summary>保存剩余时间，供诊断用例读取。</summary>
            public float remaining;
        }
        /// <summary>集中保存格子参数所需的数据，供诊断用例在入口或结果中传递。</summary>
        [Serializable] private sealed class CellArgs
        {
            /// <summary>诊断用例使用的 X 轴坐标；诊断用例使用的 Y 轴坐标。</summary>
            public int x, y;
        }
    }
}
#endif
