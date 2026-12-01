// ============================================================
// RevShaderBinding.cs —— 一次Renderer写入权及其复位。
//
// 同一Renderer或材质槽由一个表现宿主持有。绑定先保留原覆盖，
// 每次提交一组参数；释放先摘模型观察，再恢复原来的绘制值。
// ============================================================

using System;
using UnityEngine;

namespace Revolution
{
    /// <summary>一个Renderer参数槽的单写者。可手动提交，也可跟随一份RevModel快照。在Unity主线程绑定和释放。</summary>
    public sealed class RevShaderBinding : IDisposable
    {
        /// <summary>绑定的实际目标。释放时置空，Unity已销毁的对象也视为失效。</summary>
        private Renderer _renderer;

        /// <summary>所属材质槽下标。-1代表整个Renderer，创建后保持不变。</summary>
        private readonly int _materialIndex;

        /// <summary>接管前该槽的原始覆盖。仅在释放时恢复，同名材质资产由Unity保留。</summary>
        private readonly RevShaderBlock _original = new RevShaderBlock();

        /// <summary>当前模型的订阅编号。重新跟随或释放时先退订。</summary>
        private RevModelSubscription _subscription;

        /// <summary>是否已有覆盖写入Renderer。只读取过初值时归还无需提交原参数。</summary>
        private bool _published;

        /// <summary>可写的参数缓冲，初值来自Renderer实际生效的覆盖。调用Apply后才落到画面。</summary>
        public RevShaderBlock Parameters { get; } = new RevShaderBlock();

        /// <summary>当前目标仍存活且写入权未归还。</summary>
        public bool IsBound => _renderer != null;

        /// <summary>从RevShader创建时核对目标与下标，保存原覆盖并种下可继续编辑的参数。</summary>
        internal RevShaderBinding(Renderer renderer, int materialIndex)
        {
            if (renderer == null)
            {
                throw new ArgumentNullException(nameof(renderer));
            }
            if (materialIndex < -1 || (materialIndex >= 0 && materialIndex >= renderer.sharedMaterials.Length))
            {
                throw new ArgumentOutOfRangeException(nameof(materialIndex), "目标材质槽不存在。");
            }

            _renderer = renderer;
            _materialIndex = materialIndex;
            _original.ReadFrom(renderer, materialIndex);
            ReadEffectiveParameters();
        }

        /// <summary>提交当前全部参数一次。目标已经销毁或归还时抛出异常，提示调用者检查对象寿命。</summary>
        public void Apply()
        {
            EnsureBound();
            Parameters.ApplyTo(_renderer, _materialIndex);
            _published = true;
        }

        /// <summary>
        /// 使用一份只读RevModel投影Shader参数。立即应用初值，之后每次有效提交重算并提交一次。
        /// 回调只填写本组表现参数，在主线程同步执行。新跟随替换旧订阅，离开时随本绑定释放。
        /// </summary>
        public void Follow<T>(RevModelView<T> view, Action<RevShaderBlock, T> write) where T : unmanaged, IEquatable<T>
        {
            EnsureBound();
            if (write == null)
            {
                throw new ArgumentNullException(nameof(write));
            }
            if (!view.TryRead(out _, out _))
            {
                throw new InvalidOperationException("Shader绑定需要有效的RevModel视图。");
            }

            StopFollowing();
            _subscription = view.Subscribe(ApplySnapshot);
            try
            {
                ApplySnapshot();
            }
            catch
            {
                StopFollowing();
                throw;
            }

            /// <summary>读取整份已提交的状态。投影成功才将暂存参数交给Renderer。</summary>
            void ApplySnapshot()
            {
                if (!IsBound)
                {
                    Dispose();
                    return;
                }
                if (!view.TryRead(out T value, out _))
                {
                    return;
                }

                try
                {
                    write(Parameters, value);
                }
                catch
                {
                    // 回调可能只填了一半。重新取已发布的值，保持下一次手动提交和画面的状态一致。
                    if (IsBound)
                    {
                        ReadEffectiveParameters();
                    }
                    throw;
                }
                if (IsBound)
                {
                    Apply();
                }
            }
        }

        /// <summary>停止跟随模型，保留当前画面。后续可手动提交或接另一份模型。</summary>
        public void StopFollowing()
        {
            _subscription.Dispose();
            _subscription = default;
        }

        /// <summary>释放模型观察，并恢复接管前的覆盖。Renderer已销毁时只回收本地缓冲。重复释放安全。</summary>
        public void Dispose()
        {
            StopFollowing();
            Renderer target = _renderer;
            _renderer = null;
            try
            {
                if (target != null && _published)
                {
                    if (_original.IsEmpty)
                    {
                        RevShader.ClearOverrides(target, _materialIndex);
                    }
                    else
                    {
                        _original.ApplyTo(target, _materialIndex);
                    }
                }
            }
            finally
            {
                _published = false;
                Parameters.Clear();
                _original.Clear();
            }
        }

        /// <summary>拷入生效的覆盖。材质槽原来为空时继承Renderer级参数，以便新槽接管时保留当前外观。</summary>
        private void ReadEffectiveParameters()
        {
            Parameters.ReadFrom(_renderer, _materialIndex);
            if (_materialIndex >= 0 && Parameters.IsEmpty)
            {
                // 单槽块优先于整Renderer块。这里复制初值，释放空槽时重新让Unity继承Renderer块。
                Parameters.ReadFrom(_renderer);
            }
        }

        /// <summary>拒绝向已归还或已销毁的目标提交，防止迟到引用改写下一次绑定。</summary>
        private void EnsureBound()
        {
            if (!IsBound)
            {
                throw new ObjectDisposedException(nameof(RevShaderBinding), "Shader绑定已释放或Renderer已销毁。");
            }
        }
    }
}
