using RevGame.Pvp.Duel;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>仅在本局的背景材质上绘制斜照。镜头先定取景，角色与地环的画布坐标才能换算成同一组屏幕像素。</summary>
    public sealed partial class DuelCameraRig
    {
        /// <summary>环境秒、月蚀深度和两席地环反光。</summary>
        private static readonly int SunPhase = Shader.PropertyToID("_SunPhase");
        /// <summary>双脚投影横坐标与权重，角色跳起时减淡。</summary>
        private static readonly int Feet = Shader.PropertyToID("_Feet");
        /// <summary>两次落点、站立线和实际屏幕宽度，以高 1080 的画幅计。</summary>
        private static readonly int Ground = Shader.PropertyToID("_Ground");
        /// <summary>两席旋踢位置和带朝向的反光权重。</summary>
        private static readonly int KickLight = Shader.PropertyToID("_KickLight");
        /// <summary>动态背景开关，独立于战斗声画时钟。</summary>
        private static readonly int Wind = Shader.PropertyToID("_Wind");
        /// <summary>擂台预制体持有的模板，离场前还给 Image。</summary>
        private Material _terraceSource;
        /// <summary>每座擂台一份可写材质，避免互相覆盖观战和回放。</summary>
        private Material _terrace;
        /// <summary>背景侧翼的花瓣和光尘，与底图同移。</summary>
        private DuelTerraceAir _air;
        /// <summary>冻结动态背景时保持最后一帧风向。初值取预演首帧。</summary>
        private float _breeze = 1.85f;
        /// <summary>当前帧明暗，只有中断需要从前一帧淡出。</summary>
        private float _night;
        /// <summary>上一帧是否允许环境流动，避免反复设置同一材质参数。</summary>
        private bool _moving;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>录制读回最后一次提交的材质向量，便于和响指、地环的帧号核对。</summary>
        internal Vector4 TerraceForCheck => _terrace != null ? _terrace.GetVector(SunPhase) : Vector4.zero;
        /// <summary>仅当实际画布使用受支持的本局材质且分区已绑定时为真。</summary>
        internal bool TerraceReadyForCheck => _terrace != null && Backdrop.material == _terrace &&
            _terrace.shader.isSupported && _terrace.GetTexture("_Zones") != null;
#endif

        /// <summary>装配后景一次。兼容旧包的普通着色，只有新材质才接收分区和双人落点。</summary>
        private void BindTerrace()
        {
            if (_terrace != null)
            {
                return;
            }
            _terraceSource = Backdrop.material;
            if (_terraceSource == null || !_terraceSource.HasProperty(SunPhase) || !_terraceSource.shader.isSupported)
            {
                Backdrop.color = DuelActionTiming.ArenaTint(0);
                return;
            }
            _terrace = new Material(_terraceSource) { hideFlags = HideFlags.DontSave };
            Backdrop.color = Color.white;
            Backdrop.material = _terrace;
            var air = new GameObject("TerraceAir", typeof(RectTransform), typeof(CanvasRenderer));
            air.transform.SetParent(Backdrop.rectTransform, false);
            _air = air.AddComponent<DuelTerraceAir>();
            _air.Initialize();
            _moving = true;
            ResetTerrace();
        }

        /// <summary>重连、回放跳转及关闭时清空受击光。环境时钟独立，重连不改变树影方向。</summary>
        private void ResetTerrace()
        {
            _night = 0;
            if (_terrace != null)
            {
                _terrace.SetVector(SunPhase, new Vector4(_breeze, 0, 0, 0));
                _terrace.SetVector(KickLight, Vector4.zero);
                _terrace.SetVector(Feet, Vector4.zero);
                _air.Present(_breeze, 0, 0);
            }
        }

        /// <summary>旋踢弧光在接触前展开、命中时最亮，回收后不继续压暗地砖。以正负号传递方向。</summary>
        private static float SweepLight(int action, float age, int facing)
        {
            if (action != 6)
            {
                return 0;
            }
            float seconds = (age - DuelConfig.ActionHitFrame(6)) * DuelActionTiming.Step;
            return facing * (1 - Mathf.SmoothStep(0, 1, Mathf.Abs(seconds) / (seconds < 0 ? .15f : .19f)));
        }

        /// <summary>跟随本帧画布的最终姿态，取原声驱动的较深月蚀。空挥不映地环，双人互击分别传入两个真实落点。</summary>
        internal void PaintTerrace(in DuelSnapshot view, DuelStrikeEffects effects, Vector2 first, Vector2 second,
            Vector2 phases, float firstFlock, float secondFlock)
        {
            float shade = Mathf.Max(DuelActionTiming.Eclipse(firstFlock), DuelActionTiming.Eclipse(secondFlock));
            // 只有被打断才补短淡出。正常施法直接使用声画时间，不能再平滑一次拖慢复明。
            _night = firstFlock < 0 && secondFlock < 0 ? Mathf.MoveTowards(_night, 0, Time.unscaledDeltaTime * 8) : shade;
            if (_terrace == null)
            {
                Backdrop.color = DuelActionTiming.ArenaTint(_night);
                return;
            }
            if (_viewport.y < 1 || _castLayer == null)
            {
                return;
            }
            var budget = GameDisplaySettings.Budget;
            bool moving = budget.Enabled(RevVisualMute.Background);
            if (moving != _moving)
            {
                _moving = moving;
                _terrace.SetFloat(Wind, moving ? 1 : 0);
            }
            if (moving)
            {
                _breeze += Mathf.Min(.05f, Time.unscaledDeltaTime);
            }
            _air.Present(_breeze, _night, moving ? budget.EffectBudget(0, 1, 2) : 0);

            // 角色父层先缩放再平移，镜头震动包含在舞台位置里。脚底离角色中心 204 个原画像素。
            float unit = 1080f / _viewport.y;
            float scale = unit * PresentationScale;
            Vector2 stage = Fighters.anchoredPosition + _castLayer.anchoredPosition * _scale;
            float origin = (_viewport.x * .5f + stage.x) * unit;
            float floor = (_viewport.y * (1 - Fighters.pivot.y) - stage.y) * unit + 204 * scale;
            float x = origin + first.x * scale;
            float y = origin + second.x * scale;
            float echoA = effects.RingLight(0, out float a);
            float echoB = effects.RingLight(1, out float b);
            _terrace.SetVector(SunPhase, new Vector4(_breeze, _night, echoA, echoB));
            _terrace.SetVector(Ground, new Vector4(origin + a * scale, origin + b * scale, floor, _viewport.x * unit));
            _terrace.SetVector(Feet, new Vector4(x, y, Mathf.Clamp(1 - first.y / 250, .2f, 1), Mathf.Clamp(1 - second.y / 250, .2f, 1)));
            _terrace.SetVector(KickLight, new Vector4(x, y,
                SweepLight(view.FirstAction, view.FirstAge + phases.x, view.FirstFacing),
                SweepLight(view.SecondAction, view.SecondAge + phases.y, view.SecondFacing)));
        }

        /// <summary>释放擂台资源租约前还原材质，子画布由舞台一起销毁。</summary>
        internal void ReleaseTerrace()
        {
            if (_terrace != null)
            {
                if (Backdrop != null)
                {
                    Backdrop.material = _terraceSource;
                }
                Destroy(_terrace);
                _terrace = null;
            }
            _terraceSource = null;
        }

        /// <summary>舞台先于视图销毁时也释放自己的材质副本。</summary>
        private void OnDestroy()
        {
            ReleaseTerrace();
        }
    }
}
