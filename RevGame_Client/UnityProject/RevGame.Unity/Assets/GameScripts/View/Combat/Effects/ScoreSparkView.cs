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
        /// <summary>负责绘制辉光的图像控件。</summary>
        [SerializeField] private Image glow;
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>积分飞星真正绘制的材质，网页读条从池里借出时使用此引用。</summary>
        internal Material BrowserSparkMaterial => glow == null ? null : glow.material;
#endif
        /// <summary>战斗表现场景或预制体中用于矩形的节点。</summary>
        private RectTransform _rect;
        /// <summary>保存飞行的动画引用，供战斗表现停止或替换本次播放。</summary>
        private Tween _flight;
        /// <summary>战斗表现处理已结束时调用的回调。</summary>
        private System.Action<ScoreSparkView> _finished;
        /// <summary>保存进度，供战斗表现读取。</summary>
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
        /// <summary>判断此刻是否处于 Flying 状态。</summary>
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

        /// <summary>完成当前战斗表现。</summary>
        private void Finish()
        {
            _flight = null;
            System.Action<ScoreSparkView> callback = _finished; _finished = null;
            callback?.Invoke(this);
            RevPool.Return(this, 0);
        }
        /// <summary>停止当前战斗表现。</summary>
        private void Stop() { _flight?.Kill(false); _flight = null; _finished = null; }
        /// <summary>实例从池中取出时重置本次使用所需的状态。</summary>
        public void OnPoolGet() { Stop(); }
        /// <summary>实例归还对象池时清理本次使用留下的状态。</summary>
        public void OnPoolReturn() { Stop(); }
        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable() { Stop(); }
        /// <summary>对象销毁时释放组件持有的资源和回调。</summary>
        private void OnDestroy() { Stop(); }
    }
}
