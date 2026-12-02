// 只在隔离测试中建立高生命输入，通过正常游戏循环采集十招和下一圈首招。
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Pieces;
using RevGame.Services;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>跟踪真实战场的预警、首次命中和音源。创建方负责在测试结束后走正式返回大厅流程。</summary>
    internal sealed class BossRotationPlayCheck : RevRuntimeOperation
    {
        /// <summary>隔离局的模拟时钟倍速，规格验证仍使用技能原数值。声音采样使用现实时间。</summary>
        private const float CheckTimeScale = 5f;

        /// <summary>等待自然释放和按需音频加载的现实秒数上限。</summary>
        private const double TimeoutSeconds = 65;

        /// <summary>本轮真实章回对应的服务。切出场景时立即结束采样。</summary>
        private readonly BattleService _battle;

        /// <summary>交割状态和屏幕身份用于识别离场，避免串入下一场。</summary>
        private readonly GameFlow _flow;

        /// <summary>本轮固定的章号，用于识别跨章切换。</summary>
        private readonly int _chapter;

        /// <summary>由固定布阵产生的主将，用于过滤事件及模拟一次正常狂暴血线。</summary>
        private readonly Piece _boss;

        /// <summary>策划表发布的十招顺序，用于和两种实际业务广播对照。</summary>
        private readonly IReadOnlyList<BossSkillKind> _rotation;

        /// <summary>依次观测到的实际预警技能名，最多保留十一项。</summary>
        private readonly List<string> _telegraphs = new List<string>(11);

        /// <summary>依次观测到的初段施法名称，多段技只计一次。</summary>
        private readonly List<string> _casts = new List<string>(11);

        /// <summary>实际播放过的资源名，依靠 AudioSource 状态确认，每个名称只计一次。</summary>
        private readonly HashSet<string> _played = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>进入测试之前的游戏时钟倍率，成功、失败或取消时归还。</summary>
        private readonly float _originalScale;

        /// <summary>操作必须在该非缩放时刻之前完成。</summary>
        private readonly double _deadline;

        /// <summary>最新技能首段对应的音频名。为空表示当前没有待验证的声音。</summary>
        private string _awaitingSound;

        /// <summary>下次允许扫描播放源的现实时间，避免在每个渲染帧扫描对象。</summary>
        private double _nextProbe;

        /// <summary>事件记录的首个顺序或缺声错误，由 Tick 返回给测试调用方。</summary>
        private string _error;

        /// <summary>保护重复 Dispose，确保事件和时钟只归还一次。</summary>
        private bool _disposed;

        /// <summary>准备期的棋盘和奖励已落屏，且正式开战入口已接受。</summary>
        private bool _started;

        /// <summary>测试布阵是否已降到狂暴血线，只在尚未达线时扣血。</summary>
        private bool _loweredHp;

        /// <summary>从实际施法事件确认的狂暴次数。</summary>
        private int _enrages;

        /// <summary>只接受空闲、隔离且已完成 Boss 出场的准备回合。失败时释放已登记的监听。</summary>
        internal BossRotationPlayCheck()
        {
            _flow = RevServices.GetRequired<GameFlow>();
            _battle = (BattleService)RevServices.GetRequired<IBattleService>();
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || _flow.Screen != GameScreen.Battle
                || _flow.IsGameplayBlocked || _battle.Phase != GamePhase.Prepare || !_battle.IsBossRound)
            {
                throw new InvalidOperationException("请先进入隔离 Play，等待目标 Boss 准备回合就绪");
            }

            _chapter = _battle.Chapter;
            _rotation = BossSkillCatalog.RotationFor(_chapter);
            if (!_battle.LoadBossSkillPreview(_chapter))
            {
                throw new InvalidOperationException(_battle.LastError);
            }

            // 先绑定事件，再等真实准备态显示完成。测试结束后由调用方销毁这次隔离战场。
            _boss = _battle.EnemyPieces[0];
            _originalScale = Time.timeScale;
            _deadline = Time.realtimeSinceStartupAsDouble + TimeoutSeconds;
            try
            {
                RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillTelegraph, ObserveTelegraph, owner: this);
                RevEvent.AddEventListener<BossSkillInfo>(Events.BossSkillCast, ObserveCast, owner: this);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>等待十一招和十一条实际音源，包含单独的血线狂暴。失败时返回已观测的结果。</summary>
        public override bool Tick()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!string.IsNullOrEmpty(_error))
            {
                return Complete(false, _error);
            }
            if (_flow.Screen != GameScreen.Battle || _battle.Chapter != _chapter)
            {
                return Complete(false, "技能循环完成前离开了本次战斗");
            }
            if (now >= _deadline)
            {
                return Complete(false, "等待循环施法或声音播放超时：" + _awaitingSound);
            }
            if (!_started)
            {
                return StartWhenReady();
            }
            if (_battle.Phase != GamePhase.Battle)
            {
                return Complete(false, "循环未完成，战斗已结算");
            }
            if (!_loweredHp && _casts.Count >= 2 && !_boss.BossInvulnerable)
            {
                // 仅设置隔离测试的血线条件。何时狂暴仍由 Boss 的待机状态决定。
                _boss.TakeDamage(_boss.Hp - Math.Max(1, (int)(_boss.MaxHp * Balance.BossEnrageHpRatio * .5f)));
                _loweredHp = _boss.HpRatio <= Balance.BossEnrageHpRatio;
            }

            if (_awaitingSound != null && now >= _nextProbe)
            {
                _nextProbe = now + .04;
                foreach (AudioSource source in UnityEngine.Object.FindObjectsOfType<AudioSource>())
                {
                    if (source.isPlaying && source.clip != null && source.clip.name == _awaitingSound)
                    {
                        _played.Add(_awaitingSound);
                        _awaitingSound = null;
                        break;
                    }
                }
            }

            // 狂暴单独触发，不占这十一项。成功必须看见真正的第二圈首招。
            return _casts.Count == _rotation.Count + 1 && _played.Count == _rotation.Count + 1 && _enrages == 1 &&
                Complete(true, "本章十招顺序、音效播放与下一圈首招均通过");
        }

        /// <summary>等新布阵、场景和准备增益都能交互后走正式开战，再切换隔离局的测试倍率。</summary>
        private bool StartWhenReady()
        {
            if (_battle.Phase != GamePhase.Prepare)
            {
                return Complete(false, "开战前已离开准备回合");
            }
            if (_flow.IsGameplayBlocked || (_battle.VictoryAssistEnabled && !_battle.PreparationGranted)
                || UnityEngine.Object.FindObjectOfType<BoardView>()?.AreBossViewsReady(_chapter) != true)
            {
                return false;
            }
            if (!_battle.StartBattle())
            {
                return Complete(false, _battle.LastError);
            }
            _started = true;
            Time.timeScale = CheckTimeScale;
            return false;
        }

        /// <summary>按已发布的列表检查每一次真实预警，狂暴与普通技能单列。</summary>
        private void ObserveTelegraph(BossSkillInfo info)
        {
            if (info.BossId != _boss.Id || info.Kind == BossSkillKind.Enrage || _telegraphs.Count > _rotation.Count)
            {
                return;
            }
            if (info.Kind != _rotation[_telegraphs.Count % _rotation.Count])
            {
                _error ??= "预警顺序不符：" + info.Kind;
            }
            _telegraphs.Add(info.Kind.ToString());
        }

        /// <summary>验证当前预警确实完成第一段施法，并等待其对应的 AudioClip 在游戏中播放。</summary>
        private void ObserveCast(BossSkillInfo info)
        {
            if (info.BossId != _boss.Id || info.Index != 0 || _casts.Count > _rotation.Count)
            {
                return;
            }
            if (_awaitingSound != null)
            {
                _error ??= "下一招开始前未观察到播放：" + _awaitingSound;
            }
            if (info.Kind == BossSkillKind.Enrage)
            {
                _enrages++;
                if (_enrages != 1)
                {
                    _error ??= "实战重复狂暴";
                }
            }
            else
            {
                if (_telegraphs.Count != _casts.Count + 1 || info.Kind != _rotation[_casts.Count % _rotation.Count])
                {
                    _error ??= "实际施法顺序不符：" + info.Kind;
                }
                _casts.Add(info.Kind.ToString());
            }
            string clip = GameAudio.GetBossSkillSoundName(info.Kind);
            _awaitingSound = _played.Contains(clip) ? null : clip;
            _nextProbe = 0;
        }

        /// <summary>把预警、命中和播放计数交还给 RevMCP 及 GM 的跨帧状态查询。</summary>
        private bool Complete(bool success, string message)
        {
            Success = success;
            Message = message;
            Result = new Dictionary<string, object>
            {
                ["chapter"] = _chapter,
                ["telegraphs"] = _telegraphs.ToArray(),
                ["casts"] = _casts.ToArray(),
                ["playedCount"] = _played.Count,
                ["castCount"] = _casts.Count,
                ["enrages"] = _enrages,
                ["simulatedSeconds"] = _battle.BattleElapsed
            };
            return true;
        }

        /// <summary>接到取消后，下次 Tick 立即结束，收尾统一交给 Dispose。</summary>
        public override void Cancel()
        {
            _error = "技能循环验收已取消";
            base.Cancel();
        }

        /// <summary>按次归还事件和时钟。若别的流程已接管倍率，保留它的实际设置。</summary>
        public override void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            RevEvent.RemoveAllByOwner(this);
            if (_started && Time.timeScale == CheckTimeScale)
            {
                Time.timeScale = _originalScale;
            }
        }
    }
}
#endif
