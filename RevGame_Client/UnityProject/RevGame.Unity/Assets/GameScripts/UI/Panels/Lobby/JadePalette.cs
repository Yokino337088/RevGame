using Revolution;
using UnityEngine;
using UnityEngine.U2D;

namespace RevGame.UI
{
    /// <summary>由面板直接引用本页需要的图集切片，动态生成的开关也从这里取图。</summary>
    [DisallowMultipleComponent]
    public sealed class JadePalette : MonoBehaviour
    {
        /// <summary>每种图形占两格，第二格是点亮或特殊场景的版本。未使用的格子不挂资源。</summary>
        [SerializeField] private Sprite[] _pictures;

        /// <summary>只持有本面板自己向图集借出的克隆，关闭资源实例时逐一释放。</summary>
        private Sprite[] _copies;

        /// <summary>原始 Sprite 还没绑定纹理时，从当前已预热的菜单图集读取一次，不重复加载 AB。</summary>
        internal Sprite Read(SettingsInk.Style style, bool selected)
        {
            int index = (int)style * 2 + (selected ? 1 : 0);
            var picture = _pictures != null && index < _pictures.Length ? _pictures[index] : null;
            if (picture == null || picture.texture != null || !Application.isPlaying)
            {
                return picture;
            }
            _copies ??= new Sprite[_pictures.Length];
            if (_copies[index] == null || _copies[index].texture == null)
            {
                var atlas = RevResManager.Get(RevResPath.Atlases, "UIMenus").Content as SpriteAtlas;
                if (_copies[index] != null)
                {
                    Destroy(_copies[index]);
                }
                _copies[index] = atlas == null ? null : atlas.GetSprite(picture.name);
            }
            return _copies[index];
        }

        /// <summary>不销毁预制体原图和图集纹理，只释放 GetSprite 返回的切片对象。</summary>
        private void OnDestroy()
        {
            if (_copies != null)
            {
                foreach (var copy in _copies)
                {
                    if (copy != null)
                    {
                        Destroy(copy);
                    }
                }
            }
        }

#if UNITY_EDITOR
        /// <summary>离屏的 AB 夹具没有正式场景预热，把所有可切换状态统一接到夹具持有的真实图集。</summary>
        public void BindPreview(System.Func<string, Sprite> resolve)
        {
            for (int i = 0; i < _pictures.Length; i++)
            {
                if (_pictures[i] != null)
                {
                    _pictures[i] = resolve(_pictures[i].name);
                }
            }
        }

        /// <summary>写入预制体的实际依赖，并把默认状态的图片直接设到控件上。</summary>
        public void BindPictures(Sprite[] pictures)
        {
            _pictures = pictures;
            foreach (var ink in GetComponentsInChildren<SettingsInk>(true))
            {
                ink.BindPicture(this);
            }
        }
#endif
    }
}
