#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>预览临时接管原画与格面。离场先还原 Renderer，再结束本次租用。</summary>
    public sealed partial class GamePresentation
    {
        /// <summary>一次开发者预览的资源所有者。原战斗保留自己的格面和背景租约。</summary>
        internal sealed class ChapterPassagePreview : IDisposable
        {
            /// <summary>发起预览的场景表现。只有当前 Renderer 还归预览时才恢复原画。</summary>
            private readonly GamePresentation _owner;
            /// <summary>本次只给预览加载的目标背景。</summary>
            private readonly ChapterBackgroundLease _targetBackground;
            /// <summary>预览期间保留的上一份正式背景，出场交还表现或在场景销毁时释放。</summary>
            private ChapterBackgroundLease _originalBackground;
            /// <summary>正式背景入场时刻，预览收尾时恢复。</summary>
            private float _originalArrival;
            /// <summary>目标章格面模板的具名引用。</summary>
            private RevResLease _template;
            /// <summary>整盘预览格面共用的运行时材质。</summary>
            private Material _previewSurface;
            /// <summary>换图前正式战场使用的章号。</summary>
            private readonly int _source;
            /// <summary>GM 指定的目标美术章节。</summary>
            private readonly int _destination;
            /// <summary>取消时先作废等待；迟到的资源也不得再修改当前画面。</summary>
            private bool _disposed;

            /// <summary>目标格面真正提交后才报告其章号，加载期间继续显示原棋盘。</summary>
            internal int DisplayedSurfaceChapter => _originalBackground == null ? _source : _destination;

            /// <summary>在异步装配前确定本次资源归属，取消时可即刻释放。</summary>
            internal ChapterPassagePreview(GamePresentation owner, int source, int destination)
            {
                _owner = owner;
                _source = source;
                _destination = destination;
                _targetBackground = new ChapterBackgroundLease(destination, owner.BackgroundStyle(destination));
            }

            /// <summary>同时借目标格面和背景。预览素材第一次加载失败时，由流程返回具体原因。</summary>
            internal async RevTask LoadAsync()
            {
                _template = BoardView.BorrowPassageSurface(_destination);
                await _targetBackground.LoadAsync(_destination, nameof(ChapterPassagePreview));
                if (_disposed)
                {
                    return;
                }
                RevResHandle handle = _template.Handle;
                float deadline = Time.realtimeSinceStartup + 8f;
                while (!_disposed && handle.IsLoading && Time.realtimeSinceStartup < deadline)
                {
                    await RevTaskScheduler.NextFrame();
                }
                if (_disposed)
                {
                    return;
                }
                if (!handle.IsLoaded || !(handle.Content is Material source) || source.shader == null || !source.shader.isSupported)
                {
                    throw new InvalidOperationException("预览格面加载失败：" + handle.ErrorReason);
                }
                _previewSurface = BoardView.CreateChapterSurfaceMaterial(source, _destination);
            }

            /// <summary>旧画已被相机捕获后才临时提交目标章。整个过程中没有发奖或布阵。</summary>
            internal void Show()
            {
                if (_disposed || !_owner.CanRevealChapter(_source))
                {
                    throw new InvalidOperationException("预览期间原战场已变化，请在就绪后重试");
                }
                _originalBackground = _owner._currentBackground;
                _originalArrival = _owner._backgroundArrivalTime;
                _owner.BindChapterBackground(_targetBackground, _destination, Time.unscaledTime);
                _owner._backgroundBoard.DisplayPreviewSurface(_previewSurface);
            }

            /// <summary>已显示时交还旧章原画和格面。进出场竞态中，仅归还本次还持有的资源。</summary>
            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                try
                {
                    if (_originalBackground != null && _owner != null && !_owner._released &&
                        ReferenceEquals(_owner._currentBackground, _targetBackground))
                    {
                        _owner._backgroundBoard?.DisplayPreviewSurface(null);
                        _owner.BindChapterBackground(_originalBackground, _source, _originalArrival);
                    }
                }
                finally
                {
                    if (_originalBackground != null && (_owner == null || !ReferenceEquals(_owner._currentBackground, _originalBackground)))
                    {
                        _originalBackground.Dispose();
                    }
                    _targetBackground.Dispose();
                    _template?.Dispose();
                    if (_previewSurface != null)
                    {
                        UnityEngine.Object.Destroy(_previewSurface);
                    }
                }
            }
        }
    }
}
#endif
