using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using Revolution;
#endif

namespace RevGame.Endless
{
    /// <summary>外围敌潮的 CPU 顶点准备。工作线程只接触本批次的原生数组，Mesh 仍归主线程。</summary>
    internal sealed partial class EndlessQuadBatch
    {
        /// <summary>工作线程一次领取的方块数量，每只敌人占四个连续顶点。</summary>
        private const int CpuJobBatchSize = 64;
        /// <summary>同一批次只在需要并行时创建，缓存逻辑快照已有的轨迹，回池时销毁。</summary>
        private NativeArray<QuadMotion> _parallelMotion;
        /// <summary>工作线程写入的位置流，主线程在任务完成后交给 Mesh，回池时释放。</summary>
        private NativeArray<Vector3> _parallelPositions;
        /// <summary>准备位置流的同帧任务。下一次写入原生缓冲前必须收回它。</summary>
        private JobHandle _parallelPositionJob;
        /// <summary>当前任务处理的有效方块数，零表示没有待收回的任务。</summary>
        private int _parallelPositionCount;
        /// <summary>当前任务处理的第一个四边形。结果直接落在 Mesh 对应位置，无需拷贝或重排。</summary>
        private int _parallelPositionFirst;
        /// <summary>当前任务使用的插值比例，提交时与请求一起核对。</summary>
        private float _parallelPositionBlend;
        /// <summary>已复制给工作线程的轨迹前缀长度，方块范围扩大时重新复制。</summary>
        private int _parallelMotionCount;
        /// <summary>主线程重建任何轨迹后置位，下一次调度时把有效前缀重新交给工作线程。</summary>
        private bool _parallelMotionDirty;
        /// <summary>本次租用是否因原生缓冲分配失败回退串行，避免在每帧反复分配。</summary>
        private bool _parallelAllocationFailed;

        /// <summary>启用 Burst 且有至少两个 Unity 工作线程才使用并行路径。WebGL Player 使用串行路径。</summary>
        internal static bool HasCpuJobWorkers
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return BurstCompiler.IsEnabled && JobsUtility.JobWorkerCount >= 2;
#endif
            }
        }

        /// <summary>变化范围达到门槛时才安排工作线程。成功后调用方须在同一帧提交或收回任务。</summary>
        internal bool PrepareCpuPositions(int count, float blend, int minimumQuads = 1)
        {
            QuadRange range = CpuPositionChanges(count, blend);
            if (range.Count < minimumQuads || !HasCpuJobWorkers || _parallelAllocationFailed)
            {
                return false;
            }
            if (_parallelPositionCount != 0)
            {
                throw new InvalidOperationException("上一次敌潮顶点任务还未收回");
            }
            if (!_parallelPositions.IsCreated)
            {
                try
                {
                    _parallelMotion = new NativeArray<QuadMotion>(_motion.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    _parallelPositions = new NativeArray<Vector3>(_positions.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                }
                catch (OutOfMemoryException)
                {
                    ReleaseCpuPositions();
                    _parallelAllocationFailed = true;
                    return false;
                }
            }
            if (_parallelMotionDirty || _parallelMotionCount < range.End)
            {
                // 连续渲染帧只换插值系数。新样本、出生归属或数量变化时才复制轨迹。
                NativeArray<QuadMotion>.Copy(_motion, 0, _parallelMotion, 0, count);
                _parallelMotionCount = count;
                _parallelMotionDirty = false;
            }
            _parallelPositionJob = new CpuPositionsJob
            {
                Motion = _parallelMotion,
                Positions = _parallelPositions,
                Blend = blend,
                FirstQuad = range.First
            }.Schedule(range.Count, CpuJobBatchSize);
            _parallelPositionCount = range.Count;
            _parallelPositionFirst = range.First;
            _parallelPositionBlend = blend;
            // 让工作线程马上处理方块，主线程接着更新同帧的光环和盾牌。
            JobHandle.ScheduleBatchedJobs();
            return true;
        }

        /// <summary>汇合后只上传这次任务实际写到的范围。范围或样本变化时收回任务，由主线程准备实际输出。</summary>
        private bool UploadPreparedCpuPositions(QuadRange range, float blend)
        {
            if (_parallelPositionCount == 0)
            {
                return false;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            // Complete 可能由主线程补做未完成的排队工作，单列汇合用时，随后上传归 CPU 渲染准备。
            using (RevFrameBudget.Measure(RevFramePhase.Wait, "RevGame.Endless.Horde.CompleteJobs"))
#endif
            {
                _parallelPositionJob.Complete();
            }
            bool sameSample = _parallelPositionCount == range.Count && _parallelPositionFirst == range.First
                && _parallelPositionBlend == blend && !_parallelMotionDirty;
            _parallelPositionCount = 0;
            if (sameSample)
            {
                int vertex = range.First * 4;
                Mesh.SetVertexBufferData(_parallelPositions, vertex, vertex, range.Count * 4, stream: 0,
                    flags: MeshUpdateFlags.DontRecalculateBounds);
            }
            return sameSample;
        }

        /// <summary>退出时先完成任务再退还原生内存，下一局可从空缓冲重新申请。</summary>
        internal void ReleaseCpuPositions()
        {
            if (_parallelPositionCount != 0)
            {
                _parallelPositionJob.Complete();
                _parallelPositionCount = 0;
            }
            if (_parallelMotion.IsCreated)
            {
                _parallelMotion.Dispose();
            }
            if (_parallelPositions.IsCreated)
            {
                _parallelPositions.Dispose();
            }
            _parallelMotionCount = 0;
            _parallelAllocationFailed = false;
        }

        /// <summary>每次处理一只敌人，按原有顺序写四角。严格浮点顺序便于和主线程的输出逐顶点核对。</summary>
        [BurstCompile(FloatMode = FloatMode.Strict)]
        private struct CpuPositionsJob : IJobParallelFor
        {
            /// <summary>提交后的轨迹，用连续的绘制编号索引。</summary>
            [ReadOnly] internal NativeArray<QuadMotion> Motion;
            /// <summary>每个任务只写自己连续的四顶点，区间互不相交。</summary>
            [WriteOnly, NativeDisableParallelForRestriction] internal NativeArray<Vector3> Positions;
            /// <summary>同一帧所有方块共用的补间比例，取值从零到一。</summary>
            internal float Blend;
            /// <summary>这次局部任务在原网格中的起点，任务下标从这里开始展开四角。</summary>
            internal int FirstQuad;

            /// <summary>将一只敌人的中心换算为原绕序的四顶点，保留其半宽、半高和深度。</summary>
            public void Execute(int index)
            {
                int quad = FirstQuad + index;
                QuadMotion motion = Motion[quad];
                Vector2 center = motion.CenterAt(Blend);
                int start = quad * 4;
                float left = center.x - motion.Extent.x;
                float right = center.x + motion.Extent.x;
                float bottom = center.y - motion.Extent.y;
                float top = center.y + motion.Extent.y;
                Positions[start] = new Vector3(left, bottom, motion.Z);
                Positions[start + 1] = new Vector3(right, bottom, motion.Z);
                Positions[start + 2] = new Vector3(right, top, motion.Z);
                Positions[start + 3] = new Vector3(left, top, motion.Z);
            }
        }
    }
}
