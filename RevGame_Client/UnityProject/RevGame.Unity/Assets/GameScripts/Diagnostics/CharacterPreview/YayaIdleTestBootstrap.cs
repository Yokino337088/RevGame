// 仅TestScene使用：为直接摆入场景的Sprite动画提供正式AB图集绑定。
using Revolution;
using RevGame.View;
using UnityEngine;
namespace RevGame.Diagnostics
{
    /// <summary>在本模块中保存或提交鸦鸦空闲测试启动装配用到的数据。</summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class YayaIdleTestBootstrap : MonoBehaviour
    {
        /// <summary>供本模块执行业务操作和读取状态的图集服务引用。</summary>
        private GameSpriteAtlasService _atlas;
        /// <summary>Unity 初始化组件时取得后续逻辑依赖的引用。</summary>
        private void Awake()
        {
#if UNITY_EDITOR
            RevResBootstrap.UseABInEditor = true;
#endif
            RevInitialize.Initialize();
            _atlas = new GameSpriteAtlasService();
        }
        // Unity生命周期薄适配，异步加载仍使用RevTask；加载失败记录明确原因。
        private async void Start()
        {
            try
            {
                await _atlas.PreloadAsync(new[] { "YayaIdle24" });
                GameObject preview = GameObject.Find("YayaIdle24Preview");
                if (preview != null)
                {
                    SpriteRenderer renderer = preview.GetComponent<SpriteRenderer>();
                    Sprite sprite = renderer.sprite;
                    renderer.sprite = null;
                    renderer.sprite = sprite;
                    preview.GetComponent<Animator>().Play(0, 0, 0);
                }
            }
            catch (System.Exception error)
            {
                RevLog.Error("鸦鸦TestScene图集加载失败：" + error, "RevGame");
            }
        }
        /// <summary>对象销毁时释放组件持有的资源和回调。</summary>
        private void OnDestroy()
        {
            if (_atlas != null)
            {
                _atlas.Dispose();
                _atlas = null;
            }
        }
    }
}
