#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;

namespace RevGame.Pvp.Agent
{
    /// <summary>Android 凭据保护。应用通过 JNI 调用系统 Keystore，私钥和长期 AES 密钥由系统持有。</summary>
    internal static partial class PvpAgentSettingsStore
    {
        /// <summary>Keystore 直接保护 AES 的密文版本，Android 6.0 起使用。</summary>
        private const byte AndroidAesVersion = 1;

        /// <summary>Android 5.1 版本，每次生成一次性 AES 密钥并用 Keystore 的 RSA 公钥包裹。</summary>
        private const byte AndroidWrappedVersion = 2;

        /// <summary>GCM 随机向量字节数。</summary>
        private const int AndroidNonceSize = 12;

        /// <summary>2048 位 RSA 包裹后的固定字节数。</summary>
        private const int AndroidWrappedKeySize = 256;

        /// <summary>Java Cipher 的加密模式。</summary>
        private const int AndroidEncryptMode = 1;

        /// <summary>Java Cipher 的解密模式。</summary>
        private const int AndroidDecryptMode = 2;

        /// <summary>打开应用专属 Keystore，按记录版本加解密。系统升级后仍可读旧版包裹记录。</summary>
        private static byte[] TransformAndroid(byte[] input, bool protect, string slot)
        {
            using var store = OpenAndroidKeyStore();
            if (protect)
            {
                using var platform = new AndroidJavaClass("android.os.Build$VERSION");
                bool direct = platform.GetStatic<int>("SDK_INT") >= 23;
                return ProtectAndroid(store, slot, input, direct);
            }

            if (input.Length < 1 + AndroidNonceSize + 16)
            {
                throw new InvalidOperationException("Android 密文不完整");
            }

            return UnprotectAndroid(store, slot, input);
        }

        /// <summary>撤销授权后删除该槽的系统密钥，使旧密文备份也无法被本应用恢复。</summary>
        private static void RemoveAndroidKeys(string slot)
        {
            using var store = OpenAndroidKeyStore();
            store.Call("deleteEntry", slot + ".aes");
            store.Call("deleteEntry", slot + ".rsa");
        }

        /// <summary>打开当前应用的 Android Keystore，调用方负责释放 Java 引用。</summary>
        private static AndroidJavaObject OpenAndroidKeyStore()
        {
            using var api = new AndroidJavaClass("java.security.KeyStore");
            var store = api.CallStatic<AndroidJavaObject>("getInstance", "AndroidKeyStore");
            try
            {
                store.Call("load", (object)null);
                return store;
            }
            catch
            {
                store.Dispose();
                throw;
            }
        }

        /// <summary>建立 AES-GCM 加密。新系统由 Keystore 生成随机向量，旧系统给一次性密钥独立随机向量。</summary>
        private static byte[] ProtectAndroid(AndroidJavaObject store, string slot, byte[] input, bool direct)
        {
            using var cipher = OpenAndroidCipher("AES/GCM/NoPadding");
            byte[] wrapped = Array.Empty<byte>();
            if (direct)
            {
                string alias = slot + ".aes";
                if (!store.Call<bool>("containsAlias", alias))
                {
                    GenerateAndroidAesKey(alias);
                }

                using var key = store.Call<AndroidJavaObject>("getKey", alias, null);
                cipher.Call("init", AndroidEncryptMode, key);
            }
            else
            {
                // API 22 不支持 Keystore AES。文件只保存 RSA 包裹的随机数据密钥，明文数据密钥用完即清。
                string alias = slot + ".rsa";
                if (!store.Call<bool>("containsAlias", alias))
                {
                    GenerateAndroidRsaKey(alias);
                }

                using var random = new AndroidJavaObject("java.security.SecureRandom");
                // Java 数组会被 JNI 拷贝，generateSeed 返回新数组供托管端立即使用。
                sbyte[] rawKey = random.Call<sbyte[]>("generateSeed", 32);
                try
                {
                    sbyte[] nonce = random.Call<sbyte[]>("generateSeed", AndroidNonceSize);
                    using var cert = store.Call<AndroidJavaObject>("getCertificate", alias);
                    using var publicKey = cert.Call<AndroidJavaObject>("getPublicKey");
                    using var wrapper = OpenAndroidCipher("RSA/ECB/PKCS1Padding");
                    wrapper.Call("init", AndroidEncryptMode, publicKey);
                    wrapped = AndroidBytes(wrapper.Call<sbyte[]>("doFinal", rawKey));

                    using var key = new AndroidJavaObject("javax.crypto.spec.SecretKeySpec", rawKey, "AES");
                    using var spec = new AndroidJavaObject("javax.crypto.spec.GCMParameterSpec", 128, nonce);
                    cipher.Call("init", AndroidEncryptMode, key, spec);
                }
                finally
                {
                    Array.Clear(rawKey, 0, rawKey.Length);
                }
            }

            byte[] iv = AndroidBytes(cipher.Call<sbyte[]>("getIV"));
            if (iv.Length != AndroidNonceSize || (!direct && wrapped.Length != AndroidWrappedKeySize))
            {
                throw new InvalidOperationException("Android 加密参数尺寸无效");
            }

            byte[] encrypted = FinishAndroidCipher(cipher, input, 0);
            byte[] output = new byte[1 + AndroidNonceSize + wrapped.Length + encrypted.Length];
            output[0] = direct ? AndroidAesVersion : AndroidWrappedVersion;
            Buffer.BlockCopy(iv, 0, output, 1, AndroidNonceSize);
            Buffer.BlockCopy(wrapped, 0, output, 1 + AndroidNonceSize, wrapped.Length);
            Buffer.BlockCopy(encrypted, 0, output, 1 + AndroidNonceSize + wrapped.Length, encrypted.Length);
            return output;
        }

        /// <summary>按密文版本还原 AES 密钥。认证失败、别名缺失或格式损坏时拒绝返回配置。</summary>
        private static byte[] UnprotectAndroid(AndroidJavaObject store, string slot, byte[] input)
        {
            int offset = 1 + AndroidNonceSize;
            sbyte[] nonce = new sbyte[AndroidNonceSize];
            Buffer.BlockCopy(input, 1, nonce, 0, nonce.Length);
            using var spec = new AndroidJavaObject("javax.crypto.spec.GCMParameterSpec", 128, nonce);
            using var cipher = OpenAndroidCipher("AES/GCM/NoPadding");
            if (input[0] == AndroidAesVersion)
            {
                using var key = store.Call<AndroidJavaObject>("getKey", slot + ".aes", null);
                cipher.Call("init", AndroidDecryptMode, key, spec);
            }
            else if (input[0] == AndroidWrappedVersion && input.Length >= offset + AndroidWrappedKeySize + 16)
            {
                sbyte[] wrapped = new sbyte[AndroidWrappedKeySize];
                Buffer.BlockCopy(input, offset, wrapped, 0, wrapped.Length);
                using var privateKey = store.Call<AndroidJavaObject>("getKey", slot + ".rsa", null);
                using var wrapper = OpenAndroidCipher("RSA/ECB/PKCS1Padding");
                wrapper.Call("init", AndroidDecryptMode, privateKey);
                sbyte[] rawKey = wrapper.Call<sbyte[]>("doFinal", wrapped);
                try
                {
                    using var key = new AndroidJavaObject("javax.crypto.spec.SecretKeySpec", rawKey, "AES");
                    cipher.Call("init", AndroidDecryptMode, key, spec);
                }
                finally
                {
                    Array.Clear(rawKey, 0, rawKey.Length);
                }

                offset += wrapped.Length;
            }
            else
            {
                throw new InvalidOperationException("Android 密文版本无效");
            }

            return FinishAndroidCipher(cipher, input, offset);
        }

        /// <summary>首次保存时由系统生成不可导出的 256 位 AES，且只允许 GCM 加解密。</summary>
        private static void GenerateAndroidAesKey(string alias)
        {
            using var api = new AndroidJavaClass("javax.crypto.KeyGenerator");
            using var generator = api.CallStatic<AndroidJavaObject>("getInstance", "AES", "AndroidKeyStore");
            using var builder = new AndroidJavaObject("android.security.keystore.KeyGenParameterSpec$Builder", alias, 3);
            using var sized = builder.Call<AndroidJavaObject>("setKeySize", 256);
            using var modes = builder.Call<AndroidJavaObject>("setBlockModes", (object)new[] { "GCM" });
            using var padding = builder.Call<AndroidJavaObject>("setEncryptionPaddings", (object)new[] { "NoPadding" });
            using var spec = builder.Call<AndroidJavaObject>("build");
            generator.Call("init", spec);
            using var key = generator.Call<AndroidJavaObject>("generateKey");
        }

        /// <summary>API 22 用旧版平台参数创建仅供本应用解包数据密钥的 2048 位 RSA 密钥对。</summary>
        private static void GenerateAndroidRsaKey(string alias)
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var principal = new AndroidJavaObject("javax.security.auth.x500.X500Principal", "CN=RevGame Android Storage");
            using var bigInteger = new AndroidJavaClass("java.math.BigInteger");
            using var serial = bigInteger.GetStatic<AndroidJavaObject>("ONE");
            using var calendar = new AndroidJavaClass("java.util.Calendar");
            using var dates = calendar.CallStatic<AndroidJavaObject>("getInstance");
            using var start = dates.Call<AndroidJavaObject>("getTime");
            dates.Call("add", 1, 30);
            using var end = dates.Call<AndroidJavaObject>("getTime");

            using var builder = new AndroidJavaObject("android.security.KeyPairGeneratorSpec$Builder", activity);
            using var named = builder.Call<AndroidJavaObject>("setAlias", alias);
            using var subject = builder.Call<AndroidJavaObject>("setSubject", principal);
            using var numbered = builder.Call<AndroidJavaObject>("setSerialNumber", serial);
            using var from = builder.Call<AndroidJavaObject>("setStartDate", start);
            using var until = builder.Call<AndroidJavaObject>("setEndDate", end);
            using var sized = builder.Call<AndroidJavaObject>("setKeySize", 2048);
            using var spec = builder.Call<AndroidJavaObject>("build");

            using var api = new AndroidJavaClass("java.security.KeyPairGenerator");
            using var generator = api.CallStatic<AndroidJavaObject>("getInstance", "RSA", "AndroidKeyStore");
            generator.Call("initialize", spec);
            using var pair = generator.Call<AndroidJavaObject>("generateKeyPair");
        }

        /// <summary>按算法向 JCA 请求 Cipher，调用方负责释放 Java 引用。</summary>
        private static AndroidJavaObject OpenAndroidCipher(string algorithm)
        {
            using var api = new AndroidJavaClass("javax.crypto.Cipher");
            return api.CallStatic<AndroidJavaObject>("getInstance", algorithm);
        }

        /// <summary>以 Java byte[] 提交剩余负载，清除 JNI 在托管端使用的临时有符号字节。</summary>
        private static byte[] FinishAndroidCipher(AndroidJavaObject cipher, byte[] input, int offset)
        {
            sbyte[] payload = new sbyte[input.Length - offset];
            Buffer.BlockCopy(input, offset, payload, 0, payload.Length);
            try
            {
                return AndroidBytes(cipher.Call<sbyte[]>("doFinal", payload));
            }
            finally
            {
                Array.Clear(payload, 0, payload.Length);
            }
        }

        /// <summary>复制 Java byte[] 的位模式，随后清除输入副本。</summary>
        private static byte[] AndroidBytes(sbyte[] source)
        {
            var result = new byte[source.Length];
            Buffer.BlockCopy(source, 0, result, 0, result.Length);
            Array.Clear(source, 0, source.Length);
            return result;
        }
    }
}
#endif
