// ============================================================
// EndlessArena.BossFx.cs —— 把领主技能“画出来”（新手先读这段）
//
// 【职责】
// EndlessService 只负责算伤害，并把“放了什么技能”写进 BossCasts。
// 这个文件每帧读取新记录，然后做四件事：
//   1. 从对象池取六章同款的 BossSkillFxView 播放 Shader 特效；
//   2. 让棋盘格子亮起（预警是持续亮，命中是一闪再衰减）；
//   3. 播放六章同款的技能音效；
//   4. 给领主换上对应章节的 Boss 外观。
//
// 【棋盘特效怎么做的】
// 六章的棋格是 81 个独立对象，可以逐格做 Tween 动画；无尽棋盘为了省绘制是一整张面片。
// 所以这里把每格亮度放进一个 81 长度的数组传给 Shader，由 Shader 按格子编号取值，
// 只多一次数组上传，没有额外的绘制调用。
// ============================================================
using System.Collections.Generic;
using RevGame.Battle;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式场地中的首领特效相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessArena
    {
        /// <summary>Boss 美术配置的资源根目录，和六章 BoardView 用同一份配置。</summary>
        private const string BossArtRoot = "Config/Boss";
        /// <summary>同时存在的特效组上限。只限制表现，超出时少画一组，伤害不受影响。</summary>
        private const int MaxFxGroups = 6;
        /// <summary>命中后格子亮度每秒衰减多少：3 表示约 0.33 秒灭掉。</summary>
        private const float CellFxDecay = 3f;
        /// <summary>预警期间格子保持的亮度，比命中闪光暗，避免遮挡棋子。</summary>
        private const float CellWarnLevel = .55f;

        /// <summary>无尽棋盘每格 1 个世界单位。</summary>
        private const float FxCellSize = 1f;
        /// <summary>
        /// 特效的棋盘原点，也就是第 0 格的左下角。
        /// 特效用 原点 + (格号 + 0.5) * 格宽 算格子中心；无尽棋盘第 N 格的中心就在坐标 N，
        /// 棋盘左下角是 -0.5。这里写 0 的话，所有特效都会往右上偏半格，落在格线交点上。
        /// </summary>
        private const float FxBoardOrigin = -.5f;
        /// <summary>缓存着色器属性 _CellFx 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int CellFxId = Shader.PropertyToID("_CellFx");
        /// <summary>缓存着色器属性 _SkillTint 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int SkillTintId = Shader.PropertyToID("_SkillTint");
        /// <summary>缓存着色器属性 _Shock 的数字标识，提交材质参数时直接复用。</summary>
        private static readonly int ShockId = Shader.PropertyToID("_Shock");

        /// <summary>每格当前亮度，下标 = y * 9 + x。预分配，运行中不产生垃圾。</summary>
        private readonly float[] _cellFx = new float[81];
        /// <summary>当前正在播放的特效，退出时要全部收回。</summary>
        private readonly HashSet<BossSkillFxView> _bossFx = new HashSet<BossSkillFxView>();
        /// <summary>本局用过的技能音效别名，退出时统一卸载，防止音效一直占内存。</summary>
        private readonly HashSet<string> _skillSounds = new HashSet<string>();
        /// <summary>已经处理到第几条技能记录。</summary>
        private int _castSerial;
        /// <summary>棋盘冲击波：xy 是圆心格，z 是开始时刻（战斗秒），w 是强度。</summary>
        private Vector4 _shock = new Vector4(0, 0, -100, 0);
        /// <summary>当前技能的主色，传给棋盘 Shader。</summary>
        private Color _skillTint = Color.white;
        /// <summary>全部格子都熄灭后就不再上传数组，省一点开销。</summary>
        private bool _cellFxDirty;
        /// <summary>BGM 轮播器，进入无尽创建，退出释放。</summary>
        private EndlessMusicPlaylist _music;
        /// <summary>已加载的 Boss 美术配置。</summary>
        private BossChapterArtConfig _bossArt;
        /// <summary>当前美术对应第几章；0 表示没有加载任何 Boss 美术。</summary>
        private int _bossArtChapter;
        /// <summary>当前完成交割的原配置租约，不能根据同名路径归还。</summary>
        private RevResLease _bossConfig;
        /// <summary>请求中的章节，阻止同帧重复发起。</summary>
        private int _loadingBossChapter;
        /// <summary>记录需要退避的章节，换章立即允许请求。</summary>
        private int _failedBossChapter;
        /// <summary>同一次出场最多尝试三次。</summary>
        private int _bossArtAttempts;
        /// <summary>下次可重试时间，以未缩放秒计。</summary>
        private double _bossRetryAt;
        /// <summary>Boss 图集的使用凭证：拿着它图集才不会被卸载，退出时归还。</summary>
        private GameSpriteAtlasService.ScopedAtlasLease _bossAtlas;
        /// <summary>加载版本号。换章或退出时递增，迟到的异步结果发现版本不对就自己作废。</summary>
        private int _bossArtVersion;

        /// <summary>每帧入口：播放新技能、衰减格子亮度、把棋盘参数写给 Shader。</summary>
        private void UpdateBossFx(EndlessService service, float deltaTime)
        {
            _music?.Tick(deltaTime);
            EndlessUnit boss = service.BossUnit();
            if (boss != null)
            {
                EnsureBossArt(boss.BossChapter);
            }
            ReadNewCasts(service);
            UpdateCellFx(service, boss, deltaTime);
        }

        /// <summary>
        /// 读取上一帧之后新增的技能记录。如果一帧里新增太多（环形缓冲被覆盖），
        /// 直接跳到还没被覆盖的最旧一条，只会少播几个特效。
        /// </summary>
        private void ReadNewCasts(EndlessService service)
        {
            int latest = service.BossCastSerial;
            int first = Mathf.Max(_castSerial + 1, latest - service.BossCasts.Length + 1);
            for (int serial = first; serial <= latest; serial++)
            {
                EndlessBossCast cast = service.BossCasts[serial % service.BossCasts.Length];
                if (cast.serial == serial)
                {
                    PlayCast(cast, service.Run);
                }
            }
            _castSerial = latest;
        }

        /// <summary>播放一条技能记录，棋盘预警、命中和音效照常提交，镜头震动取决于本局偏好。</summary>
        private void PlayCast(EndlessBossCast cast, EndlessRun run)
        {
            BossSkillInfo info = cast.info;
            _skillTint = BossSkillFxView.SkillTint(info.Kind, false);
            if (_pieces.TryGetValue(info.BossId, out PieceView bossView))
            {
                if (cast.telegraph)
                {
                    bossView.PlayBossCharge(info.Kind, info.Windup);
                }
                else
                {
                    bossView.PlayAttackPulse();
                }
            }
            SpawnSkillFx(info, cast.telegraph);
            if (!cast.telegraph)
            {
                PlaySkillSound(info.Kind);
                // 命中格立刻最亮，然后在 UpdateCellFx 里衰减，形成棋盘被震亮的效果。
                var coverage = Revolution.RevServices.GetRequired<EndlessService>().Board.SkillCoverage;
                for (int y = 0; y < 9; y++)
                {
                    for (int x = 0; x < 9; x++)
                    {
                        if (coverage.Covers(info, new BoardPos(x, y)))
                        {
                            _cellFx[y * 9 + x] = RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash) ? 1f : .3f;
                        }
                    }
                }
                _cellFxDirty = true;
                _shock = new Vector4(info.A.X, info.A.Y, run.seconds, !RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash) ? 0f : cast.exclusive ? 1f : .6f);
                if (run.shake)
                {
                    _shakeBoost = cast.exclusive ? .14f : .06f;
                }
            }
        }

        /// <summary>从对象池取特效播放。异步回来时再核对一次版本，已退出无尽就直接还回去。</summary>
        private void SpawnSkillFx(BossSkillInfo info, bool telegraph)
        {
            if (_bossFx.Count >= MaxFxGroups)
            {
                return;
            }
            int version = _generation;
            GamePoolRequests.GetAsync<BossSkillFxView>(fx =>
            {
                if (fx == null)
                {
                    return;
                }
                if (!_active || version != _generation)
                {
                    RevPool.Return(fx, 0);
                    return;
                }
                _bossFx.Add(fx);
                fx.Play(info, telegraph, OnSkillFxFinished, FxCellSize, FxBoardOrigin);
            }, transform);
        }

        /// <summary>特效完整播完后回池。</summary>
        private void OnSkillFxFinished(BossSkillFxView fx)
        {
            if (_bossFx.Remove(fx))
            {
                RevPool.Return(fx, 0);
            }
        }

        /// <summary>播放六章同款技能音效。音效按需注册，第一次用时才异步加载，退出时统一卸载。</summary>
        private void PlaySkillSound(BossSkillKind kind)
        {
            string alias = GameAudio.GetBossSkillSoundName(kind);
            if (!RevSound.IsRegistered(alias))
            {
                RevSound.Register(alias, GameAudio.GetBossSkillSoundPath(kind));
            }
            _skillSounds.Add(alias);
            RevSound.Play(alias, volume: .7f);
        }

        /// <summary>计算每格亮度：预警中的格子不低于预警亮度，其余格子按时间衰减。</summary>
        private void UpdateCellFx(EndlessService service, EndlessUnit boss, float deltaTime)
        {
            bool warning = boss != null && boss.WarningAt > 0;
            if (!_cellFxDirty && !warning)
            {
                return;
            }
            bool any = false;
            for (int y = 0; y < 9; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    int index = y * 9 + x;
                    float value = Mathf.Max(0, _cellFx[index] - deltaTime * CellFxDecay);
                    if (warning && service.IsWarned(boss, x, y))
                    {
                        value = Mathf.Max(value, CellWarnLevel);
                    }
                    _cellFx[index] = value;
                    any |= value > 0;
                }
            }
            _cellFxDirty = any;
            _gridProperties.SetFloatArray(CellFxId, _cellFx);
            _gridProperties.SetColor(SkillTintId, _skillTint);
        }

        /// <summary>
        /// 按章节加载 Boss 外观。流程和六章 BoardView 一致：先拿图集凭证，再读配置，
        /// 每一步异步回来都核对版本号，防止退出或换章后把旧结果绑到新棋子上。
        /// </summary>
        private void EnsureBossArt(int chapter)
        {
            if (chapter <= 0 || chapter == _bossArtChapter || chapter == _loadingBossChapter)
            {
                return;
            }
            if (_failedBossChapter == chapter && (_bossArtAttempts >= 3 || Time.realtimeSinceStartupAsDouble < _bossRetryAt))
            {
                return;
            }
            int attempt = _failedBossChapter == chapter ? _bossArtAttempts + 1 : 1;
            ReleaseBossArt();
            _bossArtAttempts = attempt;
            _loadingBossChapter = chapter;
            LoadBossArtAsync(chapter, _bossArtVersion).Forget();
        }

        /// <summary>先持有两份本地租约，校验通过再一起转移。退出、超时或换章只清理本次未提交的资源。</summary>
        private async RevTask LoadBossArtAsync(int chapter, int version)
        {
            GameSpriteAtlasService.ScopedAtlasLease atlas = null;
            RevResLease config = null;
            try
            {
                atlas = RevServices.GetRequired<GameSpriteAtlasService>().AcquireScopedAtlas(BossChapterArtConfig.AtlasName(chapter));
                await atlas.WaitReadyAsync();
                if (!_active || version != _bossArtVersion)
                {
                    return;
                }
                config = RevResManager.LoadOwnedAsync(BossArtRoot, BossChapterArtConfig.ResourceName(chapter),
                    typeof(BossChapterArtConfig), nameof(EndlessArena), group: RevResGroup.Scene);
#if UNITY_EDITOR
                // 隔离验收在已经借到配置和图集后中断一次，覆盖 finally 的两份归还。
                if (_failArtOnce)
                {
                    _failArtOnce = false;
                    throw new System.InvalidOperationException("隔离演练：首轮配置交付中断");
                }
#endif

                double deadline = Time.realtimeSinceStartupAsDouble + 30;
                while (config.Handle.IsLoading && _active && version == _bossArtVersion)
                {
                    if (Time.realtimeSinceStartupAsDouble >= deadline)
                    {
                        throw new System.TimeoutException("领主配置超时");
                    }
                    await RevTask.Yield();
                }
                if (!_active || version != _bossArtVersion)
                {
                    return;
                }
                var art = config.Handle.Content as BossChapterArtConfig;
                if (!config.Handle.IsLoaded || art == null || art.Chapter != chapter)
                {
                    throw new System.InvalidOperationException("领主配置无效：" + config.Handle.ErrorReason);
                }
                _bossArt = art;
                _bossArtChapter = chapter;
                _bossConfig = config;
                _bossAtlas = atlas;
                atlas = null;
                config = null;
            }
            catch (System.Exception error)
            {
                if (_active && version == _bossArtVersion)
                {
                    _failedBossChapter = chapter;
                    _bossRetryAt = Time.realtimeSinceStartupAsDouble + _bossArtAttempts;
                    if (_bossArtAttempts >= 3)
                    {
                        RevLog.Exception(error, "领主外观重试耗尽：" + chapter, "RevGame");
                    }
                    else
                    {
                        RevLog.Warn("领主外观稍后重试：" + error.Message, "RevGame");
                    }
                }
            }
            finally
            {
                if (version == _bossArtVersion)
                {
                    _loadingBossChapter = 0;
                }
                config?.Dispose();
                atlas?.Dispose();
            }
        }

        /// <summary>把 Boss 美术应用到棋子上。每帧调用但只在真正变化时生效（由 _bossArtBound 判断）。</summary>
        private void BindBossArt(EndlessService service, EndlessUnit boss)
        {
            if (boss == null && (_bossArt != null || _loadingBossChapter != 0 || _failedBossChapter != 0))
            {
                // Boss尸体完成六章溶解后才归还帧，保留完整死亡表现。
                if (_dissolving.Count == 0)
                {
                    ReleaseBossArt();
                }
                return;
            }
            if (boss == null || _bossArt == null || _bossArt.Chapter != boss.BossChapter || _bossArtBound == boss.Piece.Id)
            {
                return;
            }
            if (_pieces.TryGetValue(boss.Piece.Id, out PieceView view))
            {
                view.BindBossArt(_bossArt);
                view.SetBodySize(boss.Piece.Size, true, false);
                _bossArtBound = boss.Piece.Id;
            }
        }

#if UNITY_EDITOR
        /// <summary>只在无尽隔离局由显式命令置位，回池时清空。</summary>
        private bool _failArtOnce;

        /// <summary>仅在本局尚无首领资源时接受请求，避免撤销玩家已有外观。</summary>
        internal bool ArmBossFailure()
        {
            if (!_active || _loadingBossChapter != 0 || _bossArtChapter != 0 || _failedBossChapter != 0)
            {
                return false;
            }
            _failArtOnce = true;
            return true;
        }

        /// <summary>读取真实图集、配置和棋子绑定状态，不触发新请求。</summary>
        internal object BossLeaseState()
        {
            return new Dictionary<string, object>
            {
                ["attempts"] = _bossArtAttempts, ["loading"] = _loadingBossChapter,
                ["chapter"] = _bossArtChapter, ["bound"] = _bossArtBound >= 0 && _bossArt != null,
                ["atlas"] = _bossAtlas != null, ["config"] = _bossConfig != null
            };
        }
#endif

        /// <summary>先撤销旧代次，再归还首领配置和图集，禁止释放同名新句柄。</summary>
        private void ReleaseBossArt()
        {
            ++_bossArtVersion;
            _loadingBossChapter = 0;
            _failedBossChapter = 0;
            _bossArtAttempts = 0;
            _bossArt = null;
            _bossConfig?.Dispose();
            _bossConfig = null;
            _bossAtlas?.Dispose();
            _bossAtlas = null;
            _bossArtChapter = 0;
            _bossArtBound = -1;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>
        /// 测试用：报告轮播状态，以及内存里实际存在哪些曲目。
        /// 后者直接问 Unity 而不是相信自己的记录，这样“卸载”有没有真的生效一目了然。
        /// </summary>
        public object MusicSnapshot()
        {
            var loaded = new List<string>();
            foreach (EndlessMusic row in RevDataTableManager.Get<EndlessMusicTable>().All)
            {
                foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>())
                {
                    if (clip.name == row.Sound)
                    {
                        loaded.Add(clip.name);
                        break;
                    }
                }
            }
            return new Dictionary<string, object>
            {
                ["current"] = _music?.CurrentName ?? "", ["next"] = _music?.NextName ?? "", ["fading"] = _music?.FadingName ?? "",
                ["remaining"] = _music?.DebugRemaining ?? -1, ["loadedInMemory"] = loaded
            };
        }

        /// <summary>测试用：把当前曲目跳到结尾前若干秒。</summary>
        public void DebugSeekMusic(float remaining)
        {
            _music?.DebugSeek(remaining);
        }
#endif

        /// <summary>退出无尽时清理本文件管理的全部资源：特效、音效、音乐、Boss 美术。</summary>
        private void ReleaseBossFx()
        {
            _music?.Dispose();
            _music = null;
            foreach (BossSkillFxView fx in _bossFx)
            {
                RevPool.Return(fx, 0);
            }
            _bossFx.Clear();
            foreach (string alias in _skillSounds)
            {
                RevSound.Unload(alias);
            }
            _skillSounds.Clear();
#if UNITY_EDITOR
            _failArtOnce = false;
#endif
            ReleaseBossArt();
            System.Array.Clear(_cellFx, 0, _cellFx.Length);
            _castSerial = 0;
            _cellFxDirty = false;
            _shock = new Vector4(0, 0, -100, 0);
        }
    }
}
