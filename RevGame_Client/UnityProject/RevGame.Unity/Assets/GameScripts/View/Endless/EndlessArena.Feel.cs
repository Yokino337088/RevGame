// ============================================================
// EndlessArena.Feel.cs —— 剑气、外围血条、组合技喊招、割草音效（新手先读这段）
//
// 【剑气】所有近战棋的剑气画在一张动态网格里（RevGame/Endless/SwordAura），正式场景一枚棋子一个方块，整场 1 次绘制。
//         方块大小直接取 EndlessService.AuraRadius —— 和伤害判定同一个数，画面上的圈就是真实切割范围。
//         切中敌人时服务写一条“剑气闪光”回执，这里把对应棋子的闪光强度拉满再在 0.25 秒内衰减。
// 【血条】外围杂兵没有 PieceView，另用一张动态网格（RevGame/Endless/HpBar）画头顶血条，只画受过伤的敌人。
//         盘内棋子沿用 PieceView 自带的六章血条，不重复画。
// 【组合技】服务写一条喊招回执（combo = 编号+1），这里弹出组合技名字飘字（颜色/字号来自 EndlessCombo 表，
//         持续时间/冲击倍率沿用 BattleText 表里该棋种攻击口号的配置），再加一下震屏和组合技音效。
// 【音效】Kenney 的 CC0 打击音效（见 文档/第三方素材授权）。同一种声音设最短间隔，
//         避免上百只怪同时挨打时变成噪音；间隔只影响听感，不影响伤害。
// ============================================================
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using RevGame.View;
using Revolution;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>本部分集中实现无尽模式场地中的手感相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class EndlessArena
    {
#if UNITY_EDITOR
        /// <summary>仅用于隔离场景的四组实际渲染器重绘，不改主相机、模型或表现开关。</summary>
        private sealed class RenderProbe : System.IDisposable
        {
            /// <summary>一组连续重复四次，降低短批次计时量化误差。</summary>
            private const int Copies = 4;
            /// <summary>预热后每组有效样本数。</summary>
            private const int Samples = 24;
            /// <summary>同一帧中的正式渲染器，保持共享材质和实例属性块。</summary>
            private readonly MeshRenderer[] _layers;
            /// <summary>诊断结果的稳定分组名称。</summary>
            private readonly string[] _names = { "aura", "shields", "horde", "bars", "combined" };
            /// <summary>每一组的独立时间样本。</summary>
            private readonly double[][] _times = new double[5][];
            /// <summary>原场景相机提供投影与尺寸。</summary>
            private readonly Camera _camera;
            /// <summary>自有离屏靶，退出时释放。</summary>
            private readonly RenderTexture _target;
            /// <summary>只在当前批次使用的绘制命令。</summary>
            private readonly UnityEngine.Rendering.CommandBuffer _commands;
            /// <summary>仅允许一个在途时间戳。</summary>
            private readonly RevGpuBatchTimer _timer;
            /// <summary>当前轮次，前四轮预热。</summary>
            private int _round = -4;
            /// <summary>轮转组号，避免单组连续跑完后才切下一组。</summary>
            private int _group;
            /// <summary>等待上次实际提交完成。</summary>
            private bool _pending;

            /// <summary>先核对所有图层都已交付，避免缺图时量到空批。</summary>
            internal RenderProbe(EndlessArena arena)
            {
                _camera = Camera.main;
                _layers = new[] { arena.auraRenderer, arena.shieldOrbitRenderer, arena.hordeRenderer, arena.hpBarRenderer };
                foreach (var layer in _layers)
                {
                    if (!layer.enabled || !layer.gameObject.activeInHierarchy || layer.sharedMaterial == null || layer.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) == 0)
                    {
                        throw new System.InvalidOperationException("图层尚未就绪 " + layer.name);
                    }
                }
                for (int i = 0; i < _times.Length; i++)
                {
                    _times[i] = new double[Samples];
                }
                _timer = RevGpuBatchTimer.Create();
                _target = new RenderTexture(_camera.pixelWidth, _camera.pixelHeight, 24, RenderTextureFormat.ARGB32);
                if (!_target.Create())
                {
                    Object.Destroy(_target);
                    throw new System.InvalidOperationException("无法创建独立采样目标");
                }
                _commands = new UnityEngine.Rendering.CommandBuffer { name = "无尽分层GPU采样" };
            }

            /// <summary>一次只读一个已完成批次。相机矩阵和清屏都在起始时间戳之前提交。</summary>
            internal bool Pump(Dictionary<string, object> result)
            {
                if (_pending)
                {
                    if (!_timer.Read(out double elapsed))
                    {
                        return false;
                    }
                    if (_round >= 0)
                    {
                        _times[_group][_round] = elapsed / Copies;
                    }
                    if (++_group == _times.Length)
                    {
                        _group = 0;
                        if (++_round == Samples)
                        {
                            for (int i = 0; i < _times.Length; i++)
                            {
                                System.Array.Sort(_times[i]);
                                result[_names[i]] = new Dictionary<string, object>
                                {
                                    ["samples"] = Samples, ["p50Ms"] = _times[i][11], ["p95Ms"] = _times[i][22]
                                };
                            }
                            // 计时结束后读回组合结果，拦截空目标。颜色覆盖不等于片元执行次数。
                            var old = RenderTexture.active;
                            var readback = new Texture2D(_target.width, _target.height, TextureFormat.RGBA32, false);
                            try
                            {
                                RenderTexture.active = _target;
                                readback.ReadPixels(new Rect(0, 0, _target.width, _target.height), 0, 0, false);
                                int pixels = 0;
                                foreach (var pixel in readback.GetPixels32())
                                {
                                    if (pixel.a != 0)
                                    {
                                        pixels++;
                                    }
                                }
                                result["coveredPixels"] = pixels;
                                // 留一张固定相位的组合图，供同工程对照。文件名不接收外部路径。
                                string folder = System.IO.Path.GetFullPath("../../../.codex/work");
                                System.IO.Directory.CreateDirectory(folder);
                                string file = System.IO.Path.Combine(folder, "gpu-layers-" + System.Guid.NewGuid().ToString("N") + ".png");
                                System.IO.File.WriteAllBytes(file, readback.EncodeToPNG());
                                result["image"] = file;
                                if (pixels == 0)
                                {
                                    throw new System.InvalidOperationException("组合批次没有实际颜色覆盖");
                                }
                            }
                            finally
                            {
                                RenderTexture.active = old;
                                Object.Destroy(readback);
                            }
                            return true;
                        }
                    }
                }
                _commands.Clear();
                _commands.SetRenderTarget(_target);
                _commands.SetViewport(new Rect(0, 0, _target.width, _target.height));
                _commands.ClearRenderTarget(true, true, Color.clear);
                _commands.SetViewProjectionMatrices(_camera.worldToCameraMatrix, GL.GetGPUProjectionMatrix(_camera.projectionMatrix, true));
                // 在同一批次的命令里锁定材质时间，离屏结束后恢复当前引擎值。
                _commands.SetGlobalVector("_Time", new Vector4(.0625f, 1.25f, 2.5f, 3.75f));
                _timer.Submit(_target, _commands, Draw);
                _pending = true;
                return false;
            }

            /// <summary>分层或组合提交，只测实际网格的第一个绘制通道。</summary>
            private void Draw()
            {
                for (int copy = 0; copy < Copies; copy++)
                {
                    for (int i = 0; i < _layers.Length; i++)
                    {
                        if (_group == i || _group == _layers.Length)
                        {
                            _commands.DrawRenderer(_layers[i], _layers[i].sharedMaterial, 0, 0);
                        }
                    }
                }
                _commands.SetGlobalVector("_Time", Shader.GetGlobalVector("_Time"));
            }

            /// <summary>正常完成、取消、离场和异常共用同一释放顺序。</summary>
            public void Dispose()
            {
                _timer.Dispose();
                _commands.Release();
                _target.Release();
                Object.Destroy(_target);
            }
        }

        /// <summary>当前隔离局的计时器，离场显式释放。</summary>
        private RenderProbe _renderProbe;
        /// <summary>只有隔离对照临时保存原始四角几何，正式场景始终保留原路径。</summary>
        private EndlessEffectBatch _originalAura;

        /// <summary>切换外切几何对照。重写本帧批次，避免切换时出现空帧。</summary>
        public string CompareAuraGeometry(EndlessService service, bool circle)
        {
            if (!service.Isolated || _renderProbe != null || _auraBatch == null || !_active)
            {
                throw new System.InvalidOperationException("仅允许在隔离局的采样间隙切换几何");
            }
            if (circle && _originalAura == null)
            {
                var trial = BindEffectBatch(auraRenderer, AuraCapacity, "剑气外切对照", circle: true);
                _originalAura = _auraBatch;
                _auraBatch = trial;
            }
            else if (!circle)
            {
                RestoreAuraGeometry();
            }
            UpdateAuras(service);
            return _originalAura == null ? "quad" : "polygon";
        }

        /// <summary>原网格跟随场地复用，对照网格仅保留到本次退出。</summary>
        private void RestoreAuraGeometry()
        {
            if (_originalAura != null)
            {
                auraRenderer.GetComponent<MeshFilter>().sharedMesh = _originalAura.Mesh;
                Destroy(_auraBatch.Mesh);
                _auraBatch = _originalAura;
                _originalAura = null;
            }
        }
        /// <summary>最近一次采样的结果与有效性。</summary>
        public Dictionary<string, object> ProbeResult { get; private set; }

        /// <summary>隔离场地就绪后由 GM 启动，连续轮转四个图层及组合批次。</summary>
        public object StartRenderProbe(EndlessService service)
        {
            if (!service.Isolated || _renderProbe != null || AuraCount != 24 || ShieldOrbitCount != 12 ||
                _hordeQuadCount + _culledHorde != 480 || HordeBarCount + _culledHorde != 480 || RevGpuBatchTimer.Create == null)
            {
                throw new System.InvalidOperationException($"请先完成隔离造局，剑气 {AuraCount} 盾 {ShieldOrbitCount} 敌 {_hordeQuadCount} 血条 {HordeBarCount}");
            }
            ProbeResult = new Dictionary<string, object>
            {
                ["done"] = false, ["width"] = Camera.main.pixelWidth, ["height"] = Camera.main.pixelHeight,
                ["culled"] = _culledHorde, ["polygon"] = _originalAura != null, ["auraCount"] = AuraCount, ["shieldCount"] = ShieldOrbitCount, ["enemies"] = _hordeQuadCount,
                ["barCount"] = HordeBarCount, ["gpu"] = SystemInfo.graphicsDeviceName
            };
            // 以屏幕采样格中心估计剑气圆重叠层数，不把它计作驱动片元数。
            int[] heat = new int[32 * 18];
            int peak = 0;
            var camera = Camera.main;
            for (int i = 0; i < service.Units.Count; i++)
            {
                var unit = service.Units[i];
                if (!EndlessService.HasAura(unit))
                {
                    continue;
                }
                Vector2 center = VisualCenter(unit.Piece);
                float radius = service.AuraRadius(unit.Piece) / AuraRingRatio;
                for (int cell = 0; cell < heat.Length; cell++)
                {
                    Vector2 point = camera.ViewportToWorldPoint(new Vector3((cell % 32 + .5f) / 32, (cell / 32 + .5f) / 18, -.4f - camera.transform.position.z));
                    if ((point - center).sqrMagnitude <= radius * radius)
                    {
                        peak = Mathf.Max(peak, ++heat[cell]);
                    }
                }
            }
            ProbeResult["auraPeak"] = peak;
            ProbeResult["auraGrid"] = heat;
            _renderProbe = new RenderProbe(this);
            return ProbeResult;
        }

        /// <summary>主相机仍正常显示。异常写回诊断并立即结束，不影响本局 Update。</summary>
        private void PumpRenderProbe()
        {
            if (_renderProbe == null)
            {
                return;
            }
            try
            {
                if (!_renderProbe.Pump(ProbeResult))
                {
                    return;
                }
            }
            catch (System.Exception error)
            {
                ProbeResult["error"] = error.Message;
            }
            _renderProbe.Dispose();
            _renderProbe = null;
            ProbeResult["done"] = true;
        }
#endif

        /// <summary>保存光环渲染器，供无尽场地表现读取。</summary>
        [Tooltip("近战剑气批量网格，材质 RevGame/Endless/SwordAura，由无尽资产生成器装配。")]
        [SerializeField] private MeshRenderer auraRenderer;
        /// <summary>保存生命值进度条渲染器，供无尽场地表现读取。</summary>
        [Tooltip("外围敌人头顶血条批量网格，材质 RevGame/Endless/HpBar，由无尽资产生成器装配。")]
        [SerializeField] private MeshRenderer hpBarRenderer;

        /// <summary>剑气方块上限：盘面只有 81 格，近战棋不可能超过这个数，是结构容量不是数值。</summary>
        private const int AuraCapacity = 81;
        /// <summary>外圈符文环画在方块半径的 0.93 处，方块要比切割半径大一点，圈才正好落在真实范围上。</summary>
        private const float AuraRingRatio = .93f;
        /// <summary>剑气闪光从 1 衰减到 0 的时长（秒，纯表现）。</summary>
        private const float AuraFlashSeconds = .25f;
        /// <summary>外围血条相对敌人中心的高度与半宽/半高（格，纯表现）。</summary>
        private const float BarOffset = .44f, BarHalfWidth = .3f, BarHalfHeight = .055f;
        /// <summary>本模式用到的音效别名与逻辑路径（相对 Audio/Sfx），进入时登记、退出时卸载。</summary>
        private static readonly string[] FeelSounds =
        {
            "EndlessSlash", "EndlessHit", "EndlessKill", "EndlessBurst", "EndlessCombo"
        };
        /// <summary>
        /// 音效斩击的统一取值，在无尽场地表现内复用。音效命中的统一取值，在无尽场地表现内复用。音效击杀的统一取值，在无尽场地表现内复用。
        /// 音效爆发的统一取值，在无尽场地表现内复用。音效连击的统一取值，在无尽场地表现内复用。
        /// </summary>
        private const int SoundSlash = 0, SoundHit = 1, SoundKill = 2, SoundBurst = 3, SoundCombo = 4;
        /// <summary>每种音效的最短间隔（秒）与音量。数值只影响听感，属于表现节奏，不进玩法表。</summary>
        private static readonly float[] SoundGap = { .07f, .05f, .045f, .12f, .15f };
        /// <summary>保存音效音量的一组值，由无尽场地表现按索引使用。</summary>
        private static readonly float[] SoundVolume = { .32f, .26f, .3f, .4f, .55f };
        /// <summary>保存音效时刻的一组值，由无尽场地表现按索引使用。</summary>
        private readonly float[] _soundAt = new float[5];
        /// <summary>所有常规割草音效共享的现实秒门禁，跨种类不能叠成几十声；重要组合提示另留一条低频声部。</summary>
        private float _feelSoundDue;
        /// <summary>本局实际播放和控频舍弃的计数，诊断读取；退出清零，不记录到玩家存档。</summary>
        private int _feelSoundsPlayed, _feelSoundsSuppressed;

        /// <summary>由竞技场持有的剑气批次，回池撤掉绘制范围，真实销毁才释放网格。</summary>
        private EndlessEffectBatch _auraBatch;
        /// <summary>外围敌人血条网格。最大容量与外围并发一致，通常只提交少量受伤敌人的血条。</summary>
        private EndlessQuadBatch _barBatch;
        /// <summary>血条 Shader 读完整的 0～1 UV，用顶点 Alpha 表示填充比例。</summary>
        private static readonly Vector4 BarUv = new Vector4(0, 0, 1, 1);
        /// <summary>每枚近战棋上次被剑气闪光点亮的时间（unscaled 秒）。</summary>
        private readonly Dictionary<int, float> _auraFlash = new Dictionary<int, float>(16);
        /// <summary>组合技飘字配置缓存，按组合技编号；首次用到时由表行拼出 BattleText，避免每次喊招分配字符串。</summary>
        private readonly Dictionary<int, BattleText> _comboTexts = new Dictionary<int, BattleText>(8);
        /// <summary>保存连击 Shouts，供无尽场地表现读取；保存光环闪光，供无尽场地表现读取。</summary>
        private int _comboShouts, _auraFlashes;

        /// <summary>进入无尽时绑定剑气批次与外围血条。两者独立创建，血条保留原 GPU 端点布局。</summary>
        private void BeginFeel()
        {
            _auraBatch ??= BindEffectBatch(auraRenderer, AuraCapacity, "无尽剑气批量网格");
            // 两张网格各自判断就绪。若血条网格初始化中断，再进入时仍可单独重试。
            if (_barBatch == null)
            {
                _barBatch = CreateHordeDrawBatch(EndlessConfig.Count("HordeLimit"), "无尽外围血条批量网格",
                    _hordeBatch.CanInterpolateOnGpu);
                hpBarRenderer.GetComponent<MeshFilter>().sharedMesh = _barBatch.Mesh;
            }
            for (int i = 0; i < FeelSounds.Length; i++)
            {
                if (!RevSound.IsRegistered(FeelSounds[i]))
                {
                    RevSound.Register(FeelSounds[i], "Endless/" + FeelSounds[i]);
                }
                _soundAt[i] = 0;
            }
            _auraFlash.Clear();
            _comboShouts = _auraFlashes = 0;
            _feelSoundDue = 0;
            _feelSoundsPlayed = _feelSoundsSuppressed = 0;
        }

        /// <summary>播一种割草音效；距离上次同类声音太近就跳过。</summary>
        private void PlayFeelSound(int index)
        {
            float now = Time.unscaledTime;
            if (now - _soundAt[index] < SoundGap[index] || (index != SoundCombo && now < _feelSoundDue))
            {
                _feelSoundsSuppressed++;
                return;
            }
            _soundAt[index] = now;
            if (index != SoundCombo)
            {
                _feelSoundDue = now + .08f;
            }
            _feelSoundsPlayed++;
            RevSound.Play(FeelSounds[index], volume: SoundVolume[index]);
        }

        /// <summary>剑气闪光回执：点亮这枚棋子的剑气，并给一声刀切音。</summary>
        private void FlashAura(int pieceId)
        {
            if (!RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash))
            {
                return;
            }
            _auraFlash[pieceId] = Time.unscaledTime;
            _auraFlashes++;
            PlayFeelSound(SoundSlash);
        }

        /// <summary>组合技喊招：组合技名字飘字（不受普通口号冷却限制，满了就挤掉最旧的字）+ 震屏 + 音效。</summary>
        private void PlayComboShout(EndlessRun run, EndlessImpact hit)
        {
            int id = hit.combo - 1;
            if (!_comboTexts.TryGetValue(id, out BattleText text))
            {
                EndlessComboTable table = RevDataTableManager.Get<EndlessComboTable>();
                if (table == null || !table.FindByKey(id, out EndlessCombo row))
                {
                    return;
                }
                // 持续时间与冲击倍率借用该棋种攻击口号在 BattleText 表里的配置，和六章口号同一节奏。
                BattleText attack = GameTextConfig.Attack(hit.sourceKind);
                text = new BattleText
                {
                    Id = "EndlessCombo_" + id, Text = row.Name + "！", ColorHex = row.ColorHex, FontSize = row.FontSize,
                    Duration = attack.Duration, PeakScale = attack.PeakScale
                };
                _comboTexts[id] = text;
            }
            if (_pieces.TryGetValue(hit.sourceId, out PieceView source))
            {
                source.PlayAttackPulse();
            }
            if (TextCount() >= MaxFloatingTexts)
            {
                RetireOldestText();
            }
            Spawn(new FxRequest { Kind = FxKind.Attack, From = new Vector3(hit.from.x, hit.from.y + .25f, 0), Text = text });
            _comboShouts++;
            PlayFeelSound(SoundCombo);
            if (run.shake)
            {
                _shakeBoost = Mathf.Max(_shakeBoost, .07f);
            }
        }

        /// <summary>采集当前带剑气棋子的中心、半径与闪光。没有变化时复用网格，Shader 继续按原节奏转动。</summary>
        private void UpdateAuras(EndlessService service)
        {
            float now = Time.unscaledTime;
            int count = 0;
            for (int i = 0; i < service.Units.Count && count < AuraCapacity; i++)
            {
                EndlessUnit unit = service.Units[i];
                if (!EndlessService.HasAura(unit))
                {
                    continue;
                }
                Piece p = unit.Piece;
                Vector2 center = VisualCenter(p);
                float half = service.AuraRadius(p) / AuraRingRatio;
                float flash = 0;
                if (_auraFlash.TryGetValue(p.Id, out float at))
                {
                    flash = Mathf.Clamp01(1 - (now - at) / AuraFlashSeconds);
                }
                Color tint = AuraTint(p.Def.Kind);
                tint.a = flash;
                // z=-0.4：在棋子（-0.5）身后、棋盘和外围敌人前面，剑刃从棋子背后转出来。
                // 相位用编号乘黄金比例取小数，各棋子错开；刃数 = 星级 + 1。
                Vector2 data = new Vector2(Mathf.Repeat(p.Id * .618f, 1), (int)p.Def.Star + 1);
                _auraBatch.WriteSquare(count++, center, half, -.4f, tint, data);
            }
            _auraBatch.Submit(count);
            AuraCount = count;
        }
        /// <summary>验收用：当前画着几圈剑气。</summary>
        public int AuraCount
        {
            get;
            private set;
        }
        /// <summary>剑气主色：剑士冰蓝、盾战金色、重剑赤焰、刺客紫影。只是外观区分，不影响伤害。</summary>
        private static Color AuraTint(PieceKind kind)
        {
            switch (kind)
            {
                case PieceKind.Shield: return new Color(1f, .82f, .35f);
                case PieceKind.HeavySword: return new Color(1f, .42f, .22f);
                case PieceKind.Assassin: return new Color(.74f, .48f, 1f);
                default: return new Color(.4f, .88f, 1f);
            }
        }

        /// <summary>把血条排进本次显示批次。两端都沿用敌人位置与原有竖向偏移。</summary>
        private void WriteHordeBar(int bar, Vector2 from, Vector2 to, in EndlessHorde horde, bool boss)
        {
            float scale = boss ? 2.2f : 1f;
            Vector2 offset = new Vector2(0, BarOffset * scale);
            float ratio = Mathf.Clamp01(horde.hp / horde.maxHp);
            // 绿 → 黄 → 红；alpha 存剩余比例给 Shader 决定填充长度。
            Color color = ratio > .5f ? Color.Lerp(new Color(1f, .82f, .2f), new Color(.35f, .95f, .35f), (ratio - .5f) * 2) : Color.Lerp(new Color(1f, .22f, .18f), new Color(1f, .82f, .2f), ratio * 2);
            color.a = ratio;
            _barBatch.Write(bar, from + offset, to + offset, BarHalfWidth * scale, BarHalfHeight * Mathf.Sqrt(scale), -.6f, BarUv, color);
        }
        /// <summary>验收用：当前画着几条外围血条。</summary>
        public int HordeBarCount
        {
            get;
            private set;
        }

        /// <summary>回池撤掉剑气绘制范围，清闪光并卸载音效。血条由竞技场在还原材质前清空。</summary>
        private void ReleaseFeel()
        {
            for (int i = 0; i < FeelSounds.Length; i++)
            {
                RevSound.Unload(FeelSounds[i]);
            }
            _auraFlash.Clear();
#if UNITY_EDITOR
            RestoreAuraGeometry();
#endif
            _auraBatch?.Submit(0);
            AuraCount = HordeBarCount = 0;
        }

        /// <summary>验收用的剑气/组合技计数。</summary>
        public int ComboShoutCount => _comboShouts;
        /// <summary>沿用光环闪光作为当前光环闪光数量，从同一处读取该值。</summary>
        public int AuraFlashCount => _auraFlashes;

        /// <summary>竞技场销毁时释放剑气和血条各自的运行时网格。</summary>
        private void DestroyFeelMeshes()
        {
            Destroy(_auraBatch?.Mesh);
            if (_barBatch != null)
            {
                Destroy(_barBatch.Mesh);
            }
        }
    }
}
