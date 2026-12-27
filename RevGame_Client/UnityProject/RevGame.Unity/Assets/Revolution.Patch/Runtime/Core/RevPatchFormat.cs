// ============================================================
// RevPatchFormat.cs —— 补丁能由外部存储带入，不能把“签名合法”当成“每个指令都可安全执行”。
// 位置：Assets/Revolution.Patch/Runtime/Core
// 只接受定长小端 RVP1 记录，在分配数组之前先检查长度、容量上限以及宿主约定。
// ============================================================
using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace Revolution
{
    /// <summary>固定参数及返回类型，只在注册和加载时解析签名，运行中不再处理类型字符串。</summary>
    internal sealed class RevPatchSignature
    {
        /// <summary>规则返回值类型。</summary>
        internal readonly RevPatchType Result;
        /// <summary>开头若干寄存器中按声明顺序保存的参数类型。</summary>
        internal readonly RevPatchType[] Arguments;

        /// <summary>签名如 int(int,float,bool)，不允许额外空白、别名、泛型或引用。</summary>
        internal RevPatchSignature(string signature)
        {
            int open = signature?.IndexOf('(') ?? -1;
            if (open < 1 || signature.Length > RevPatchFormat.MaxSignature || !signature.EndsWith(")", StringComparison.Ordinal))
            {
                throw new InvalidDataException("RevPatch 方法签名缺少参数表或超出上限。");
            }

            Result = ParseType(signature.Substring(0, open));
            string list = signature.Substring(open + 1, signature.Length - open - 2);
            string[] arguments = list.Length == 0 ? Array.Empty<string>() : list.Split(',');
            if (arguments.Length > RevPatchFormat.MaxArguments)
            {
                throw new InvalidDataException("RevPatch 最多接受 8 个实参。");
            }
            Arguments = Array.ConvertAll(arguments, ParseType);
        }

        /// <summary>把稳定的 C# 关键字转为文件中的定长类型编号。</summary>
        private static RevPatchType ParseType(string name)
        {
            switch (name)
            {
                case "int": return RevPatchType.Int;
                case "float": return RevPatchType.Float;
                case "bool": return RevPatchType.Bool;
                default: throw new InvalidDataException("RevPatch 不支持签名类型 " + name);
            }
        }
    }

    /// <summary>二进制协议的单一来源，设备和离线编译器链接同一源码，拒绝自动猜测旧版本。</summary>
    internal static class RevPatchFormat
    {
        /// <summary>以小端序存盘的四个 ASCII 字节 R V P 1。</summary>
        internal const int Magic = 0x31505652;
        /// <summary>魔数四字节，两个字符串长度、寄存器数、保留位各一字节，指令数两字节。</summary>
        internal const int HeaderBytes = 10;
        /// <summary>业务编号允许的 ASCII 字节上限。</summary>
        internal const int MaxId = 96;
        /// <summary>单个签名允许的 ASCII 字节上限。</summary>
        internal const int MaxSignature = 54;
        /// <summary>调用桥最多传入八个独立的四字节值。</summary>
        internal const int MaxArguments = 8;
        /// <summary>每次执行最多使用 512 字节寄存器空间，超出时需要拆短规则。</summary>
        internal const int MaxRegisters = 128;
        /// <summary>单方法可存储的指令条数上限。</summary>
        internal const int MaxInstructions = 1024;
        /// <summary>一次调用包含循环在内最多执行的指令数，越界时整次结果作废。</summary>
        internal const int MaxSteps = 4096;

        /// <summary>只允许字母开头，余下可以是字母、数字、下划线、点或连字符。编号不会作为本地文件路径。</summary>
        internal static void CheckId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxId)
            {
                throw new InvalidDataException("RevPatch 方法标识长度必须在 1 到 96 之间。");
            }
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool letter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
                if (!letter && (i == 0 || !((c >= '0' && c <= '9') || c == '_' || c == '.' || c == '-')))
                {
                    throw new InvalidDataException("RevPatch 方法标识必须以英文字母开头且只含字母、数字、点、横线或下划线。");
                }
            }
        }

        /// <summary>检查标头和准确总长度后读取方法编号，供分发清单做文件和入口的逐一绑定。</summary>
        internal static string ReadId(byte[] bytes)
        {
            if (bytes == null || bytes.Length < HeaderBytes || bytes[0] != 'R' || bytes[1] != 'V' || bytes[2] != 'P' || bytes[3] != '1')
            {
                throw new InvalidDataException("RevPatch 文件版本错误或缺少 RVP1 标头。");
            }

            int count = bytes[8] | bytes[9] << 8;
            int expected = HeaderBytes + bytes[4] + bytes[5] + bytes[6] + count * 8;
            if (bytes[4] > MaxId || bytes[5] > MaxSignature || bytes[6] == 0 || bytes[6] > MaxRegisters || bytes[7] != 0
                || count == 0 || count > MaxInstructions || bytes.Length != expected)
            {
                throw new InvalidDataException("RevPatch 文件长度、保留位或指令容量错误。");
            }
            string id = Encoding.ASCII.GetString(bytes, HeaderBytes, bytes[4]);
            CheckId(id);
            return id;
        }

        /// <summary>只抹掉立即数指令的数据位，所有跳转位置、类型、签名、操作序和操作数必须逐一匹配宿主模板。</summary>
        internal static string Shape(byte[] verified)
        {
            var normalized = (byte[])verified.Clone();
            int start = HeaderBytes + normalized[4] + normalized[5] + normalized[6];
            for (int offset = start; offset < normalized.Length; offset += 8)
            {
                if (normalized[offset] == (byte)RevPatchOp.Literal)
                {
                    Array.Clear(normalized, offset + 4, 4);
                }
            }
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>只装配匹配本机方法签名的程序。解码到私有数组，调用方随后复用下载缓冲区也不会改变已验指令。</summary>
        internal static RevPatchProgram Decode(byte[] bytes, RevPatchSlot slot)
        {
            // 与编译工具一样，从同一份不可被外部改写的字节验证指令并匹配模板。
            bytes = (byte[])bytes.Clone();
            if (ReadId(bytes) != slot.Id || Encoding.ASCII.GetString(bytes, HeaderBytes + bytes[4], bytes[5]) != slot.Signature)
            {
                throw new InvalidDataException("补丁和本机调用桥签名不一致 " + slot.Id);
            }

            var signature = new RevPatchSignature(slot.Signature);
            var types = new RevPatchType[bytes[6]];
            int position = HeaderBytes + bytes[4] + bytes[5];
            for (int i = 0; i < types.Length; i++)
            {
                types[i] = (RevPatchType)bytes[position++];
            }
            var instructions = new RevPatchInstruction[bytes[8] | bytes[9] << 8];
            for (int i = 0; i < instructions.Length; i++, position += 8)
            {
                int data = bytes[position + 4] | bytes[position + 5] << 8 | bytes[position + 6] << 16 | bytes[position + 7] << 24;
                instructions[i] = new RevPatchInstruction((RevPatchOp)bytes[position], bytes[position + 1], bytes[position + 2], bytes[position + 3], data);
            }
            RevPatchVerifier.Verify(signature, types, instructions);
            bool template = slot.Template != null && slot.Template == Shape(bytes);
            return new RevPatchProgram(slot, instructions, types.Length, signature.Arguments.Length, template);
        }
    }
}
