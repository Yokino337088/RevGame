using System.Collections.Generic;
using DG.Tweening;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>决斗视图每局复用一份 HUD 数据，血量与命中数来自已经播放到的权威帧。</summary>
    public sealed class DuelHudData
    {
        // 帧号、血量、能量、连击和胜负使用同一份快照，避免画出不同逻辑帧的数据。
        internal DuelSnapshot Frame;
        // 本机座位决定按键名称及胜负提示。
        internal GoSide Seat;
        // 鸦鸦表情由角色当前姿态计算，值域为立绘差分表的 0 至 4。
        internal int BlackExpression, WhiteExpression;
        // 权威座位名，面板只有名称变化时才拼接文字。
        internal string BlackName, WhiteName;
        // 提示文字由视图根据已确认的连接、胜负和输入回执生成。
        internal string Banner, Feedback;
        // 只有可续局的服务端断线才展示重连按钮。
        internal bool CanReconnect;
    }

    /// <summary>决斗界面由 RevUI 管理，控件通过特性绑定，输入交给当前决斗视图合并。</summary>
    [RevUIPanel("UI/Panel/Pvp/DuelHud", RevUILayer.Normal, InBackStack = false, CacheMode = RevUICacheMode.DestroyOnClose)]
    public sealed partial class DuelHudPanel : RevUIPanel<DuelHudData>
    {
        // 两席共用专用图集中的待机、专注、微笑、受击、倒地差分，GameFlow 持有图集租约。
        [SerializeField] internal Sprite[] YayaPortraits;
        /// <summary>决斗画布共用的席位箭头，角色层沿用本面板持有的图集租约。</summary>
        [SerializeField] internal Sprite SeatFrame;
        /// <summary>白方的杏橙色头标，随当前 HUD 图集释放。</summary>
        [SerializeField] internal Sprite PeachSeat;
        /// <summary>输入提示为空时收起的奶白底板。</summary>
        private Image _feedbackPlate;
        /// <summary>黑方刚受伤时停留在真实血条之后的白色残影。</summary>
        [RevBind("BlackHealth/Loss")] private Image _firstLoss;
        /// <summary>白方血条的独立残影，互击时和黑方同时更新。</summary>
        [RevBind("WhiteHealth/Loss")] private Image _secondLoss;
        /// <summary>击倒字标占用原有结算等待期，不延迟状态提交。</summary>
        [RevBind("Knockout")] private Image _knockout;
        // 两侧仪表分别填充；美术层级由预制体定义。
        [RevBind("BlackHealth/Fill")] private Image _firstHealth;
        /// <summary>预制体中 WhiteHealth/Fill 对应的第二生命节点，由面板在绑定阶段取得。</summary>
        [RevBind("WhiteHealth/Fill")] private Image _secondHealth;
        /// <summary>预制体中 BlackEnergy/Fill 对应的首次能量节点，由面板在绑定阶段取得。</summary>
        [RevBind("BlackEnergy/Fill")] private Image _firstEnergy;
        /// <summary>预制体中 WhiteEnergy/Fill 对应的第二能量节点，由面板在绑定阶段取得。</summary>
        [RevBind("WhiteEnergy/Fill")] private Image _secondEnergy;
        // 血量整数及 HUD 的显示文本。
        [RevBind("BlackHp")] private Text _firstHp;
        /// <summary>预制体中 WhiteHp 的文字控件，用来显示第二生命值。</summary>
        [RevBind("WhiteHp")] private Text _secondHp;
        /// <summary>预制体中 BlackName 的文字控件，用来显示首次名称。</summary>
        [RevBind("BlackName")] internal Text FirstName;
        /// <summary>预制体中 WhiteName 的文字控件，用来显示第二名称。</summary>
        [RevBind("WhiteName")] internal Text SecondName;
        /// <summary>预制体中 BlackCombo 的文字控件，用来显示首次连击。</summary>
        [RevBind("BlackCombo/Count")] private Text _firstCombo;
        /// <summary>预制体中 WhiteCombo 的文字控件，用来显示第二连击。</summary>
        [RevBind("WhiteCombo/Count")] private Text _secondCombo;
        /// <summary>预制体中 Clock 的文字控件，用来显示计时。</summary>
        [RevBind("Clock")] internal Text Clock;
        /// <summary>预制体中 Banner 的文字控件，用来显示横幅。</summary>
        [RevBind("Banner")] private Text _banner;
        /// <summary>预制体中 InputFeedback 的文字控件，用来显示输入反馈。</summary>
        [RevBind("InputFeedback")] internal Text InputFeedback;
        // 两席头像使用固定朝向，战斗按当前表情替换 Sprite。
        [RevBind("BlackPortrait/Face")] internal Image FirstPortrait;
        /// <summary>预制体中 WhitePortrait 对应的第二立绘节点，由面板在绑定阶段取得。</summary>
        [RevBind("WhitePortrait/Face")] internal Image SecondPortrait;
        // 桌面显示键位说明，移动端隐藏。
        [RevBind("KeyboardGuide")] internal GameObject KeyboardGuide;
        // UI 测试复用实际控件发送指针，玩家回调由特性注册。
        [RevBind("MoveStick")] internal DuelMoveStick MoveStick;
        /// <summary>预制体中 Jump 对应的跳转按钮，面板绑定时装配。</summary>
        [RevBind("Jump")] internal DuelPressButton Jump;
        /// <summary>预制体中 Jab 对应的戳刺按钮，面板绑定时装配。</summary>
        [RevBind("Jab")] internal DuelPressButton Jab;
        /// <summary>预制体中 Skill 对应的技能按钮，面板绑定时装配。</summary>
        [RevBind("Skill")] internal DuelPressButton Skill;
        /// <summary>预制体中 SkillTwo 对应的技能两按钮，面板绑定时装配。</summary>
        [RevBind("SkillTwo")] internal DuelPressButton SkillTwo;
        /// <summary>预制体中 Ultimate 对应的终极技按钮，面板绑定时装配。</summary>
        [RevBind("Ultimate")] internal DuelPressButton Ultimate;
        /// <summary>预制体中 Reconnect 对应的重连按钮，面板绑定时装配。</summary>
        [RevBind("Reconnect")] private Button _reconnect;
        // 结算是同一 HUD 中最上层的全屏页，胜负共用回大厅按钮。
        [RevBind("Result")] private CanvasGroup _result;
        /// <summary>绑定时从结算组移出的黑底，结算内容淡入时仍保持全屏不透明。</summary>
        [RevBind("Result/Backdrop")] private Image _resultBackdrop;
        /// <summary>预制体中 Result/Victory 对应的胜利节点，由面板在绑定阶段取得。</summary>
        [RevBind("Result/Victory")] private GameObject _victory;
        /// <summary>预制体中 Result/Defeat 对应的击败节点，由面板在绑定阶段取得。</summary>
        [RevBind("Result/Defeat")] private GameObject _defeat;
        /// <summary>预制体中 Result/Draw 对应的绘制节点，由面板在绑定阶段取得。</summary>
        [RevBind("Result/Draw")] private GameObject _draw;
        // 只接受当前场景的视图。关闭后脱离，防止迟到的输入落到旧局。
        private PvpDuelView _owner;
        // 仪表只看上一份已落屏数值，帧号变化不会重建相同的血条、能量和文字网格。
        private DuelSnapshot _painted;
        /// <summary>第一张有效快照只初始化仪表，不能将读档前的血量差当成新命中。</summary>
        private bool _hasPainted;
        /// <summary>黑方两条预热的动画，由本次 HUD 绑定创建并在关页释放。</summary>
        private SeatFeedback _black;
        /// <summary>白方残影和连击动画，单独维护以支持同帧互击。</summary>
        private SeatFeedback _white;
        /// <summary>仅在一方最后一次扣血归零时播放，退出和重连清理。</summary>
        private Tween _finish;
        /// <summary>对战界面读取的结果可见，由当前实例提供。</summary>
        internal bool ResultVisible => _result != null && _result.gameObject.activeSelf;
        // 首次确认名称或名称改变时更新对应标签。
        private (string black, string white) _names;

        /// <summary>将全屏黑底移到结算淡入组下方，再绑定回放按钮、横屏安全框和键盘图例。</summary>
        protected override void OnBindView()
        {
            _feedbackPlate = transform.Find("FeedbackPlate").GetComponent<Image>();
            Jump.Prepare(KeyboardGuide.transform.Find("SPACE"));
            Jab.Prepare(KeyboardGuide.transform.Find("J"));
            Skill.Prepare(KeyboardGuide.transform.Find("K"));
            SkillTwo.Prepare(KeyboardGuide.transform.Find("L"));
            Ultimate.Prepare(KeyboardGuide.transform.Find("I"));
            _black = new SeatFeedback(_firstHealth, _firstEnergy, _firstLoss, _firstCombo);
            _white = new SeatFeedback(_secondHealth, _secondEnergy, _secondLoss, _secondCombo);
            _finish = DOVirtual.Float(0, 1, .54f, PaintFinish).SetEase(Ease.Linear).SetUpdate(true).SetAutoKill(false).Pause();
            ButtonFeedback.Attach(transform, "Back", "Reconnect");
            GameMobileLayout.UseBlackBackdrop(_resultBackdrop);
            _resultBackdrop.gameObject.SetActive(false);
            _resultBackdrop.name = "ResultBackdrop";
            _resultBackdrop.rectTransform.SetParent(transform, false);
            _resultBackdrop.rectTransform.SetSiblingIndex(_result.transform.GetSiblingIndex());
            BindReplayActions();
            GameMobileLayout.EnableDuelHud((RectTransform)transform);
            KeyboardGuide.SetActive(!UnityEngine.Device.Application.isMobilePlatform);
        }

        /// <summary>场景和面板都加载完成后建立本局输入的唯一接收者。</summary>
        internal void Attach(PvpDuelView owner)
        {
            _owner = owner;
        }

        /// <summary>当前局切换输入采集时同步五个动作按钮的触点门禁。</summary>
        internal void SetTechniqueButtons(bool enabled)
        {
            Jump.SetTechniqueInput(enabled);
            Jab.SetTechniqueInput(enabled);
            Skill.SetTechniqueInput(enabled);
            SkillTwo.SetTechniqueInput(enabled);
            Ultimate.SetTechniqueInput(enabled);
        }

        /// <summary>硬中断时统一清理控件实际按住的指针。</summary>
        internal void ClearTechniqueButtons()
        {
            Jump.ClearTechniquePointers();
            Jab.ClearTechniquePointers();
            Skill.ClearTechniquePointers();
            SkillTwo.ClearTechniquePointers();
            Ultimate.ClearTechniquePointers();
        }

        /// <summary>只把视图交来的快照、表情及反馈落屏。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null)
            {
                return;
            }
            DuelSnapshot frame = Data.Frame;
            // 首屏、倒退和较大跨度的恢复只重新对准当前快照，不补播跨断点的连击与残影。
            bool reset = !_hasPainted || frame.Frame < _painted.Frame || frame.Frame - _painted.Frame > 4;
            if (reset)
            {
                ResetFeedback();
            }
            bool fresh = !reset && frame.Frame > _painted.Frame;
            // 一张画面可能跨过命中帧，最后一帧的瞬时 Hit 已清空。用已提交的扣血与连击变化保留反馈。
            if (reset || frame.FirstHealth != _painted.FirstHealth)
            {
                _black.PaintHealth(_firstHealth, _firstHp, frame.FirstHealth, fresh);
            }
            if (reset || frame.SecondHealth != _painted.SecondHealth)
            {
                _white.PaintHealth(_secondHealth, _secondHp, frame.SecondHealth, fresh);
            }
            if (reset || frame.FirstEnergy != _painted.FirstEnergy)
            {
                _black.PaintEnergy(frame.FirstEnergy, fresh);
            }
            if (reset || frame.SecondEnergy != _painted.SecondEnergy)
            {
                _white.PaintEnergy(frame.SecondEnergy, fresh);
            }
            if (reset || frame.FirstCombo != _painted.FirstCombo)
            {
                _black.PaintCombo(frame.FirstCombo, fresh && frame.FirstCombo > _painted.FirstCombo);
            }
            if (reset || frame.SecondCombo != _painted.SecondCombo)
            {
                _white.PaintCombo(frame.SecondCombo, fresh && frame.SecondCombo > _painted.SecondCombo);
            }
            PaintAbilities(frame, Data.Seat);
            if (fresh && _painted.Result == 0 && (frame.Result == 1 || frame.Result == 2) &&
                ((frame.FirstHealth == 0 && _painted.FirstHealth > 0) || (frame.SecondHealth == 0 && _painted.SecondHealth > 0)))
            {
                _knockout.gameObject.SetActive(true);
                PaintFinish(0);
                _finish.Restart();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                _knockoutCount++;
#endif
            }
            if (!_hasPainted || (DuelConfig.FrameLimit != 0 && frame.Frame != _painted.Frame))
            {
                Clock.text = DuelConfig.FrameLimit == 0 ? "∞" :
                    Mathf.CeilToInt(Mathf.Max(0, DuelConfig.FrameLimit - frame.Frame) * DuelConfig.FrameMs / 1000f).ToString("00");
            }
            _painted = frame;
            _hasPainted = true;
            var names = (Data.BlackName, Data.WhiteName);
            if (_names != names)
            {
                _names = names;
                FirstName.text = Data.BlackName + "  ·  鸦鸦";
                SecondName.text = "鸦鸦  ·  " + Data.WhiteName;
            }
            PaintPortrait(FirstPortrait, Data.BlackExpression);
            PaintPortrait(SecondPortrait, Data.WhiteExpression);
            _reconnect.gameObject.SetActive(Data.CanReconnect);
            if (_banner.text != Data.Banner)
            {
                _banner.text = Data.Banner;
            }
            if (InputFeedback.text != Data.Feedback)
            {
                InputFeedback.text = Data.Feedback;
                _feedbackPlate.enabled = !string.IsNullOrEmpty(Data.Feedback);
                if (_feedbackPlate.enabled)
                {
                    _feedbackPlate.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Clamp(InputFeedback.preferredWidth + 56, 200, 490));
                }
            }
        }

        /// <summary>终局演出后先用纯黑遮住擂台，再淡入对应结果。返回操作继续交给 GameFlow。</summary>
        internal void ShowResult(int result, GoSide seat)
        {
            if (ResultVisible)
            {
                return;
            }
            bool draw = result == 3;
            ResetFeedback();
            _draw.SetActive(draw);
            _victory.SetActive(!draw && result == (int)seat);
            _defeat.SetActive(!draw && result != (int)seat);
            for (int index = 0; index < transform.childCount; index++)
            {
                Transform child = transform.GetChild(index);
                if (child != _result.transform && child != _resultBackdrop.transform)
                {
                    child.gameObject.SetActive(false);
                }
            }
            _result.alpha = 0;
            _resultBackdrop.gameObject.SetActive(true);
            _result.gameObject.SetActive(true);
            // 先柔和显现立绘，再让右侧徽章落位。离场时按结算组停止整段动画。
            Transform visible = draw ? _draw.transform : _victory.activeSelf ? _victory.transform : _defeat.transform;
            var intro = DOTween.Sequence().SetTarget(_result).SetUpdate(true).SetLink(gameObject);
            intro.Append(_result.DOFade(1, .26f).SetEase(Ease.OutCubic));
            intro.Join(visible.Find("Art").DOScale(1, .46f).From(.93f).SetEase(Ease.OutCubic));
            intro.Insert(.04f, visible.Find("Panel").DOScale(1, .38f).From(.965f).SetEase(Ease.OutBack, 1.1f));
        }

        // 只有差分变化才替换图片，角色落屏帧率不会反复触发 HUD 的图形重建。
        private void PaintPortrait(Image image, int expression)
        {
            Sprite sprite = YayaPortraits[expression];
            if (image.sprite != sprite)
            {
                image.sprite = sprite;
            }
        }

        /// <summary>只刷新本端资源状态。对方带印且能量足够时，掠羽外圈亮起提示可以破印。</summary>
        private void PaintAbilities(DuelSnapshot frame, GoSide side)
        {
            bool black = side == GoSide.Black;
            int energy = black ? frame.FirstEnergy : frame.SecondEnergy;
            bool marked = (black ? frame.SecondMark : frame.FirstMark) > 0;
            Skill.SetEnergy(energy, DuelConfig.SkillCost, false);
            SkillTwo.SetEnergy(energy, DuelConfig.SkillTwoCost, marked);
            Ultimate.SetEnergy(energy, DuelConfig.UltimateCost, true);
        }

        /// <summary>键盘与真实触控共用按下反馈。只影响绘制层，不替代原生输入许可与缓冲。</summary>
        internal void PulseAction(int action)
        {
            DuelPressButton button = action switch
            {
                0 => Jump,
                1 => Jab,
                2 => Skill,
                3 => Ultimate,
                4 => SkillTwo,
                _ => null
            };
            button?.Pulse();
        }

        /// <summary>在既有结算间隔的后半段显示 KO。前段留给倒地，最后轻微隐去以交接结算。</summary>
        private void PaintFinish(float t)
        {
            float land = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.49f, .66f, t));
            _knockout.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.34f, 1, land);
            _knockout.canvasRenderer.SetAlpha(land * (1 - Mathf.InverseLerp(.92f, 1, t)));
        }

        /// <summary>重连或回退后强制按首屏规则读取下一张快照，短跨度重连也不触发补播。</summary>
        internal void ResetPlaybackFeedback()
        {
            _hasPainted = false;
        }

        /// <summary>断点只清本地补间。首帧继续从快照读真实血量和连击。</summary>
        private void ResetFeedback()
        {
            _black.Reset(_firstHealth.fillAmount);
            _white.Reset(_secondHealth.fillAmount);
            _finish.Pause();
            _knockout.gameObject.SetActive(false);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>本局实际触发的击倒次数，不含超时与平局。</summary>
        private int _knockoutCount;

        /// <summary>供现有决斗状态指令读取已绘制的反馈。两方计数汇总，互击各计一次。</summary>
        internal void AppendImpactEvidence(Dictionary<string, object> result)
        {
            result["hudHitCount"] = _black.Hits + _white.Hits;
            result["ghostCount"] = _black.Ghosts + _white.Ghosts;
            result["hudComboPeak"] = Mathf.Max(_black.Peak, _white.Peak);
            result["knockoutCount"] = _knockoutCount;
        }
#endif

        /// <summary>每席绑定一次血量残影和连击弹动。命中只重启预热的 DOTween，双席互不覆盖。</summary>
        private sealed class SeatFeedback
        {
            /// <summary>正常生命与连击数都落在固定范围内，绑定时预热数字字符串。</summary>
            private static readonly string[] Numbers = CreateNumbers();
            /// <summary>真血下方的延迟层，当前显示的缺口也是下一击的起点。</summary>
            private readonly Image _loss;
            /// <summary>连段内已经确认的有效命中次数。</summary>
            private readonly Text _count;
            /// <summary>包含数字、HIT 与羽片底板的整组画面。</summary>
            private readonly RectTransform _combo;
            /// <summary>血量缺口的跟随补间，按非缩放时间推进。</summary>
            private readonly Tween _drain;
            /// <summary>前景血条只负责视觉追随，不参与判定。</summary>
            private readonly Image _life;
            /// <summary>能量条与消耗判定分开，技能当帧就能使用。</summary>
            private readonly Image _energy;
            /// <summary>复用能量补间，每次变动从屏幕当前值接续。</summary>
            private readonly Tween _flow;
            /// <summary>本次能量变化的起点与目标比例。</summary>
            private float _fromEnergy, _toEnergy;
            /// <summary>命中瞬间可见的生命比例。</summary>
            private float _fromLife;
            /// <summary>下次连击从当前倍率再次弹起。</summary>
            private readonly Tween _pulse;
            /// <summary>本次残影开始位置，单位为血条长度的比例。</summary>
            private float _start;
            /// <summary>本次残影最终追到的生命比例。</summary>
            private float _target;
            /// <summary>上一次连击尚未结束时采样的画面倍率。</summary>
            private float _scale;
            /// <summary>本次弹动峰值，三踢收尾与第六击单独强调。</summary>
            private float _peakScale;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            /// <summary>本席经历的有效扣血次数，排除读档跳变。</summary>
            internal int Hits { get; private set; }
            /// <summary>命中时确实出现受损区间的次数。</summary>
            internal int Ghosts { get; private set; }
            /// <summary>本席在该场已绘制的最大连段数。</summary>
            internal int Peak { get; private set; }
#endif

            /// <summary>绑定预制体的画面，所有补间每局创建一次，关页统一释放。</summary>
            internal SeatFeedback(Image life, Image energy, Image loss, Text count)
            {
                _life = life;
                _energy = energy;
                _flow = DOVirtual.Float(0, 1, .14f, FlowEnergy).SetEase(Ease.OutQuad).SetUpdate(true).SetAutoKill(false).Pause();
                _loss = loss;
                _count = count;
                _combo = (RectTransform)count.transform.parent;
                _drain = DOVirtual.Float(0, 1, .24f, Drain).SetEase(Ease.Linear).SetUpdate(true).SetAutoKill(false).Pause();
                _pulse = DOVirtual.Float(0, 1, .19f, Bounce).SetEase(Ease.Linear).SetUpdate(true).SetAutoKill(false).Pause();
            }

            /// <summary>预先构造 0 到满血的数字。开发态免伤可能生成更长连段，显示时另行处理。</summary>
            private static string[] CreateNumbers()
            {
                var values = new string[DuelConfig.Health + 1];
                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = i.ToString();
                }
                return values;
            }

            /// <summary>读数当帧更新，前景用八十毫秒追上。旧残影尚未追平时，从屏幕已有位置连续收缩。</summary>
            internal void PaintHealth(Image health, Text value, int points, bool fresh)
            {
                _target = Mathf.Clamp01(points / (float)DuelConfig.Health);
                _start = Mathf.Max(health.fillAmount, _loss.fillAmount);
                bool damage = fresh && _target < health.fillAmount;
                _fromLife = health.fillAmount;
                if (!damage)
                {
                    SetWidth(health, _target);
                }
                value.text = Numbers[Mathf.Clamp(points, 0, DuelConfig.Health)];
                if (damage)
                {
                    SetWidth(_loss, _start);
                    _drain.Restart();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    Hits++;
                    if (_loss.fillAmount > _target && _loss.isActiveAndEnabled)
                    {
                        Ghosts++;
                    }
#endif
                }
                else
                {
                    _drain.Pause();
                    SetWidth(_loss, _target);
                }
            }

            /// <summary>保留前约六十毫秒的浅色缺口，再适度加速追平，始终不侵入真血范围。</summary>
            private void Drain(float t)
            {
                SetWidth(_life, Mathf.SmoothStep(_fromLife, _target, Mathf.Clamp01(t * 3)));
                SetWidth(_loss, Mathf.SmoothStep(_start, _target, Mathf.InverseLerp(.25f, 1, t)));
            }

            /// <summary>改变九宫格的宽度保留圆头。零值时隐藏，防止端帽残留。</summary>
            private static void SetWidth(Image bar, float amount)
            {
                bar.fillAmount = amount;
                bar.enabled = amount > 0;
                bar.rectTransform.anchorMax = new Vector2(amount, 1);
            }

            /// <summary>初次落屏和回放跳转立即对齐，连续回能从当前比例平滑衔接。</summary>
            internal void PaintEnergy(int points, bool fresh)
            {
                _fromEnergy = _energy.fillAmount;
                _toEnergy = Mathf.Clamp01(points / (float)DuelConfig.Energy);
                if (fresh)
                {
                    _flow.Restart();
                }
                else
                {
                    _flow.Pause();
                    SetWidth(_energy, _toEnergy);
                }
            }

            /// <summary>用已缓动的进度取样，持续回复时不回弹。</summary>
            private void FlowEnergy(float t)
            {
                SetWidth(_energy, Mathf.Lerp(_fromEnergy, _toEnergy, t));
            }

            /// <summary>只有权威连击达到两段才显示。断点恢复仅重建数值，避免无故弹动。</summary>
            internal void PaintCombo(int hits, bool hit)
            {
                _combo.gameObject.SetActive(hits >= 2);
                if (hits < 2)
                {
                    _pulse.Pause();
                    _combo.localScale = Vector3.one;
                    return;
                }
                _count.text = hits < Numbers.Length ? Numbers[hits] : hits.ToString();
                _count.color = new Color32(255, 200, 104, 255);
                if (hit)
                {
                    _scale = _combo.localScale.x;
                    _peakScale = hits == 3 || hits == 6 ? 1.24f : 1.13f;
                    _pulse.Restart();
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                Peak = Mathf.Max(Peak, hits);
#endif
            }

            /// <summary>快速弹出后平滑收尾，下一段可随时从当前倍率接管。</summary>
            private void Bounce(float t)
            {
                float scale = t < .24f ? Mathf.SmoothStep(_scale, _peakScale, t / .24f) :
                    Mathf.SmoothStep(_peakScale, 1, Mathf.InverseLerp(.24f, 1, t));
                _combo.localScale = Vector3.one * scale;
            }

            /// <summary>重连或结算时丢弃上一段未完成的反馈。</summary>
            internal void Reset(float health)
            {
                _drain.Pause();
                _pulse.Pause();
                _flow.Pause();
                SetWidth(_loss, health);
                _combo.localScale = Vector3.one;
            }

            /// <summary>面板为离场销毁模式，关页后彻底断开补间和视图。</summary>
            internal void Release()
            {
                _drain.Kill();
                _flow.Kill();
                _pulse.Kill();
            }
        }

        /// <summary>把请求槽翻译为当前回执名称。5、6 是派生请求，动作编号 7、8 单独由核心确认。</summary>
        internal static string ActionCaption(int action)
        {
            return action switch
            {
                1 => "普攻",
                2 => "鸦袭",
                3 => "鸦宴",
                4 => "掠羽",
                DuelCorePipe.SinkKickRequest => "沉踢",
                DuelCorePipe.RisingFeatherRequest => "挑羽",
                _ => "跳跃"
            };
        }

        // 跳跃转交本局视图，与键盘边沿合并。
        [RevButtonClick("Jump")]
        private void OnJump()
        {
            _owner?.QueueHudPress(DuelPhysicalButton.Jump);
        }

        // 普攻转交固定输入槽，二、三段由权威取消窗口决定。
        [RevButtonClick("Jab")]
        private void OnJab()
        {
            _owner?.QueueHudPress(DuelPhysicalButton.Jab);
        }

        // 技能一转交固定输入槽。
        [RevButtonClick("Skill")]
        private void OnSkill()
        {
            _owner?.QueueHudPress(DuelPhysicalButton.Raven);
        }

        // 技能二转交固定输入槽。
        [RevButtonClick("SkillTwo")]
        private void OnSkillTwo()
        {
            _owner?.QueueHudPress(DuelPhysicalButton.Sweep);
        }

        // 大招转交固定输入槽。
        [RevButtonClick("Ultimate")]
        private void OnUltimate()
        {
            _owner?.QueueHudPress(DuelPhysicalButton.Feast);
        }

        // 返回由 GameFlow 处理，并在过场遮住 HUD 后关闭面板。
        // 结算按钮同样走正常退房和场景切换。两处节点共用 Back，一个事件只调用一次。
        [RevButtonClick("Back")]
        private void OnBack()
        {
            _owner?.ReturnHome();
        }

        // 重连仍使用当前房间的服务入口。
        [RevButtonClick("Reconnect")]
        private void OnReconnect()
        {
            _owner?.ReconnectServer();
        }

        /// <summary>离场前清掉未发送的手势和文字动效，框架负责销毁面板和解绑按钮。</summary>
        protected override void OnClose()
        {
            _owner?.DetachHud(this);
            _owner = null;
            _black?.Release();
            _white?.Release();
            _finish?.Kill();
            _result.DOKill();
        }
    }
}
