using System;
using RevGame.Data;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>按钮始终占原来的位置。只让内层奖励袋随鼠标或第一根手指倾斜，滑动与长按不触发领取。</summary>
    internal sealed class RewardFoilBag : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerMoveHandler, IPointerDownHandler, IPointerUpHandler, IBeginDragHandler, IDragHandler
    {
        /// <summary>包装和图标在各自纹理中的起点。</summary>
        private static readonly int CellsId = RevShader.Id("_Cells");
        /// <summary>传给材质的局部指针、悬停和按压程度。</summary>
        private static readonly int PoseId = RevShader.Id("_Pose");
        /// <summary>每个槽位的光轴初始角、撕口进度与封条可见度。</summary>
        private static readonly int PhaseId = RevShader.Id("_Phase");
        /// <summary>本袋独占材质，不改预制体上的共用模板。</summary>
        private RevShaderMaterial _paint;
        /// <summary>随姿态变化的袋面，文字也随其根节点运动。</summary>
        private RewardFoilSurface _film;
        /// <summary>袋面背后的暖光。</summary>
        private RawImage _glow;
        /// <summary>整袋淡入与未选中时退场的透明度。</summary>
        private CanvasGroup _fade;
        /// <summary>固定的按钮矩形。</summary>
        private RectTransform _slot;
        /// <summary>袋子和文字共用的显示根。</summary>
        private RectTransform _face;
        /// <summary>从左到右的选项编号，始终与业务下标相同。</summary>
        private int _index;
        /// <summary>空闲值允许鼠标负编号正常参与按压。</summary>
        private const int Idle = int.MinValue;
        /// <summary>当前按压的指针编号。</summary>
        private int _finger = Idle;
        /// <summary>记录按压开始的时间，长按只看光效。</summary>
        private float _downAt;
        /// <summary>鼠标悬停标记，触屏松手时始终清除。</summary>
        private bool _hover;
        /// <summary>入场完成后为 1。</summary>
        private float _arrival;
        /// <summary>领取演出中锁定所有指针。</summary>
        private bool _leaving;
        /// <summary>平滑插值的目标值。</summary>
        private Vector2 _target;
        /// <summary>插值后的实际双轴位置。</summary>
        private Vector2 _tilt;
        /// <summary>悬停抬起比例。</summary>
        private float _weight;
        /// <summary>局部凹陷比例。</summary>
        private float _press;
        /// <summary>只注册一次的平滑回调。</summary>
        private Action _tick;
        /// <summary>标记是否还需要在后续帧继续收敛。</summary>
        private bool _scheduled;
        /// <summary>当前显示的图案编号，供开发态回读。</summary>
        internal int Crest { get; private set; }

        /// <summary>面板建好三袋后各绑定一次。材质和网格的所有权跟随本袋。</summary>
        internal void Bind(int index, RectTransform face, RewardFoilSurface film, RawImage glow, Material template)
        {
            _index = index;
            _slot = (RectTransform)transform;
            _face = face;
            _film = film;
            _glow = glow;
            _fade = face.gameObject.AddComponent<CanvasGroup>();
            _paint = RevShader.OwnMaterial(template);
            _film.material = _paint.Material;
            _tick = Tick;
            Enter(0);
        }

        /// <summary>固定枚举顺序与 RewardCrests 源稿一致，前九格为同名牌，后九格为新棋子。</summary>
        internal void SetReward(RewardKind kind, int piece, BoostKind boost)
        {
            int wrap;
            if (kind == RewardKind.TeamBoost)
            {
                wrap = boost == BoostKind.Attack ? 1 : boost == BoostKind.Speed ? 4 : 5;
                Crest = 18 + (int)boost;
            }
            else if (kind == RewardKind.EyeStone)
            {
                wrap = 3;
                Crest = 21;
            }
            else
            {
                bool copy = kind == RewardKind.DuplicateCard;
                wrap = copy ? 0 : 2;
                Crest = (copy ? 0 : 9) + piece;
            }
            _paint.Material.SetVector(CellsId, new Vector4(wrap % 3 * 432 + 2, wrap / 3 * 704 + 2,
                Crest % 5 * 320, Crest / 5 * 320));
        }

        /// <summary>逐个进入，过冲只改变显示位置，不改变命中。</summary>
        internal void Enter(float progress)
        {
            _arrival = progress;
            _fade.alpha = Mathf.Clamp01(progress * 2);
            Apply();
        }

        /// <summary>切换到领奖演出。没有选中的袋子向下淡出，选中袋先归中，再揭开压纹封条。</summary>
        internal void Receipt(bool chosen, float progress)
        {
            if (!_leaving)
            {
                _leaving = true;
                ResetPointer();
                Enter(1);
            }
            float move = Mathf.SmoothStep(0, 1, progress / .36f);
            float tear = chosen ? Mathf.Clamp01((progress - .26f) / .43f) : 0;
            var offset = chosen ? new Vector2(-_slot.anchoredPosition.x, -_slot.anchoredPosition.y - 34) : Vector2.down * 128;
            _face.anchoredPosition = offset * move;
            _face.localRotation = Quaternion.Euler(0, 0, (_index - 1) * (move - 1) * 4.2f);
            _face.localScale = Vector3.one * Mathf.Lerp(BaseScale, chosen ? 1.025f : .81f, move);
            _fade.alpha = chosen ? 1 : 1 - move;
            _glow.color = new Color(1, .83f, .34f, chosen ? move : 0);
            _paint.Material.SetVector(PhaseId, new Vector4(1.89f * _index, tear, 1 - tear, 0));
            _film.Pose(Vector2.zero, 0, tear);
        }

        /// <summary>中央袋直立，左右两袋略小。</summary>
        private float BaseScale => _index == 1 ? 1f : .957f;

        /// <summary>图案、说明和高光使用同一份倾角，中央袋抬起量较小以避开标题。</summary>
        private void Apply()
        {
            float lift = _index == 1 ? 3 : 12;
            _face.anchoredPosition = Vector2.up * ((1 - _arrival) * 54 + _weight * lift - _press * 5);
            _face.localScale = Vector3.one * BaseScale * (.92f + .08f * _arrival + .036f * _weight - .026f * _press);
            _face.localRotation = Quaternion.Euler(-11 * _tilt.y, -15 * _tilt.x,
                (1 - _index) * 4.2f * (1 - _weight * .72f) - 1.5f * _tilt.x);
            _glow.color = new Color(1, .86f, .34f, _weight);
            _paint.Material.SetVector(PoseId, new Vector4(_tilt.x, _tilt.y, _weight, _press));
            _paint.Material.SetVector(PhaseId, new Vector4(1.89f * _index, 0, 1, 0));
            _film.Pose(_tilt, _press, 0);
        }

        /// <summary>只在手势未稳定时注册驱动，避免静置牌在每帧提交网格。</summary>
        private void Schedule()
        {
            if (!_scheduled && !_leaving && isActiveAndEnabled)
            {
                _scheduled = RevMono.AddUpdate(_tick, this);
            }
        }

        /// <summary>读取固定按钮的局部位置，归一化到负一至一，触摸拖出边缘也能平滑回落。</summary>
        private void Follow(PointerEventData e)
        {
            if (!_leaving && RectTransformUtility.ScreenPointToLocalPointInRectangle(_slot, e.position,
                _finger == Idle ? e.enterEventCamera : e.pressEventCamera, out var point))
            {
                _target = new Vector2(Mathf.Clamp(point.x / 214, -1, 1), Mathf.Clamp(-point.y / 350, -1, 1));
                Schedule();
            }
        }

        /// <summary>每次更新只处理当前被触碰的袋子。回正和悬停稳定后都停止回调。</summary>
        private void Tick()
        {
            float dt = Mathf.Min(.06f, Time.unscaledDeltaTime);
            float weight = _hover || _finger != Idle ? 1 : 0;
            float press = _finger == Idle ? 0 : 1;
            _tilt = Vector2.Lerp(_tilt, _target, 1 - Mathf.Exp(-18 * dt));
            _weight = Mathf.MoveTowards(_weight, weight, 7 * dt);
            _press = Mathf.MoveTowards(_press, press, 11 * dt);
            if ((_target - _tilt).sqrMagnitude < .0001f && _weight == weight && _press == press)
            {
                _tilt = _target;
                StopTick();
            }
            Apply();
        }

        /// <summary>解除当前袋子的插值回调。</summary>
        private void StopTick()
        {
            if (_scheduled)
            {
                RevMono.RemoveUpdate(_tick);
                _scheduled = false;
            }
        }

        /// <summary>鼠标移入即可观察反光，触摸必须在袋内按下。</summary>
        public void OnPointerEnter(PointerEventData e)
        {
            if (e.pointerId < 0 && _finger == Idle)
            {
                _hover = true;
                Follow(e);
            }
        }

        /// <summary>拖动只跟随最先按下的指针。</summary>
        public void OnPointerMove(PointerEventData e)
        {
            if (_finger == e.pointerId || (_finger == Idle && _hover && e.pointerId < 0))
            {
                Follow(e);
            }
        }

        /// <summary>鼠标离开时回正，按住拖出则等松手处理。</summary>
        public void OnPointerExit(PointerEventData e)
        {
            if (e.pointerId < 0)
            {
                _hover = false;
                if (_finger == Idle)
                {
                    _target = Vector2.zero;
                    Schedule();
                }
            }
        }

        /// <summary>按下只产生压痕，不提交奖励。</summary>
        public void OnPointerDown(PointerEventData e)
        {
            if (_leaving || _finger != Idle || e.button != PointerEventData.InputButton.Left)
            {
                e.eligibleForClick = false;
                return;
            }
            _finger = e.pointerId;
            _downAt = Time.unscaledTime;
            Follow(e);
        }

        /// <summary>越过事件系统的拖动阈值后，即便回到原处松手也不能领取。</summary>
        public void OnBeginDrag(PointerEventData e)
        {
            e.eligibleForClick = false;
        }

        /// <summary>接管滑动，阻止滑动抬手转为按钮点击。</summary>
        public void OnDrag(PointerEventData e)
        {
            e.eligibleForClick = false;
            if (e.pointerId == _finger)
            {
                Follow(e);
            }
        }

        /// <summary>长按只供看光。普通短按由原来的 Button 在松手后交给剧情门禁。</summary>
        public void OnPointerUp(PointerEventData e)
        {
            if (_finger != e.pointerId)
            {
                e.eligibleForClick = false;
                return;
            }
            if (e.dragging || Time.unscaledTime - _downAt >= .53f)
            {
                e.eligibleForClick = false;
            }
            _finger = Idle;
            if (!_hover)
            {
                _target = Vector2.zero;
            }
            Schedule();
        }

        /// <summary>清除压痕与悬停，不让切后台前的触摸继续持有按钮。</summary>
        private void ResetPointer()
        {
            StopTick();
            _finger = Idle;
            _hover = false;
            _target = _tilt = Vector2.zero;
            _weight = _press = 0;
        }

        /// <summary>失焦时撤销尚未完成的手势。</summary>
        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                RestorePose();
            }
        }

        /// <summary>隐藏或释放时停止调度，正常阅读状态恢复初始朝向。</summary>
        private void OnDisable()
        {
            RestorePose();
        }

        /// <summary>失焦与隐藏共用回正逻辑，不打断已经提交的开袋演出。</summary>
        private void RestorePose()
        {
            ResetPointer();
            if (_paint != null && !_leaving)
            {
                Apply();
            }
        }

        /// <summary>强制清场时子节点可能先于宿主销毁，补偿归还本袋资源。</summary>
        private void OnDestroy()
        {
            Release();
        }

        /// <summary>面板销毁前断开袋面引用，再归还独占材质。</summary>
        internal void Release()
        {
            ResetPointer();
            _leaving = true;
            if (_film != null)
            {
                _film.material = null;
            }
            _paint?.Dispose();
            _paint = null;
        }
    }
}
