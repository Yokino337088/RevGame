using System;
using DG.Tweening;
using RevGame.Pvp.Duel;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>业务单向交给两张面板的画面数据，倒计时与百分比来自权威而非 Tween。</summary>
    public sealed class DuelPrepViewData
    {
        // 当前权威阶段，含两席的锁定状态和实际加载进度。
        public DuelPrepState State;
        /// <summary>保存黑方名称，供对战界面读取。</summary>
        public string BlackName;
        /// <summary>保存白方名称，供对战界面读取。</summary>
        public string WhiteName;
        // 黑为 1、白为 2，所有客户端使用同样的左右站位。
        public int LocalSeat;
        /// <summary>单位为秒。</summary>
        public int Seconds;
        /// <summary>标记当前对战界面是否允许可选取。</summary>
        public bool CanPick;
    }

    /// <summary>一席共用的 uGUI 组件。Prefab 保存布局和 Sprite，面板只更新画面。</summary>
    [Serializable]
    public sealed class DuelPrepSeatView
    {
        // 席位所属玩家，由权威席位信息刷新。
        public Text Player;
        /// <summary>脚下状态牌，选角和加载共用。</summary>
        public Image Plate;
        /// <summary>权威确认后切换到本席的锁定图。</summary>
        public Sprite Locked;
        // 准备或加载状态，跟随同一份权威快照。
        public Text Status;
        // 加载页的填充条，准备页留空。
        public Image Meter;
        // 加载页的百分比文字，与填充条共用补间值。
        public Text Percent;
        // 这些值仅驱动画面，不参与锁定或进度放行。
        private bool _locked;
        /// <summary>保存目标，供对战界面读取。</summary>
        private int _target = -1;
        /// <summary>保存填充的动画引用，供对战界面停止或替换本次播放。</summary>
        private Tween _fill;

        // 将本席的权威锁定与加载进度写到席位卡，立绘和角色名由预制体固定装配。
        internal void Paint(string player, string seat, bool locked, int progress, bool own)
        {
            Player.text = own ? "你" : ShortPlayerName(player);
            if (Meter != null)
            {
                Status.text = progress == 100 ? "鸦鸦 · 载入完成" : "鸦鸦 · 正在载入";
            }
            else if (!_locked && locked)
            {
                Plate.sprite = Locked;
                FrontMotion.Enter(Plate.transform, "tabs");
            }
            _locked = locked;
            if (Meter != null && _target != progress)
            {
                _target = progress;
                _fill?.Kill(false);
                if (!FrontMotion.Enabled)
                {
                    SetFill(progress / 100f);
                    return;
                }
                // 进度绝不使用回弹，避免数值超出权威进度。已结束的句柄也不能被别的 UI 借走。
                _fill = DOTween.To(() => Meter.fillAmount, SetFill, progress / 100f, FrontMotion.Duration("cover", true))
                    .SetEase(Ease.OutCubic).SetUpdate(true).SetRecyclable(false).SetLink(Meter.gameObject);
            }
        }

        // 席位徽记只有一行，过长昵称省略；截断处保留完整的 UTF-16 字符。
        private static string ShortPlayerName(string name)
        {
            const int labelUnits = 8;
            if (name.Length <= labelUnits)
            {
                return name;
            }
            int count = char.IsHighSurrogate(name[labelUnits - 1]) ? labelUnits - 1 : labelUnits;
            return name.Substring(0, count) + "…";
        }

        // 填充条与百分比共用同一个显示值，业务进度不会被补间改写。
        private void SetFill(float amount)
        {
            Meter.fillAmount = amount;
            Percent.text = Mathf.RoundToInt(amount * 100f) + "%";
        }

        // 面板退出时释放本席动画，避免回调碰到已关闭的控件。
        internal void Stop()
        {
            _fill?.Kill(false);
            _fill = null;
            FrontMotion.Reset(Plate.transform);
        }
    }

    /// <summary>选角和加载页共用席位结构与开关动效，子类只负责各自的中部内容。</summary>
    public abstract class DuelPrepPanelBase : RevUIPanel<DuelPrepViewData>
    {
        // 黑方席位按预制体布局显示在左侧。
        public DuelPrepSeatView BlackSeat;
        // 白方席位按预制体布局显示在右侧。
        public DuelPrepSeatView WhiteSeat;
        // 全屏遮挡与装饰脉冲只活在本次面板期间。
        public RectTransform Accent;
        /// <summary>保存封面，供对战界面读取。</summary>
        private CanvasGroup _cover;
        /// <summary>保存渐隐的动画引用，供对战界面停止或替换本次播放。</summary>
        private Tween _fade;
        /// <summary>只给设计框内的双席、徽章与标题播放动效。底图和倒计时布局保持稳定。</summary>
        private Transform _layout;

        /// <summary>选角与加载共用同一排版，编辑器离屏副本也可调用。白底原图的下沿弧线超出了默认切片。</summary>
        public void FitPreparationFrames()
        {
            Accent.GetComponent<Image>().preserveAspect = true;
            // 保护四角各 48 个源像素，绘制时等比缩小到 26，避免在圆弧中间伸展直边。
            BlackSeat.Plate.preserveAspect = WhiteSeat.Plate.preserveAspect = true;
        }

        /// <summary>首次绑定时修正底板和倒计时，保留原有锚点和呼吸动画。</summary>
        protected override void OnBindView()
        {
            FitPreparationFrames();
            RevGame.UI.ButtonFeedback.Attach(transform, "layout/confirm", "layout/cancel");
            BlackSeat.Player.supportRichText = false;
            WhiteSeat.Player.supportRichText = false;
            _cover = GetComponent<CanvasGroup>();
            _layout = transform.Find("layout");
        }

        /// <summary>首帧全幅遮挡。让框架先交付两席姓名和进度，再显示就位动画，权威倒计时不等动效。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            _cover.alpha = 1f;
            onDone?.Invoke();
            if (this != null && IsOpened)
            {
                FrontMotion.Open(_layout, this is DuelLoadingPanel ? "cover" : "duet", null);
            }
        }

        /// <summary>选角双席同退，加载页只在流程放行后单调揭开整层，不再叠加位移。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            if (this is DuelSelectPanel)
            {
                FrontMotion.Close(_layout, "duet", onDone);
                return;
            }
            if (!FrontMotion.Enabled)
            {
                onDone?.Invoke();
                return;
            }
            _fade = _cover.DOFade(0f, FrontMotion.Duration("cover", false)).SetEase(Ease.InOutSine)
                .SetUpdate(true).SetRecyclable(false).SetLink(gameObject).OnComplete(() => onDone?.Invoke());
        }

        // 仅本页注册的动画随面板关闭。
        protected override void OnClose()
        {
            FrontMotion.Reset(_layout);
            _fade?.Kill(false);
            _fade = null;
            BlackSeat.Stop();
            WhiteSeat.Stop();
        }

        // 将同一份快照里的席位锁定与加载进度落屏，准备与加载页共用此更新入口。
        protected override void OnRefreshView()
        {
            if (Data == null)
            {
                return;
            }
            int locks = Data.State?.locked ?? 0;
            BlackSeat.Paint(Data.BlackName, "1P · 黑方", (locks & 1) != 0, Data.State?.blackLoad ?? 0, Data.LocalSeat == 1);
            WhiteSeat.Paint(Data.WhiteName, "2P · 白方", (locks & 2) != 0, Data.State?.whiteLoad ?? 0, Data.LocalSeat == 2);
            PaintCenter();
        }

        // 中部倒计时或加载提示由具体面板显示。
        protected abstract void PaintCenter();

    }
}
