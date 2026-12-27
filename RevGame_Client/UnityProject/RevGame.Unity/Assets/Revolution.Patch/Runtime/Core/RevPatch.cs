// ============================================================
// RevPatch.cs —— 把“安装时的版本检查”和“每帧的规则调用”分开。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 只有宿主注册过的纯函数能收到补丁。整版验证完成后只替换一次快照，调用时不搜索名称、不做反射。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Revolution
{
    /// <summary>生成的 C# 调用桥永久持有此入口。编号在本次进程中固定，不会写进补丁或跨端比较。</summary>
    public sealed class RevPatchSlot
    {
        /// <summary>业务方法的跨版本稳定编号。</summary>
        public readonly string Id;
        /// <summary>调用桥的参数顺序和返回类型，必须与设备上的程序一致。</summary>
        public readonly string Signature;
        /// <summary>快照数组的直接下标，避免按名称查表。</summary>
        internal readonly int Index;

        /// <summary>只有宿主构建时生成了等价 C# 模板的入口才有此指令结构摘要。未生成时保留空值。</summary>
        internal string Template;

        /// <summary>由生成目录的静态构造绑定一次。旧包的模板只认原签名与指令结构，不会随下载内容改变。</summary>
        public void BindTemplate(string shape)
        {
            if (shape == null || shape.Length != 64)
            {
                throw new InvalidDataException("RevPatch 模板摘要长度错误。");
            }
            string previous = Interlocked.CompareExchange(ref Template, shape, null);
            if (previous != null && previous != shape)
            {
                throw new InvalidDataException("RevPatch 不能为同一方法覆盖预编译模板 " + Id);
            }
        }

        /// <summary>编号由门面串行分配，外部不能伪造任意下标。</summary>
        internal RevPatchSlot(int index, string id, string signature)
        {
            Index = index;
            Id = id;
            Signature = signature;
        }

        /// <summary>一次调用只读一次当前快照。为空时直接执行安装包内的 C#。</summary>
        public RevPatchProgram Active
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return RevPatch.Lookup(Index);
            }
        }
    }

    /// <summary>已经完整验证的只读程序集合。只允许整体安装，不暴露可写的运行时指令。</summary>
    public sealed class RevPatchSet
    {
        /// <summary>仅供低频的清单核对、诊断使用，不属于规则热路径。</summary>
        private readonly Dictionary<string, string> _signatures;
        /// <summary>由本轮整理好的完整索引，空位对应安装包自带方法。</summary>
        internal readonly RevPatchProgram[] Programs;

        /// <summary>只接收由 Prepare 独占构造的数组和字典，调用结束后不再改写。</summary>
        internal RevPatchSet(RevPatchProgram[] programs, Dictionary<string, string> signatures)
        {
            Programs = programs;
            _signatures = signatures;
        }

        /// <summary>本集合中有补丁的入口数，不包含未替换的原生方法。</summary>
        public int Count
        {
            get
            {
                return _signatures.Count;
            }
        }

        /// <summary>分发器可在启用前核对目标方法是否确实在本次文件中。</summary>
        public bool Contains(string id)
        {
            return _signatures.ContainsKey(id);
        }

        /// <summary>返回已解码规则的签名。编号不存在时返回空引用。</summary>
        public string Signature(string id)
        {
            return _signatures.TryGetValue(id, out string signature) ? signature : null;
        }
    }

    /// <summary>纯 C# 补丁运行时。游戏先注册调用桥，交付层完成验签后准备候选，再在安全交接点启用。</summary>
    public static class RevPatch
    {
        /// <summary>只保护安装、注册和读诊断。游戏调用无需持锁。</summary>
        private static readonly object Gate = new object();
        /// <summary>使用严格区分大小写的编号，以便不同平台得到同一签名摘要。</summary>
        private static readonly SortedDictionary<string, RevPatchSlot> Slots = new SortedDictionary<string, RevPatchSlot>(StringComparer.Ordinal);
        /// <summary>指向正在生效的整版；单次易失读写让读线程只会看见完整的旧版或新版。</summary>
        private static volatile RevPatchSet _current;
        /// <summary>已注册方法的摘要缓存。新增入口后由注册路径失效。</summary>
        private static string _contract;
        /// <summary>默认关闭命中计数以免影响微小公式。开启后才累计激活程序的调用量，拒绝次数总是记录。</summary>
        public static volatile bool CollectMetrics;

        /// <summary>生成桥注册时调用，重复注册同一规范返回同一个槽，冲突签名会立即抛错。</summary>
        public static RevPatchSlot Register(string id, string signature)
        {
            RevPatchFormat.CheckId(id);
            lock (Gate)
            {
                if (Slots.TryGetValue(id, out RevPatchSlot known))
                {
                    if (known.Signature != signature)
                    {
                        throw new InvalidDataException("RevPatch 重复标识的签名不一致 " + id);
                    }
                    return known;
                }
                _ = new RevPatchSignature(signature);
                var slot = new RevPatchSlot(Slots.Count, id, signature);
                Slots.Add(id, slot);
                _contract = null;
                return slot;
            }
        }

        /// <summary>对稳定编号及签名按编号升序取 SHA-256，方法体变化不改变调用约定。结果为六十四个小写十六进制字符。</summary>
        public static string Contract
        {
            get
            {
                lock (Gate)
                {
                    if (_contract == null)
                    {
                        var text = new StringBuilder();
                        foreach (RevPatchSlot slot in Slots.Values)
                        {
                            text.Append(slot.Id).Append('\n').Append(slot.Signature).Append('\n');
                        }
                        using var sha = SHA256.Create();
                        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
                        _contract = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                    }
                    return _contract;
                }
            }
        }

        /// <summary>检查标头、长度和编号。此入口只做清单绑定，不能代替签名验证或完整的指令检查。</summary>
        public static string ReadId(byte[] file)
        {
            return RevPatchFormat.ReadId(file);
        }

        /// <summary>在调用桥之外构造不可见的候选版。任一文件错误、重复或未注册都会中止，原版仍然可用。</summary>
        public static RevPatchSet Prepare(IEnumerable<byte[]> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }
            lock (Gate)
            {
                var programs = new RevPatchProgram[Slots.Count];
                var signatures = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (byte[] file in files)
                {
                    string id = RevPatchFormat.ReadId(file);
                    if (!Slots.TryGetValue(id, out RevPatchSlot slot))
                    {
                        throw new InvalidDataException("客户端未注册规则 " + id);
                    }
                    if (programs[slot.Index] != null)
                    {
                        throw new InvalidDataException("同一批补丁重复声明 " + id);
                    }
                    programs[slot.Index] = RevPatchFormat.Decode(file, slot);
                    signatures.Add(id, slot.Signature);
                }
                return new RevPatchSet(programs, signatures);
            }
        }

        /// <summary>仅在安全交接时替换整版。候选版省略的每个方法都会恢复原生调用，不能承接上版遗留逻辑。</summary>
        public static void Activate(RevPatchSet set)
        {
            _current = set ?? throw new ArgumentNullException(nameof(set));
        }

        /// <summary>撤销活动补丁，保留稳定的入口下标。磁盘文件和版本记录由外层交付流程维护。</summary>
        public static void Reset()
        {
            _current = null;
        }

        /// <summary>一次快照读取加一次索引，无锁、无字典、无字符串转换。晚于此快照注册的槽使用原方法。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static RevPatchProgram Lookup(int index)
        {
            var current = _current;
            return current != null && index < current.Programs.Length ? current.Programs[index] : null;
        }

        /// <summary>供 GM 查看当前入口数量、执行计数和拒绝次数；计数仅覆盖本次激活的程序。</summary>
        public static string Status()
        {
            lock (Gate)
            {
                var current = _current;
                long calls = 0;
                long failed = 0;
                if (current != null)
                {
                    foreach (var body in current.Programs)
                    {
                        if (body != null)
                        {
                            calls += body.Calls;
                            failed += body.Failures;
                        }
                    }
                }
                return $"已注册={Slots.Count} 已替换={current?.Count ?? 0} 计数={(CollectMetrics ? "开" : "关")} 记录调用={calls} 回退={failed}";
            }
        }

        /// <summary>核查一个编号的签名、执行路径、实际指令量和最近拒绝原因。</summary>
        public static string Details(string id)
        {
            lock (Gate)
            {
                if (id == null || !Slots.TryGetValue(id, out RevPatchSlot slot))
                {
                    return "未注册规则 " + id;
                }
                return $"{id} {slot.Signature} " + (slot.Active?.Describe() ?? "内置 C#");
            }
        }
    }
}
