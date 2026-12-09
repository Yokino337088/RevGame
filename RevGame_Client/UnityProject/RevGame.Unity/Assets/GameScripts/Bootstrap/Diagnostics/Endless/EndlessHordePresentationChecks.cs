#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>编辑器 Play 验收入口，使用独立组件和临时 Mesh，专测显示快照和顶点流。</summary>
    internal static class EndlessHordePresentationChecks
    {
        /// <summary>从空局核对位移、背景时钟、打断和回收，再检查 CPU 与 GPU 的中间帧输入。始终销毁测试网格。</summary>
        internal static object Run()
        {
            int passed = 0;
            // 单个断言通过后累计计数，让调用方能区分完整验证和中途异常。
            void Check(bool condition, string detail)
            {
                if (!condition)
                {
                    throw new InvalidOperationException(detail);
                }
                passed++;
            }

            var world = new EndlessHordeComponents(1);
            var run = new EndlessRun { phase = EndlessPhase.Fighting };
            var display = new EndlessHordePresentation(1, .1f);
            world[0] = new EndlessHorde { active = true, id = 1, x = 1, hp = 10, maxHp = 10 };
            Check(display.Capture(world, run, 0) && display.Position(0, display.Blend(0)).x == 1f, "新敌人直接对齐");
            Check(!display.Capture(world, run, .05), "同一逻辑样本不重复采集");

            // 逻辑以 10 Hz 提交。帧间坐标与已结算位置分别核对。
            var enemy = world[0];
            enemy.x = 2;
            world[0] = enemy;
            run.seconds = .1f;
            display.Capture(world, run, .1);
            Check(Mathf.Abs(display.Position(0, display.Blend(.15)).x - 1.5f) < .0001f && world[0].x == 2f, "表现取中间值且权威坐标不变");
            Check(display.Position(0, display.Blend(.5)).x == 2f, "没有后续样本时停在确认位置");
            Check(Mathf.Abs(display.BackgroundTime(.15) - .05f) < .0001f &&
                display.BackgroundTime(.5) == run.seconds, "背景取中间值，并等在已确认的时间上");
            enemy.hp = 5;
            world[0] = enemy;
            display.Capture(world, run, .15);
            Check(Mathf.Abs(display.Position(0, display.Blend(.16)).x - 1.6f) < .0001f && display.Read(0).hp == 5, "中途掉血不重启位置插值");
            Check(Mathf.Abs(display.BackgroundTime(.16) - .06f) < .0001f, "同一步掉血不重启背景时钟");

            // 下一步提前可见时，以同一播放时刻的姿态续上。
            float before = display.Position(0, display.Blend(.17)).x;
            enemy.x = 3;
            world[0] = enemy;
            run.seconds = .2f;
            display.Capture(world, run, .17);
            Check(display.Position(0, display.Blend(.17)).x == before, "背靠背逻辑更新时位置连续");
            enemy.x = 0;
            world[0] = enemy;
            world.MarkPositionCut(0);
            run.seconds = .3f;
            display.Capture(world, run, .3);
            Check(display.Position(0, display.Blend(.3)).x == 0f, "冲退跳位当步对齐");

            world[0] = new EndlessHorde { active = true, id = 2, x = 5 };
            display.Capture(world, run, .33);
            Check(display.Position(0, display.Blend(.33)).x == 5f, "复用槽位后对齐新敌人");
            float pausedAt = display.BackgroundTime(.35);
            run.phase = EndlessPhase.Paused;
            display.Capture(world, run, .35);
            Check(display.Position(0, display.Blend(.6)).x == 5f && display.Blend(.6) == 1f, "暂停时停止补间");
            Check(display.BackgroundTime(.6) == pausedAt, "暂停保留上一段的可见背景时间");
            world.Clear();
            display.Capture(world, run, .6);
            Check(!display.Read(0).active, "清盘后没有旧身份");
            run.phase = EndlessPhase.Fighting;
            display.Capture(world, run, .65);
            Check(display.BackgroundTime(.68) == pausedAt, "恢复后等下一次正式模拟提交");
            run.seconds = .325f;
            display.Capture(world, run, .7);
            Check(display.BackgroundTime(.7) == pausedAt && display.BackgroundTime(.75) > pausedAt
                && display.BackgroundTime(.75) < run.seconds && display.BackgroundTime(.85) == run.seconds,
                "空盘和慢速提交也能按帧补间，最终停在本次逻辑时间");
            var restored = new EndlessRun { phase = EndlessPhase.Fighting, seconds = 12f };
            display.Reset();
            display.Capture(world, restored, .9);
            Check(display.BackgroundTime(.9) == 12f, "回池重借后直接对齐新局恢复时间");

            object sparse = CheckSparseCapture(Check);
            var batch = new EndlessQuadBatch(1, "测试外围敌人顶点流", gpuCapable: true);
            EndlessQuadBatch bar = null;
            try
            {
                bar = new EndlessQuadBatch(1, "测试共用上传缓冲的血条", gpuCapable: true, upload: batch.Upload);
                batch.Write(0, Vector2.zero, new Vector2(4, 6), .5f, .5f, 0, new Vector4(.25f, 0, .75f, 1), new Color(0, 1, 0, .5f));
                batch.Submit(1, blend: 0, appearanceChanged: true);
                batch.Submit(1, blend: .5f);
                Check(batch.Mesh.vertices[0] == new Vector3(1.5f, 2.5f, 0) &&
                    batch.Mesh.uv[0] == new Vector2(.25f, 0) && batch.Mesh.colors[0].a == .5f, "只更新位置流仍保留 UV 和血条比例");
                batch.Submit(1, blend: 0, onGpu: true);
                // 直接解码传给顶点 Shader 的数据，核对中心与局部四角，保留原血量和图集采样。
                var endpoints = new List<Vector4>(4);
                batch.Mesh.GetUVs(1, endpoints);
                var origin = batch.Mesh.vertices[0];
                var endpoint = endpoints[0];
                Vector2 reconstructed = Vector2.Lerp(new Vector2(origin.x, origin.y), new Vector2(endpoint.x, endpoint.y), .5f)
                    + new Vector2(endpoint.z, endpoint.w);
                Check(reconstructed == new Vector2(1.5f, 2.5f) && batch.Mesh.colors[0].a == .5f
                    && batch.LastPositionBytes == 112, "GPU 端点布局复用外观并重建与 CPU 相同的中点四角");
                // 血条覆盖提交草稿后，两份原生网格的坐标、端点和外观仍各自独立。
                bar.Write(0, new Vector2(10, 12), new Vector2(14, 18), .25f, .125f, -.6f, Vector4.one, Color.red);
                bar.Submit(1, appearanceChanged: true, onGpu: true);
                var bodyEndpoints = new List<Vector4>(4);
                batch.Mesh.GetUVs(1, bodyEndpoints);
                Check(ReferenceEquals(batch.Upload, bar.Upload) && batch.Mesh.vertices[0] == origin
                    && bodyEndpoints[0] == endpoint && bar.Mesh.vertices[0] == new Vector3(10, 12, -.6f)
                    && bar.Mesh.colors[0] == Color.red, "共享数组不串改两批原生数据");
                batch.Submit(1, blend: .5f, onGpu: true);
                Check(batch.LastPositionBytes == 0 && batch.LastAppearanceBytes == 0, "相同快照的 GPU 中间帧不上传顶点");
                batch.Submit(1, blend: .5f);
                Check(batch.Mesh.vertices[0] == new Vector3(1.5f, 2.5f, 0)
                    && batch.LastPositionBytes == EndlessQuadBatch.PositionBytesPerQuad, "退出 GPU 路径后按原布局立即重写坐标");
                batch.Submit(0);
                Check(batch.Mesh.GetIndexCount(0) == 0, "回收后索引范围立即清空");
            }
            finally
            {
                UnityEngine.Object.Destroy(bar?.Mesh);
                UnityEngine.Object.Destroy(batch.Mesh);
            }
            object uploads = CheckUploadRanges(Check);
            return new Dictionary<string, object>
            {
                ["success"] = true, ["passed"] = passed, ["sparse"] = sparse, ["uploads"] = uploads
            };
        }

        /// <summary>用两份真实原生网格验证相同输入的局部和整段上传，覆盖静止、新槽、GPU 切换与非零起点作业。</summary>
        private static object CheckUploadRanges(Action<bool, string> check)
        {
            const int count = 8;
            var changed = new EndlessQuadBatch(count, "敌潮局部上传对照", gpuCapable: true);
            var full = new EndlessQuadBatch(count, "敌潮整段上传对照", gpuCapable: true) { ForceFullUploadForChecks = true };
            try
            {
                // 两个批次读取同一份序列，不按是否局部提交改变顶点、颜色或索引。
                void WriteQuad(int quad, Vector2 position, Vector2 target, Color color)
                {
                    changed.Write(quad, position, target, .5f, .35f, -.6f, new Vector4(.125f, .25f, .5f, .75f), color);
                    full.Write(quad, position, target, .5f, .35f, -.6f, new Vector4(.125f, .25f, .5f, .75f), color);
                }

                // 即使改得低于近似比较的误差，Mesh 的四角、颜色和 UV 仍须逐值一致。
                void CompareMesh(int quads, string name)
                {
                    check(changed.Mesh.GetIndexCount(0) == quads * 6 && full.Mesh.GetIndexCount(0) == quads * 6, name + "索引");
                    Vector3[] localVertices = changed.Mesh.vertices, fullVertices = full.Mesh.vertices;
                    Color[] localColors = changed.Mesh.colors, fullColors = full.Mesh.colors;
                    Vector2[] localUvs = changed.Mesh.uv, fullUvs = full.Mesh.uv;
                    bool equal = true;
                    for (int vertex = 0; vertex < quads * 4; vertex++)
                    {
                        equal &= localVertices[vertex].Equals(fullVertices[vertex]) &&
                            localColors[vertex].Equals(fullColors[vertex]) && localUvs[vertex].Equals(fullUvs[vertex]);
                    }
                    check(equal, name + "顶点与外观");
                }

                for (int quad = 0; quad < count; quad++)
                {
                    Vector2 position = new Vector2(quad, 2f);
                    WriteQuad(quad, position, position, Color.white);
                }
                changed.Submit(count, appearanceChanged: true);
                full.Submit(count, appearanceChanged: true);
                CompareMesh(count, "初始满批");
                changed.Submit(count, appearanceChanged: true);
                full.Submit(count, appearanceChanged: true);
                check(changed.LastPositionBytes == 0 && changed.LastAppearanceBytes == 0 &&
                    full.LastAppearanceBytes == count * EndlessQuadBatch.AppearanceBytesPerQuad, "同内容的新版本不重复上传");

                var alpha = new Color(1f, 1f, 1f, .9999998f);
                WriteQuad(3, new Vector2(3f, 2f), new Vector2(4f, 2f), alpha);
                changed.Submit(count, .25f, appearanceChanged: true);
                full.Submit(count, .25f, appearanceChanged: true);
                int partialPosition = changed.LastPositionBytes, partialAppearance = changed.LastAppearanceBytes;
                check(partialPosition == EndlessQuadBatch.PositionBytesPerQuad &&
                    partialAppearance == EndlessQuadBatch.AppearanceBytesPerQuad, "只上传单槽，并保留细微血条变化");
                CompareMesh(count, "单槽变化");

                check(!changed.PrepareCpuPositions(count, .5f, minimumQuads: 2), "小范围不安排工作线程");
                bool prepared = changed.PrepareCpuPositions(count, .5f);
                check(prepared == EndlessQuadBatch.HasCpuJobWorkers, "大于门槛且有工作线程时可准备局部任务");
                changed.Submit(count, .5f);
                full.Submit(count, .5f);
                check(changed.LastUsedCpuJobs == prepared && changed.LastPositionBytes == partialPosition &&
                    changed.LastAppearanceBytes == 0, "只插值移动的原绘制槽");
                CompareMesh(count, "局部补间");

                changed.Submit(count, .5f, onGpu: true);
                full.Submit(count, .5f, onGpu: true);
                WriteQuad(5, new Vector2(5f, 2f), new Vector2(6f, 2f), Color.white);
                changed.Submit(count, .6f, appearanceChanged: true, onGpu: true);
                full.Submit(count, .6f, appearanceChanged: true, onGpu: true);
                int partialGpu = changed.LastPositionBytes;
                var ends = new List<Vector4>();
                var fullEnds = new List<Vector4>();
                changed.Mesh.GetUVs(1, ends);
                full.Mesh.GetUVs(1, fullEnds);
                bool sameEnds = ends.Count == fullEnds.Count;
                for (int vertex = 0; vertex < ends.Count && sameEnds; vertex++)
                {
                    sameEnds &= ends[vertex].Equals(fullEnds[vertex]);
                }
                check(sameEnds && partialGpu * count == full.LastPositionBytes, "GPU 局部上传端点保持逐顶点等价");
                CompareMesh(count, "GPU 端点");

                changed.Submit(2);
                full.Submit(2);
                CompareMesh(2, "退出 GPU 并收缩");
                WriteQuad(5, new Vector2(5f, 3f), new Vector2(5f, 3f), Color.green);
                changed.Submit(2);
                full.Submit(2);
                check(changed.LastAppearanceBytes == 0, "收缩后的尾部无需发送给网格");
                changed.Submit(count);
                full.Submit(count);
                CompareMesh(count, "重新纳入原尾部");
                changed.Submit(0);
                full.Submit(0);
                CompareMesh(0, "空批次");
                changed.Submit(count);
                full.Submit(count);
                CompareMesh(count, "回收后扩展");
                return new Dictionary<string, object>
                {
                    ["quads"] = count, ["positionBytes"] = partialPosition, ["appearanceBytes"] = partialAppearance,
                    ["gpuPositionBytes"] = partialGpu, ["partialJobs"] = prepared
                };
            }
            finally
            {
                changed.ReleaseCpuPositions();
                full.ReleaseCpuPositions();
                UnityEngine.Object.Destroy(changed.Mesh);
                UnityEngine.Object.Destroy(full.Mesh);
            }
        }

        /// <summary>用四档重复提交比较串行与作业路径。计时包含等待和上传，预热、几何读回和释放都在计时外。</summary>
        internal static object CompareCpuGeometry()
        {
            if (!EndlessQuadBatch.HasCpuJobWorkers)
            {
                throw new PlatformNotSupportedException("对照需要启用 Burst 且至少有两个 Unity 工作线程");
            }
            const int capacity = 1024;
            var main = new EndlessQuadBatch(capacity, "敌潮顶点串行对照");
            EndlessQuadBatch jobs = null;
            var rows = new List<object>();
            try
            {
                jobs = new EndlessQuadBatch(capacity, "敌潮顶点并行对照");
                for (int i = 0; i < capacity; i++)
                {
                    var from = new Vector2(i % 31 * .4f - 3f, i % 17 * .3f - 1f);
                    var to = from + new Vector2(.85f, -.24f);
                    var color = new Color(.45f, (i % 13) / 12f, .23f, .7f);
                    Vector4 uv = new Vector4(.25f, 0, .75f, 1);
                    main.Write(i, from, to, .24f, .29f, -.3f, uv, color);
                    jobs.Write(i, from, to, .24f, .29f, -.3f, uv, color);
                }
                foreach (int count in new[] { 256, 512, 768, capacity })
                {
                    for (int i = 0; i < 2; i++)
                    {
                        SampleCpuGeometry(main, count, false);
                        SampleCpuGeometry(jobs, count, true);
                    }
                    var serial = new double[9];
                    var parallel = new double[9];
                    for (int round = 0; round < serial.Length; round++)
                    {
                        // 交替先后顺序，避免一条路径总在另一条已把缓存加热后才执行。
                        if (round % 2 == 0)
                        {
                            serial[round] = SampleCpuGeometry(main, count, false);
                            parallel[round] = SampleCpuGeometry(jobs, count, true);
                        }
                        else
                        {
                            parallel[round] = SampleCpuGeometry(jobs, count, true);
                            serial[round] = SampleCpuGeometry(main, count, false);
                        }
                    }
                    CheckCpuGeometry(main, jobs, count);
                    Array.Sort(serial);
                    Array.Sort(parallel);
                    rows.Add(new Dictionary<string, object>
                    {
                        ["quads"] = count, ["vertices"] = count * 4,
                        ["serialP50Us"] = serial[4], ["jobsP50Us"] = parallel[4],
                        ["serialMaxUs"] = serial[8], ["jobsMaxUs"] = parallel[8]
                    });
                }
                // 同一段插值中刷新轨迹。工作线程下一次提交必须使用新位置且保留索引范围。
                var next = new Vector2(-5.5f, 8f);
                main.Write(0, next, next, .4f, .2f, -.3f, Vector4.one, Color.red);
                jobs.Write(0, next, next, .4f, .2f, -.3f, Vector4.one, Color.red);
                main.Submit(capacity, .5f, appearanceChanged: true);
                if (!jobs.PrepareCpuPositions(capacity, .5f))
                {
                    throw new InvalidOperationException("新快照没有调度并行位置流");
                }
                jobs.Submit(capacity, .5f, appearanceChanged: true);
                CheckCpuGeometry(main, jobs, capacity);
                jobs.Submit(0);
                if (jobs.Mesh.GetIndexCount(0) != 0)
                {
                    throw new InvalidOperationException("退出后仍有可绘制的敌潮");
                }
                return new Dictionary<string, object> { ["success"] = true, ["identical"] = true, ["measurements"] = rows };
            }
            finally
            {
                jobs?.ReleaseCpuPositions();
                UnityEngine.Object.Destroy(jobs?.Mesh);
                UnityEngine.Object.Destroy(main.Mesh);
            }
        }

        /// <summary>重复提交同一批轨迹并改变插值比例，返回每次提交的平均 CPU 微秒。</summary>
        private static double SampleCpuGeometry(EndlessQuadBatch batch, int count, bool parallel)
        {
            const int frames = 48;
            long start = Stopwatch.GetTimestamp();
            for (int frame = 0; frame < frames; frame++)
            {
                float blend = (frame % 9) * .125f;
                if (parallel && !batch.PrepareCpuPositions(count, blend))
                {
                    throw new InvalidOperationException("本轮未能调度并行顶点");
                }
                batch.Submit(count, blend);
            }
            return (Stopwatch.GetTimestamp() - start) * 1000000d / (Stopwatch.Frequency * (double)frames);
        }

        /// <summary>读取实际网格的有效前缀，核对每个顶点、纹理坐标、颜色、索引顺序和上传量。</summary>
        private static void CheckCpuGeometry(EndlessQuadBatch main, EndlessQuadBatch jobs, int count)
        {
            int vertices = count * 4;
            if (!jobs.LastUsedCpuJobs || jobs.LastPositionBytes != main.LastPositionBytes ||
                !main.Mesh.vertices.Take(vertices).SequenceEqual(jobs.Mesh.vertices.Take(vertices)) ||
                !main.Mesh.colors.Take(vertices).SequenceEqual(jobs.Mesh.colors.Take(vertices)) ||
                !main.Mesh.uv.Take(vertices).SequenceEqual(jobs.Mesh.uv.Take(vertices)) ||
                !main.Mesh.GetIndices(0).SequenceEqual(jobs.Mesh.GetIndices(0)))
            {
                throw new InvalidOperationException("CPU 敌潮串行与并行网格输出不同");
            }
        }

        /// <summary>用完整容量核对紧凑活动名单、尾部旧租约和跨快照槽复用，报告需处理的槽数。</summary>
        private static object CheckSparseCapture(Action<bool, string> check)
        {
            const int capacity = 1024;
            const int packed = 120;
            const int tail = capacity - 1;
            var world = new EndlessHordeComponents(capacity);
            var run = new EndlessRun { phase = EndlessPhase.Fighting };
            var display = new EndlessHordePresentation(capacity, .1f);
            for (int slot = 0; slot < packed; slot++)
            {
                world[slot] = new EndlessHorde { active = true, id = slot + 1, x = slot, hp = 1, maxHp = 1 };
            }
            display.Capture(world, run, 0);
            int packedEnd = display.BirthCheckEnd(Array.Empty<int>());
            check(packedEnd == packed && display.Read(packed - 1).active && !display.Read(tail).active, "紧凑活动槽跳过空的出生检查尾部");
            int leaseEnd = display.BirthCheckEnd(new[] { 3, tail, 2 });
            check(leaseEnd == capacity, "尾部仍有旧出生视图时必须保留到该槽的顺序");

            world[tail] = new EndlessHorde { active = true, id = 2001, x = 3 };
            run.seconds = .1f;
            display.Capture(world, run, .1);
            check(display.Read(tail).id == 2001 && display.BirthCheckEnd(Array.Empty<int>()) == capacity, "高位有活动敌人时不能被截断");
            // 用相同身份先缺席一张快照，再重新出现。即使逻辑实体代次未变，也必须放弃旧补间。
            var reused = world[tail];
            reused.active = false;
            world[tail] = reused;
            run.seconds = .2f;
            display.Capture(world, run, .2);
            check(!display.Read(tail).active && display.BirthCheckEnd(Array.Empty<int>()) == packed, "消失槽不再读取到上张快照");
            reused.active = true;
            reused.x = 9;
            world[tail] = reused;
            run.seconds = .3f;
            display.Capture(world, run, .3);
            check(display.Read(tail).id == 2001 && display.Position(tail, display.Blend(.3)).x == 9, "缺席后重现直接对齐，不能接续旧位置");
            display.Reset();
            check(!display.Read(tail).active && display.BirthCheckEnd(Array.Empty<int>()) == 0, "回池使上一局数据不可读");
            check(display.Capture(world, new EndlessRun { phase = EndlessPhase.Fighting }, 0)
                && display.Read(tail).active && display.Position(tail, 0).x == 9, "新局清零时钟后正确接入活动槽");
            return new Dictionary<string, object>
            {
                ["capacity"] = capacity, ["active"] = packed,
                ["packedBirthChecks"] = packedEnd, ["tailLeaseBirthChecks"] = leaseEnd
            };
        }
    }
}
#endif
