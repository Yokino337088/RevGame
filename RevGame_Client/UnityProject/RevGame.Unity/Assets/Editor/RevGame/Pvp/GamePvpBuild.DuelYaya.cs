using System;
using System.Linq;
using RevGame.View;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    // 以同一套鸦鸦资源装配决斗的两席，场景直接持有切片、材质和音效引用。
    public static partial class GamePvpBuild
    {
        // 鸦鸦切片属于决斗内置图集，独立于大厅的鸦鸦图集。
        private const string YayaArt = ArcadeArt + "Yaya/";
        private const string YayaPrefix = "Yaya";
        // 按 DuelPoses 顺序映射到美术目录。Attack1/5/6 对应普攻一二三段。
        private static readonly string[] YayaPoseFolders =
        {
            "Idle", "Run", "Jump", "LowKick", "Raven", "Flock", "Down", "Talon", "Kick", "Spin", "Hit"
        };
        /// <summary>落指稿按动作顺序复用十六张原帧，中间插入出指、落令、震羽、卸力、回腕五张新绘原画。</summary>
        private static readonly string[] YayaFlockOrder =
        {
            "00", "01", "02", "03", "04", "05", "06", "07", "07a", "08", "08a", "09", "10",
            "Flick", "Drop", "Echo", "Release", "Return", "15", "16", "17"
        };
        // 按姿态记录原画数。鸦袭和掠羽在相邻原画之间另有一张 a 后缀过渡帧。
        private static readonly int[] YayaFrameCounts = { 12, 12, 4, 4, 12, YayaFlockOrder.Length, 1, 12, 4, 8, 12 };
        // 待机按百分之一秒记录累计结束点。站姿留足呼吸时间，眨眼快速闭合，笑容缓慢收回。
        private static readonly int[] YayaIdleEnds = { 30, 58, 85, 91, 98, 106, 148, 162, 180, 194, 212, 240 };
        // 04～07 是插在原来的四张图之间的过渡。保持原图名称和资源引用，02 仍是接触姿势。
        private static readonly int[] YayaHighKickFrameOrder = { 0, 4, 1, 5, 2, 6, 3, 7 };
        // 零基接触帧分别对齐伸指、落令、横扫和腿法的原生命中年龄。
        private static readonly int[] YayaContactKeys = { 0, 0, 0, 2, 8, DuelActionTiming.FlockContactIndex, 0, 10, 2, 4, 0 };
        // 按动作号保留普攻贴图，三个空槽由程序化羽刃和鸦群绘制。
        private static readonly string[] YayaCastArt = { "Toe", null, null, null, "Kick", "Spin" };
        /// <summary>从一号到六号动作各有一条独立的起手音，两席共用录音。</summary>
        private static readonly string[] YayaCastAudio = { "LowKick", "Raven", "Flock", "Talon", "SnapKick", "SpinKick" };
        /// <summary>前五槽兼容早期擂台，追加二段、旋踢与击倒重音。顺序与 DuelStrikeEffects.Hit 对齐。</summary>
        private static readonly string[] YayaImpactAudio =
        {
            "KickImpact", "FeatherImpact", "FlockImpact", "TalonImpact", "MarkBreak", "SnapImpact", "SpinImpact", "Finisher"
        };
        // 直接从用户差分图取样。顺序与两席 HUD 的表情索引对应。
        private static readonly int[] YayaPortraitExpressions = { 28, 23, 2, 19, 22 };
        // 两席特效共用一份场景材质，每帧只修改顶点颜色和位置。
        private const string YayaDuelShader = "Assets/GameShader/UI/YayaDuelFeather.shader";
        private const string YayaDuelMaterial = DuelMaterials + "/YayaFeatherGlow.mat";

        // 只加载和生成一次鸦鸦的动作，两席绑定同一组资产，各自保留播放状态。
        private static void BindDuelActorRoster(PvpDuelView view)
        {
            Sprite[][] sequences = DuelPoses.Select(LoadYayaDuelSequence).ToArray();
            AnimationClip[] clips = BuildDuelClips(sequences);
            ConfigureDuelActor(view.First, view.FirstAnimator, sequences, clips);
            ConfigureDuelActor(view.Second, view.SecondAnimator, sequences, clips);
        }

        // 鸦鸦的十二张跑步图以 24 帧每秒播放，左右两步合计半秒。
        // 待机以百分之一秒定位非等距关键帧。跳跃的四个姿势覆盖原生起落时段。
        // 鸦宴采用毫秒刻度保存非等距关键帧，受击每秒三十张，在 0.4 秒内回到抱臂姿态。
        private static int DuelClipFrameRate(string pose)
        {
            return pose switch { "Idle" => 100, "Run" => 24, "Jump" => 7, "Hit" => 30, "Attack3" => 1000, "Attack2" or "Attack4" => 100, _ => 15 };
        }

        // 读取一个鸦鸦姿态的有序切片，腿法末尾按需要补回起势图。
        private static Sprite[] LoadYayaDuelSequence(string pose)
        {
            int index = Array.IndexOf(DuelPoses, pose);
            string folder = YayaPoseFolders[index];
            if (pose == "Attack3")
            {
                return YayaFlockOrder.Select(key => LoadDuelSpriteAtPath($"{YayaArt}{folder}/Yaya_{folder}_{key}.png")).ToArray();
            }
            var order = Enumerable.Range(0, YayaFrameCounts[index]);
            if (pose == "Attack6")
            {
                order = YayaHighKickFrameOrder;
            }
            // 保留原画文件和 GUID，重建时把补间放回相邻原画之间。
            if (pose is "Attack2" or "Attack4")
            {
                var skill = new Sprite[2 * YayaFrameCounts[index] - 1];
                for (int i = 0; i < skill.Length; i++)
                {
                    string suffix = i % 2 == 0 ? "" : "a";
                    skill[i] = LoadDuelSpriteAtPath($"{YayaArt}{folder}/Yaya_{folder}_{i / 2:D2}{suffix}.png");
                }
                return skill;
            }
            Sprite[] frames = order
                .Select(frame => LoadDuelSpriteAtPath($"{YayaArt}{folder}/Yaya_{folder}_{frame:D2}.png")).ToArray();
            // 腿法在明确收腿后回到格斗架势，连段断开时不会长时间保持伸腿。
            return pose == "Attack1" || pose == "Attack5" || pose == "Attack6" ? frames.Append(frames[0]).ToArray() : frames;
        }

        // 两席头像与触控素材一起由 HUD 图集持有。
        private static Sprite LoadYayaDuelPortrait(int expression)
        {
            return LoadDuelSpriteAtPath($"{DuelHudArt}Portrait/Yaya_Portrait_{expression:D2}.png");
        }

        // 预先引用短音效。进入游戏时无需按路径临时查找资源。
        private static AudioClip LoadYayaDuelAudio(string name)
        {
            string path = $"{YayaArt}Audio/Yaya_{name}.wav";
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path) ??
                throw new InvalidOperationException("缺少鸦鸦决斗音效：" + name);
        }

        /// <summary>装配时一次性预载短音，保留双声道和采样点，命中帧无需解码或额外读取。</summary>
        private static void ConfigureSpellAudio()
        {
            foreach (string name in YayaCastAudio.Concat(YayaImpactAudio))
            {
                string path = $"{YayaArt}Audio/Yaya_{name}.wav";
                var importer = (AudioImporter)AssetImporter.GetAtPath(path);
                var settings = importer.defaultSampleSettings;
                if (settings.compressionFormat != AudioCompressionFormat.PCM || !settings.preloadAudioData ||
                    settings.loadType != AudioClipLoadType.DecompressOnLoad || importer.forceToMono)
                {
                    importer.forceToMono = false;
                    settings.compressionFormat = AudioCompressionFormat.PCM;
                    settings.loadType = AudioClipLoadType.DecompressOnLoad;
                    settings.preloadAudioData = true;
                    importer.defaultSampleSettings = settings;
                    importer.SaveAndReimport();
                }
            }
        }

        // 把鸦鸦的序列和音效写入场景，再让四个特效图层共享一份材质。
        private static void BindDuelYayaPresentation(PvpDuelView view)
        {
            view.Effects.YayaCastSequences = YayaCastArt.Select(name => LoadDuelEffectSequence(YayaPrefix, "Cast", name)).ToArray();
            view.Effects.YayaImpactSequences = ImpactArt.Select(name => LoadDuelEffectSequence(YayaPrefix, "Hit", name)).ToArray();
            ConfigureSpellAudio();
            view.Effects.YayaCastSounds = YayaCastAudio.Select(LoadYayaDuelAudio).ToArray();
            view.Effects.YayaImpactSounds = YayaImpactAudio.Select(LoadYayaDuelAudio).ToArray();
            Material material = GetDuelEffectMaterial(YayaDuelShader, YayaDuelMaterial);
            view.Effects.First.material = view.Effects.FirstImpact.material = material;
            view.Effects.Second.material = view.Effects.SecondImpact.material = material;
        }

        // 复用已保存的鸦鸦特效材质。首次创建时先确认当前编辑器支持 Shader。
        private static Material GetDuelEffectMaterial(string shaderPath, string materialPath)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (shader == null || !shader.isSupported)
            {
                throw new InvalidOperationException("当前编辑器无法使用决斗 Shader：" + shaderPath);
            }
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, materialPath);
            }
            return material;
        }
    }
}
