using System;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>声音设置的值快照。服务一次提交音乐、音效和音乐静音，面板分别读取。</summary>
    public readonly struct AudioSettingsFrame : IEquatable<AudioSettingsFrame>
    {
        /// <summary>玩家设置的 BGM 音量，范围 0～1，静音时仍保留。</summary>
        public readonly float Volume;

        /// <summary>玩家是否暂时关闭 BGM 输出。</summary>
        public readonly bool Muted;

        /// <summary>落子和战斗音效的独立音量，范围 0～1。</summary>
        public readonly float SfxVolume;

        /// <summary>生成一份已经由设置业务校验的快照。</summary>
        public AudioSettingsFrame(float volume, bool muted, float sfxVolume)
        {
            Volume = volume;
            Muted = muted;
            SfxVolume = sfxVolume;
        }

        /// <summary>三项设置一致时不需要通知观察者或保存。</summary>
        public bool Equals(AudioSettingsFrame other)
        {
            return Volume == other.Volume && Muted == other.Muted && SfxVolume == other.SfxVolume;
        }
    }

    /// <summary>和 Bootstrap 同寿命的声音偏好，由 RevModel 提交、通知并合并保存。</summary>
    public sealed class GameAudioSettings : IDisposable
    {
        /// <summary>单曲原始基准音量。默认分类音量 60% 时，实际声音为历史 0.06 的 120%。</summary>
        public const float MusicBaseVolume = 0.12f;

        /// <summary>未设置时的分类音量。</summary>
        public const float DefaultVolume = 0.6f;

        /// <summary>旧存档没有音效字段时沿用原总线音量。</summary>
        public const float DefaultSfxVolume = 1f;

        /// <summary>已有玩家 BGM 键。恢复和保存使用原来的值类型。</summary>
        private const string ProductionKey = "RevGame.Settings.Bgm.v1";

        /// <summary>音量和静音偏好的唯一运行时写侧。</summary>
        private readonly RevModelStore<AudioSettingsFrame> _model;

        /// <summary>供设置面板按打开周期绑定的只读视图。</summary>
        public RevModelView<AudioSettingsFrame> Model => _model.View;

        /// <summary>当前玩家音量。静音和音量是独立偏好。</summary>
        public float Volume => _model.Read().Volume;

        /// <summary>当前静音状态。</summary>
        public bool Muted => _model.Read().Muted;

        /// <summary>读取当前游戏音效音量，音乐静音不影响此值。</summary>
        public float SfxVolume => _model.Read().SfxVolume;

        /// <summary>启动服务使用正式玩家存档，并立即将恢复值应用到声音系统。</summary>
        public GameAudioSettings() : this(ProductionKey, true)
        {
        }

        /// <summary>可注入独立键。纯存档验收传 false，避免改桌面音量或自动订阅应用事件。</summary>
        public GameAudioSettings(string key, bool applySound) : this(CreatePreferences(key, applySound), applySound)
        {
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>已隔离的 Play 会话使用独立内存快照。UI 和声音总线走真实路径，玩家存档不参与。</summary>
        public static GameAudioSettings CreateIsolated()
        {
            return new GameAudioSettings(RevModel.Create(new AudioSettingsFrame(DefaultVolume, false, DefaultSfxVolume), observerCapacity: 2), true);
        }
#endif

        /// <summary>绑定内部声音消费方。初始化失败时收回模型的所有观察和保存登记。</summary>
        private GameAudioSettings(RevModelStore<AudioSettingsFrame> model, bool applySound)
        {
            _model = model;
            if (!applySound)
            {
                return;
            }

            try
            {
                ApplySound();
                // 声音消费方和模型同寿命。模型释放时收回这条登记。
                Model.Subscribe(ApplySound);
            }
            catch
            {
                _model.Dispose();
                throw;
            }
        }

        /// <summary>装配已有键的读写适配器，供正式或独立键模型使用。</summary>
        private static RevModelStore<AudioSettingsFrame> CreatePreferences(string key, bool applySound)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("声音设置键不能为空", nameof(key));
            }

            // 保留原音乐键及静音键，新增独立音效键。模型在检查点一次保存整个快照。
            string muteKey = key + ".Muted";
            string sfxKey = key + ".Sfx";
            return RevModel.CreatePersistent(
                () => ReadPreferences(key, muteKey, sfxKey),
                (in AudioSettingsFrame value) => WritePreferences(key, muteKey, sfxKey, in value),
                delaySeconds: 2f, flushOnPause: applySound, observerCapacity: applySound ? 2 : 0);
        }

        /// <summary>读取当前值供业务或自动化回执使用，不产生新的托管对象。</summary>
        public AudioSettingsFrame Snapshot()
        {
            return _model.Read();
        }

        /// <summary>音量越界时截断，非有限值明确拒绝。静音值与新音量在同一次提交中可读。</summary>
        public void SetVolume(float value)
        {
            AudioSettingsFrame current = _model.Read();
            _model.Set(new AudioSettingsFrame(ValidateVolume(value), current.Muted, current.SfxVolume));
        }

        /// <summary>设置游戏音效，保留音乐音量与音乐静音。非有限值拒绝，越界时截断。</summary>
        public void SetSfxVolume(float value)
        {
            AudioSettingsFrame current = _model.Read();
            _model.Set(new AudioSettingsFrame(current.Volume, current.Muted, ValidateVolume(value)));
        }

        /// <summary>切换静音并保留滑杆偏好。重复状态由框架跳过。</summary>
        public void SetMuted(bool value)
        {
            AudioSettingsFrame current = _model.Read();
            _model.Set(new AudioSettingsFrame(current.Volume, value, current.SfxVolume));
        }

        /// <summary>原子恢复两路默认音量和音乐非静音，观察方只收到一轮变更。</summary>
        public void RestoreDefault()
        {
            _model.Set(new AudioSettingsFrame(DefaultVolume, false, DefaultSfxVolume));
        }

        /// <summary>设置面板显式关闭时提交脏状态。失败保留待保存值。</summary>
        public void Save()
        {
            _model.Flush();
        }

        /// <summary>共用音量写入校验，非有限值不能进入模型或声音总线。</summary>
        private static float ValidateVolume(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            return Mathf.Clamp01(value);
        }

        /// <summary>读回音乐、静音和音效。旧档或损坏的音量字段使用该路默认值。</summary>
        private static AudioSettingsFrame ReadPreferences(string key, string muteKey, string sfxKey)
        {
            return new AudioSettingsFrame(ReadVolume(key, DefaultVolume), PlayerPrefs.GetInt(muteKey, 0) != 0,
                ReadVolume(sfxKey, DefaultSfxVolume));
        }

        /// <summary>按单路读取音量。缺键和非有限值使用默认，越界时截断。</summary>
        private static float ReadVolume(string key, float defaultValue)
        {
            float saved = PlayerPrefs.GetFloat(key, defaultValue);
            return float.IsNaN(saved) || float.IsInfinity(saved) ? defaultValue : Mathf.Clamp01(saved);
        }

        /// <summary>依照已有键和值类型写入，保存失败由框架检查点保留脏状态。</summary>
        private static void WritePreferences(string key, string muteKey, string sfxKey, in AudioSettingsFrame value)
        {
            PlayerPrefs.SetFloat(key, value.Volume);
            PlayerPrefs.SetInt(muteKey, value.Muted ? 1 : 0);
            PlayerPrefs.SetFloat(sfxKey, value.SfxVolume);
            PlayerPrefs.Save();
        }

        /// <summary>初始化时和提交后分别更新音乐与游戏音效总线。</summary>
        private void ApplySound()
        {
            AudioSettingsFrame value = _model.Read();
            RevSound.SetVolume(RevSoundKind.Bgm, value.Muted ? 0f : value.Volume);
            RevSound.SetVolume(RevSoundKind.Sfx, value.SfxVolume);
        }

        /// <summary>跨域服务退出时由模型保存最终值，并取消应用事件与内部声音观察。</summary>
        public void Dispose()
        {
            _model.Dispose();
        }
    }
}
