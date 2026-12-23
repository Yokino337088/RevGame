using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>模型菜单归设置页持有，选择只改变候选，授权仍由使用按钮提交。</summary>
    public sealed partial class PvpAgentSettingsPanel
    {
        // 行间留出奶油白按钮的下沿。
        private const float RowHeight = 86f;
        // 遮罩接收列表外的点击，阻止触发下面的表单。
        private CanvasGroup _listShade;
        // 底板承载视口，开合时一起移动。
        private RectTransform _listPlate;
        // 视口负责滚动和裁剪。
        private ScrollRect _modelScroll;
        // 同一面板内复用行，关闭面板后随父节点销毁。
        private readonly List<Button> _modelRows = new List<Button>();
        // 服务商目录和首页配置共用滚动框，目录只实例化可见行。
        private bool _catalogOpen;
        // 下拉框展开后的顶部位置。
        private float _listTop;
        // 目录首条索引，滚动跨行时才更新标签。
        private int _firstModel;
        // 记录目标状态，允许收起中断展开。
        private bool _listOpen;
        // 面板退出时显式回收过渡。
        private Sequence _listMotion;

        /// <summary>新节点继承 UI 图层，避免独立相机下丢失点击。</summary>
        private static RectTransform MenuNode(Transform parent, string name)
        {
            var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            node.transform.SetParent(parent, false);
            return (RectTransform)node.transform;
        }

        /// <summary>第一次打开时装配遮罩、滚动视口和顶部对齐的内容区。</summary>
        private void BuildModelList()
        {
            var shade = MenuNode(transform, "modelListShade");
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            shade.sizeDelta = Vector2.zero;
            _listShade = shade.gameObject.AddComponent<CanvasGroup>();
            _listShade.alpha = 0;
            // 点击层和列表互为兄弟节点，行按钮和滚动手势不会冒泡到关闭层。
            var outside = MenuNode(shade, "dismissModelList");
            outside.anchorMin = Vector2.zero;
            outside.anchorMax = Vector2.one;
            outside.offsetMin = outside.offsetMax = Vector2.zero;
            // 全透明热区只接收输入，展开列表时保持页面原有亮度。
            var hitArea = outside.gameObject.AddComponent<Image>();
            hitArea.raycastTarget = true;
            hitArea.color = Color.clear;
            outside.gameObject.AddComponent<AgentDropdownDismiss>().Dismiss = CloseModelList;

            _listPlate = MenuNode(shade, "modelPlate");
            _listPlate.pivot = new Vector2(.5f, 1f);
            _listPlate.gameObject.AddComponent<AgentDropdownPlate>().raycastTarget = false;
            var viewport = MenuNode(_listPlate, "modelList");
            viewport.pivot = new Vector2(.5f, 1f);
            // 空白间距透给关闭层，行内拖动由父级 ScrollRect 处理。
            viewport.gameObject.AddComponent<RectMask2D>();
            _modelScroll = viewport.gameObject.AddComponent<ScrollRect>();
            _modelScroll.viewport = viewport;
            _modelScroll.horizontal = false;
            _modelScroll.movementType = ScrollRect.MovementType.Clamped;
            _modelScroll.scrollSensitivity = RowHeight;
            var content = MenuNode(viewport, "models");
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1f);
            _modelScroll.content = content;
            _modelScroll.onValueChanged.AddListener(_ => RefreshCatalogRows());
        }

        /// <summary>复制已经处理圆角的按钮，回调只捕获固定行号。</summary>
        private Button AddModelRow(int index)
        {
            var row = Instantiate(_savedModel.GetComponentInParent<Button>(true), _modelScroll.content);
            row.name = "modelOption" + index;
            row.image.raycastTarget = true;
            row.onClick = new Button.ButtonClickedEvent();
            row.onClick.AddListener(() => PickModel(index));
            var rect = (RectTransform)row.transform;
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = new Vector2(-12, 76);
            rect.anchoredPosition = new Vector2(0, -RowHeight * (index + .5f));
            var label = row.GetComponentInChildren<Text>(true);
            label.rectTransform.anchorMin = new Vector2(0, .5f);
            label.rectTransform.anchorMax = new Vector2(1, .5f);
            label.rectTransform.sizeDelta = new Vector2(-36, 64);
            label.rectTransform.anchoredPosition = new Vector2(0, 3);
            label.resizeTextMaxSize = 25;
            _modelRows.Add(row);
            return row;
        }

        /// <summary>每次打开按最新授权重绘，并将当前候选滚入可见范围。</summary>
        private void OpenModelList()
        {
            if (_listOpen)
            {
                CloseModelList();
                return;
            }
            var settings = Service.AgentSettings;
            var list = settings.Profiles;
            if (_custom || Service.AgentStorageBusy || list.Count == 0)
            {
                return;
            }
            ShowList(false, list.Count, list.FindIndex(item => item.id == _selectedId));
        }

        /// <summary>模型名输入框下方只留三行，避免超出屏幕下沿。</summary>
        private void ShowList(bool catalog, int count, int selected)
        {
            if (_listShade == null)
            {
                BuildModelList();
            }
            _confirm = false;
            _listOpen = true;
            _catalogOpen = catalog;
            _firstModel = -1;
            _listTop = catalog ? -126 : _seatMenu ? (_pickBlack ? 152 : 34) : 212;
            _listShade.gameObject.SetActive(true);
            _listShade.transform.SetAsLastSibling();
            _modelScroll.enabled = true;
            _modelScroll.StopMovement();
            int visible = Mathf.Min(catalog ? 3 : 4, count);
            // 与触发按钮共用中心和实际宽度，裁剪区及行内容依次向内留白。
            var trigger = (RectTransform)(catalog ? _model.transform : _savedModel.transform.parent);
            if (_seatMenu)
            {
                trigger = (RectTransform)(_pickBlack ? _blackLabel : _whiteLabel).transform.parent;
            }
            float width = trigger.rect.width;
            Place(_listPlate, trigger.anchoredPosition.x, _listTop + 12, width, visible * RowHeight + 30);
            var viewport = _modelScroll.viewport;
            viewport.anchorMin = viewport.anchorMax = new Vector2(.5f, 1f);
            viewport.anchoredPosition = new Vector2(0, -15);
            viewport.sizeDelta = new Vector2(width - 28, visible * RowHeight);
            var content = _modelScroll.content;
            content.sizeDelta = new Vector2(width - 28, count * RowHeight);
            content.anchoredPosition = new Vector2(0, Mathf.Clamp(selected - 1, 0, count - visible) * RowHeight);
            int needed = catalog ? Mathf.Min(4, count) : count;
            for (int i = 0; i < Mathf.Max(needed, _modelRows.Count); i++)
            {
                var row = i < _modelRows.Count ? _modelRows[i] : AddModelRow(i);
                row.gameObject.SetActive(i < needed);
                if (i >= needed || catalog)
                {
                    continue;
                }
                var settings = Service.AgentSettings;
                var item = settings.Profiles[i];
                string status = !_seatMenu && item.id == settings.Active.id ? "  ·  使用中" : i == selected ? "  ·  已选" : "";
                BindRow(row, i, i == selected, $"{i + 1}   {item.model}{status}\n{item.protocol}  ·  {new Uri(item.url).Host}");
            }
            RefreshCatalogRows();
#if UNITY_WEBGL && !UNITY_EDITOR
            // 浏览器密码框在画布外，暂时移出视区以保留尚未保存的输入。
            RevGame_LayoutAgentKey(-2, -2, .1f, .05f);
#endif
            RefreshSelection();
            AnimateModelList();
        }

        /// <summary>滚动时更新行号及屏幕位置，避免大型中转目录产生大量按钮。</summary>
        private void RefreshCatalogRows()
        {
            if (!_listOpen || !_catalogOpen || _models == null)
            {
                return;
            }
            int first = Mathf.Clamp(Mathf.FloorToInt(_modelScroll.content.anchoredPosition.y / RowHeight),
                0, Mathf.Max(0, _models.Length - 4));
            if (_firstModel == first)
            {
                return;
            }
            _firstModel = first;
            for (int i = 0; i < Mathf.Min(4, _models.Length); i++)
            {
                int index = first + i;
                string name = _models[index];
                BindRow(_modelRows[i], index, index > 0 && name == _model.text, index == 0 ? name : $"{index}/{_models.Length - 1}   {name}");
            }
        }

        /// <summary>目录和已存配置共用行，更新数据时复位高亮与位置。</summary>
        private static void BindRow(Button row, int index, bool selected, string title)
        {
            ((RectTransform)row.transform).anchoredPosition = new Vector2(0, -RowHeight * (index + .5f));
            row.interactable = true;
            row.image.color = selected ? new Color32(190, 241, 219, 255) : Color.white;
            row.GetComponentInChildren<Text>().text = title;
        }

        /// <summary>点任意行都收起，包括当前使用的唯一配置。存储忙时只关闭。</summary>
        private void PickModel(int index)
        {
            if (!_listOpen)
            {
                return;
            }
            if (_catalogOpen)
            {
                int selected = _firstModel + index;
                CloseModelList();
                if (selected == 0)
                {
                    EditModel("请输入服务商提供的模型名称");
                    return;
                }
                if (_models != null && selected > 0 && selected < _models.Length)
                {
                    _model.text = _models[selected];
                    Notice("已选择 " + _model.text + "，请测试连接后保存");
                }
                return;
            }
            var settings = Service.AgentSettings;
            if (Service.AgentStorageBusy || index >= settings.Profiles.Count)
            {
                CloseModelList();
                return;
            }
            var item = settings.Profiles[index];
            if (_seatMenu)
            {
                if (_pickBlack)
                {
                    _blackChoice = item.id;
                }
                else
                {
                    _whiteChoice = item.id;
                }
                RefreshSeats();
                CloseModelList();
                return;
            }
            _selectedId = item.id;
            CloseModelList();
            Notice("使用中 " + settings.Model + "    已选站点 " + new Uri(item.url).Host);
        }

        /// <summary>收起期间遮罩继续阻挡穿透点击。</summary>
        private void CloseModelList()
        {
            if (!_listOpen)
            {
                return;
            }
            _listOpen = false;
            _modelScroll.StopMovement();
            RefreshSelection();
            AnimateModelList();
        }

        /// <summary>从当前透明度和顶部位置接续，采用不受对局暂停影响的时钟。</summary>
        private void AnimateModelList()
        {
            _listMotion?.Kill();
            bool closing = !_listOpen;
            float duration = _listOpen ? .18f : .13f;
            _listMotion = DOTween.Sequence().SetUpdate(true).SetRecyclable(false).SetLink(gameObject);
            _listMotion.Join(_listShade.DOFade(_listOpen ? 1f : 0f, duration));
            _listMotion.Join(_listPlate.DOAnchorPosY(_listOpen ? _listTop : _listTop + 12, duration).SetEase(Ease.OutCubic));
            // 正常结束和被外部中断都释放遮罩，避免透明层持续拦截后续操作。
            _listMotion.SetAutoKill(true).OnKill(() =>
            {
                _listMotion = null;
                if (closing && !_listOpen && _listShade != null)
                {
                    _listShade.gameObject.SetActive(false);
#if UNITY_WEBGL && !UNITY_EDITOR
                    _keyLayoutDirty = true;
#endif
                }
            });
        }

        /// <summary>页面销毁前停止动画和惯性滚动。</summary>
        private void ResetModelList()
        {
            _listMotion?.Kill();
            _listMotion = null;
            _listOpen = false;
            if (_listShade != null)
            {
                _modelScroll.StopMovement();
                _listShade.gameObject.SetActive(false);
            }
        }
    }
}
