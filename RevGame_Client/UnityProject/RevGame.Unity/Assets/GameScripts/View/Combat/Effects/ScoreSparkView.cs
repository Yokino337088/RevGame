using DG.Tweening;
using DG.Tweening.Core;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>
    /// 一颗积分飞星：单个UI四边形由共享Shader画星核/碎光/短尾，不加载散图、不复制材质。
    /// 使用RevPool复用，DOTween走弧线，归池时停止动画；飞行完成只通知面板回收，不增加积分。
    /// </summary>
    [RevPoolPrefab(RevResPath.Effects_Combat, "ScoreSpark", Group = RevResGroup.Battle)]
    public sealed class ScoreSparkView : MonoBehaviour, IRevPoolable
    {
        [SerializeField] private Image glow;
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>积分飞星真正绘制的材质，网页读条从池里借出时使用此引用。</summary>
        internal Material BrowserSparkMaterial => glow == null ? null : glow.material;
#endif
        private RectTransform _rect;
        private Tween _flight;
        private System.Action<ScoreSparkView> _finished;
        private float _progress;
        /// <summary>当前租约在 HUD 局部像素中的三点贝塞尔轨迹，下一次 Fly 覆盖。</summary>
        private Vector2 _start, _bend, _end;
        /// <summary>本次飞行的基础色。每次取样按进度重算透明度。</summary>
        private Color _tint;
        /// <summary>每个飞星实例只绑定一次进度读取，复用 DOTween 的 float 轨道。</summary>
        private DOGetter<float> _readProgress;
        /// <summary>每个飞星实例复用一次绑定的进度写入回调。</summary>
        private DOSetter<float> _writeProgress;
        /// <summary>仅在本次轨道自然结束时回收。归池取消时不触发。</summary>
        private TweenCallback _completeFlight;
        public bool IsFlying => _flight != null;
        /// <summary>记录视图与可复用委托，避免每颗飞星都捕获轨迹和颜色。</summary>
        private void Awake()
        {
            _rect = (RectTransform)transform;
            _readProgress = () => _progress;
            _writeProgress = WriteProgress;
            _completeFlight = Finish;
        }

        /// <summary>
        /// start/end为HUD叠加画布的局部像素坐标，lane只错开弧线与时长，不影响分数。
        /// 完成回调由所属HUD移除活动登记；无论正常结束或中途归池，动画都只能结束一次。
        /// </summary>
        public void Fly(Vector2 start, Vector2 end, bool critical, int lane, System.Action<ScoreSparkView> finished)
        {
            Stop(); _finished = finished; _progress = 0;
            _rect.anchorMin = _rect.anchorMax = new Vector2(.5f, .5f);
            _rect.anchoredPosition = start;
            _start = start;
            _end = end;
            _bend = Vector2.Lerp(start, end, .45f) + new Vector2((lane % 3 - 1) * 55f, 110f + lane % 4 * 24f);
            _tint = critical ? new Color(1f, .55f, .13f) : new Color(.48f, .95f, 1f);
            _flight = DOTween.To(_readProgress, _writeProgress, 1f, .66f + lane % 3 * .035f)
                .SetEase(Ease.Linear).SetUpdate(true).OnComplete(_completeFlight);
        }

        /// <summary>沿原时间曲线采样弧线、切向与透明度，完全由当前租约的值决定。</summary>
        private void WriteProgress(float t)
        {
            _progress = t;
            float p = t * t, q = 1f - p;
            _rect.anchoredPosition = q * q * _start + 2f * q * p * _bend + p * p * _end;
            Vector2 tangent = 2f * q * (_bend - _start) + 2f * p * (_end - _bend);
            _rect.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg);
            _rect.localScale = new Vector3(1f + t * .75f, 1f - t * .25f, 1f);
            _tint.a = Mathf.Min(Mathf.Clamp01(t / .08f), Mathf.Clamp01((1f - t) / .14f));
            glow.color = _tint;
        }

        private void Finish()
        {
            _flight = null;
            System.Action<ScoreSparkView> callback = _finished; _finished = null;
            callback?.Invoke(this);
            RevPool.Return(this, 0);
        }
        private void Stop() { _flight?.Kill(false); _flight = null; _finished = null; }
        public void OnPoolGet() { Stop(); }
        public void OnPoolReturn() { Stop(); }
        private void OnDisable() { Stop(); }
        private void OnDestroy() { Stop(); }
    }
}
