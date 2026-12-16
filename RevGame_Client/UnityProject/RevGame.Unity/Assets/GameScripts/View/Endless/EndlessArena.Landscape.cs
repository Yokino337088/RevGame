using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Endless
{
    /// <summary>无尽三地的表现时间线。击杀数属于存档，以下进度和材质只属于本次借出的场地。</summary>
    public sealed partial class EndlessArena
    {
        /// <summary>麦田、荒野、浅海各自的原画和遮罩材质，随场地预制体一起就绪。</summary>
        [SerializeField] private Material[] landscapes;
        /// <summary>与三地次序一致的透明近景，分别是麦穗、热尘与浪花。</summary>
        [SerializeField] private Texture2D[] crossingArt;
        /// <summary>全屏前景的共享模板。演出只写自己借出的副本。</summary>
        [SerializeField] private Material crossingTemplate;

        /// <summary>无尽三地的背景动效倍率，不影响退场幕布、棋格和战斗时钟。</summary>
        private static readonly int LandStrengthId = RevShader.Id("_Strength");
        /// <summary>地貌改变时再读材质的原始强度，避免覆盖后续主题单独调校的数值。</summary>
        private Material _strengthMaterial;
        /// <summary>缓存当前地貌原始动效强度。</summary>
        private float _landStrength;
        /// <summary>同一套参数同时传给棋盘和前景，依次是来源、目标、覆盖进度、揭幕进度。</summary>
        private static readonly int PassageId = RevShader.Id("_Passage");
        /// <summary>之前暂停过的棋局时钟以外，画面在布阵和换景时也有自己的连续秒数。</summary>
        private float _landExtraTime;
        /// <summary>来自 HUD 的全屏节点，归还场地前解除材质与贴图。</summary>
        private RawImage _curtain;
        /// <summary>本次借用的转场材质，结束后解绑，回池释放。</summary>
        private RevShaderMaterial _crossing;
        /// <summary>同一场地复用执行器，回池时立即结束未完成的步骤。</summary>
        private RevSequenceRunner _landRunner;
        /// <summary>本轮的真实执行句柄。取消也会走正式的落定逻辑。</summary>
        private RevSequenceHandle _landHandle;
        /// <summary>跟踪棋局实例，避免把续档的累计击杀误认成新击破。</summary>
        private EndlessRun _landRun;
        /// <summary>已经接单的击杀总数。每十波刷出的领主只有结算奖励才增加该值。</summary>
        private int _landKills;
        /// <summary>本帧唯一的三地进度包，场地与棋盘在同一轮 Update 提交。</summary>
        private Vector4 _passage;
        /// <summary>诊断页显示的当前演出段名。</summary>
        private string _landStage;
        /// <summary>演出期间局内停步。画面仍由竞技场按非缩放时间推进。</summary>
        internal bool CrossingActive => _landHandle.IsValid;

        /// <summary>同一帧可能执行多次固定步，从领主奖励提交到下一次 Update 之间也应保护画面。</summary>
        internal bool LandscapePending(EndlessRun run)
        {
            return _active && (CrossingActive || (run != null && ReferenceEquals(run, _landRun) && run.bossKills > _landKills));
        }

        /// <summary>一次构建，三地共用。等领主退场，卷入前景，在全遮挡时交接，再让格子接住波尾。</summary>
        private static readonly RevSequenceDefinition LandPassage = RevSequence.Create("无尽领主换景", RevSequenceConcurrency.RejectPerSource)
            .Wait(.32f)
            .Tween("涌入全屏", .78f, (ctx, t) => ctx.SourceAs<EndlessArena>().SweepIn(t))
            .Do("浪峰交接", ctx => ctx.SourceAs<EndlessArena>().CommitLandscape())
            .WaitFrames(1)
            .Tween("退潮与逐格换色", 1.04f, (ctx, t) => ctx.SourceAs<EndlessArena>().RevealLandscape(t))
            .Finally(f => f.Do("交还战场", ctx => ctx.SourceAs<EndlessArena>().SettleLandscape()))
            .Build();

        /// <summary>挂接本次 HUD 并按真实击杀数恢复底图。首次进入和续档都不补播旧演出。</summary>
        internal void BindCurtain(RawImage curtain, EndlessRun run)
        {
            _curtain = curtain;
            if (_curtain != null && crossingTemplate != null)
            {
                _crossing = RevShader.OwnMaterial(crossingTemplate);
                _curtain.material = _crossing.Material;
                _landRunner = new RevSequenceRunner();
            }
            RestoreLandscape(run);
        }

        /// <summary>三次领主结算走完一轮。波数在领主未死时仍会增加，因此画面只认已结算数。</summary>
        private static int LandIndex(int kills)
        {
            return Mathf.Max(kills, 0) % 3;
        }

        /// <summary>跨局更换或读入存档时直接选择当前主题，清掉此前的演出时间差。</summary>
        private void RestoreLandscape(EndlessRun run)
        {
            _landRunner?.StopAll();
            _landRun = run;
            _landKills = run?.bossKills ?? 0;
            _landExtraTime = 0;
            _passage.y = LandIndex(_landKills);
            SettleLandscape();
        }

        /// <summary>一次视觉提交只读取一个战斗快照。回池重借、非连续恢复和结算都可以安全跳至最终画面。</summary>
        private void UpdateLandscape(EndlessRun run, float battleSeconds)
        {
            if (!ReferenceEquals(_landRun, run) || run.bossKills < _landKills)
            {
                RestoreLandscape(run);
            }
            bool playable = run.phase == EndlessPhase.Fighting || run.phase == EndlessPhase.Formation ||
                run.phase == EndlessPhase.Preparation;
            if (run.bossKills > _landKills && !CrossingActive)
            {
                _landKills = run.bossKills;
                int target = LandIndex(_landKills);
                _passage = new Vector4(_passage.y, target, 0, 0);
                if (playable && _landRunner != null && _curtain != null && crossingArt?.Length == 3 &&
                    crossingArt[target] != null && landscapes?.Length == 3 && landscapes[target] != null)
                {
                    _landStage = "defeat";
                    RevUI.Get<EndlessHudPanel>()?.CancelCardDrag();
                    _curtain.texture = crossingArt[target];
                    _curtain.transform.SetAsLastSibling();
                    _crossing.Material.SetVector(PassageId, _passage);
                    _curtain.gameObject.SetActive(true);
                    _landHandle = _landRunner.Play(LandPassage, this);
                }
                else
                {
                    SettleLandscape();
                }
            }
            float delta = Mathf.Min(Time.unscaledDeltaTime, .0667f);
#if UNITY_EDITOR
            if (_captureLand)
            {
                // 连拍按动作序列自身的时间取样，不改游戏全局倍率。
                delta = 1f / 30f;
            }
#endif
            if (CrossingActive)
            {
                // 后台暂停和退出不得让幕布盖住恢复选项，取消按已获得的奖励落到新地貌。
                if (!playable || RevServices.GetRequired<GameFlow>().IsGameplayBlocked)
                {
                    _landRunner.StopAll();
                }
                else
                {
                    _landRunner.Tick(delta);
                    _landExtraTime += delta;
                }
            }
            else if (run.phase == EndlessPhase.Formation || run.phase == EndlessPhase.Preparation)
            {
                _landExtraTime += delta;
            }

            float seconds = battleSeconds + _landExtraTime;
            _gridProperties.SetVector(PassageId, _passage);
            _gridProperties.SetFloat(BackgroundTimeId, seconds);
            var budget = RevGame.Services.GameDisplaySettings.Budget;
            bool motion = budget.Enabled(RevVisualMute.Background);
            _backgroundProperties.SetFloat(BackgroundTimeId, motion ? seconds : 0f);
            if (backgroundRenderer.sharedMaterial != _strengthMaterial)
            {
                _strengthMaterial = backgroundRenderer.sharedMaterial;
                _landStrength = _strengthMaterial != null ? _strengthMaterial.GetFloat(LandStrengthId) : 0f;
            }
            _backgroundProperties.SetFloat(LandStrengthId, motion ? _landStrength * budget.EffectBudget(55, 80, 100) / 100f : 0f);
            _backgroundProperties.SetVector(PassageId, _passage);
            if (CrossingActive)
            {
                _crossing.Material.SetVector(PassageId, _passage);
            }
#if UNITY_EDITOR
            CaptureLandFrame();
#endif
        }

        /// <summary>前景加速涌入后在满屏处减速，让风、热尘和浪花保留清晰的峰值轮廓。</summary>
        private void SweepIn(float progress)
        {
            _landStage = "surge";
            _passage.z = Mathf.SmoothStep(0, 1, progress);
        }

        /// <summary>只有覆盖层已经填满四角时才换材质。棋盘还保留上一个主题，等待退潮。</summary>
        private void CommitLandscape()
        {
            _landStage = "crest";
            _passage.z = 1;
            backgroundRenderer.sharedMaterial = landscapes[(int)_passage.y];
        }

        /// <summary>揭幕和格子着色共用进度。各格的到达时间由同一个着色器函数给出。</summary>
        private void RevealLandscape(float progress)
        {
            _landStage = "reveal";
            _passage.w = progress;
        }

        /// <summary>完成和取消都以新底图、新棋盘收尾，并撤销全屏输入拦截。</summary>
        private void SettleLandscape()
        {
            int target = (int)_passage.y;
            if (backgroundRenderer != null && landscapes?.Length == 3 && landscapes[target] != null)
            {
                backgroundRenderer.sharedMaterial = landscapes[target];
            }
            _landStage = "idle";
            _passage = new Vector4(target, target, 0, 1);
            if (_curtain != null)
            {
                _curtain.gameObject.SetActive(false);
                _curtain.texture = null;
            }
        }

        /// <summary>回池先结束序列，再断开 HUD 和运行时材质，避免重开时借到上一局的手势遮挡。</summary>
        private void ReleaseLandscape()
        {
            _landRunner?.StopAll();
            _strengthMaterial = null;
            _landRunner?.Dispose();
            _landRunner = null;
            _landHandle = default;
            _landRun = null;
            if (_curtain != null)
            {
                _curtain.gameObject.SetActive(false);
                _curtain.texture = null;
                _curtain.material = null;
                _curtain = null;
            }
            _crossing?.Dispose();
            _crossing = null;
            _backgroundProperties?.Clear();
            if (backgroundRenderer != null)
            {
                RevShader.ClearOverrides(backgroundRenderer);
            }
            if (gridRenderer != null)
            {
                RevShader.ClearOverrides(gridRenderer);
            }
#if UNITY_EDITOR
            _captureLand = false;
#endif
        }
    }
}
