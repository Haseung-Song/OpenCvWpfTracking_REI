using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenCvWpfTracking.Services.Configuration
{
    /// <summary>복구키 파일 또는 사용자 암호로 이동 백업을 암호화하고 복호화 전에 무결성을 검사한다.</summary>
    public static partial class PortableSettingsProtection
    {
        private static readonly byte[] _backupMagic = Encoding.ASCII.GetBytes("TORUSS35BACKUP01");

        private static readonly byte[] _keyMagic = Encoding.ASCII.GetBytes("TORUSS35KEY01");

        private const int Iterations = 600000;

        private const int MaximumPlaintext = 134217728;

        /// <summary>사용자가 선택한 새 파일에 난수 복구키 64바이트를 생성한다. 기존 키를 덮어쓰지 않는다.</summary>
        public static void CreateKeyFile(string path)
        {
            byte[] key = Random(64);

            try
            {
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(_keyMagic, 0, _keyMagic.Length);
                    file.Write(key, 0, key.Length);
                    file.Flush(true);
                }
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
            }
        }

        /// <summary>키 파일 형식·길이를 확인하고 암호화키와 인증키를 메모리로 읽는다.</summary>
        public static byte[] ReadKeyFile(string path)
        {
            var info = new FileInfo(path);

            if (info.Length != _keyMagic.Length + 64 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new CryptographicException("TORUSS 복구키 파일 형식을 확인하세요.");
            }

            byte[] file = File.ReadAllBytes(path);

            try
            {
                if (!file.Take(_keyMagic.Length).SequenceEqual(_keyMagic))
                {
                    throw new CryptographicException("지원하지 않는 복구키 파일입니다.");
                }

                return file.Skip(_keyMagic.Length).ToArray();
            }
            finally
            {
                Array.Clear(file, 0, file.Length);
            }
        }

        /// <summary>메모리 백업을 AES-256-CBC와 별도 HMAC-SHA256 키로 보호한다. 키는 호출자가 해제한다.</summary>
        public static byte[] Encrypt(byte[] plaintext, byte[] recoveryKey, string password)
        {
            if (plaintext == null || plaintext.Length == 0 || plaintext.Length > MaximumPlaintext)
            {
                throw new InvalidDataException("백업 크기는 1바이트 이상 128MB 이하여야 합니다.");
            }

            bool usePassword = recoveryKey == null;
            byte[] salt = Random(16);
            byte[] iv = Random(16);
            byte[] keys = usePassword ? PasswordKeys(password, salt) : ValidateKey(recoveryKey);

            try
            {
                byte[] ciphertext;

                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = keys.Take(32).ToArray();
                    aes.IV = iv;

                    using (ICryptoTransform encryptor = aes.CreateEncryptor())
                    {
                        ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);
                    }
                }

                using (var data = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(data, Encoding.UTF8, true))
                    {
                        writer.Write(_backupMagic);
                        writer.Write((byte)(usePassword ? 1 : 0));
                        writer.Write(Iterations);
                        writer.Write(salt);
                        writer.Write(iv);
                        writer.Write(ciphertext.Length);
                        writer.Write(ciphertext);
                    }

                    byte[] authenticated = data.ToArray();

                    using (var hmac = new HMACSHA256(keys.Skip(32).Take(32).ToArray()))
                    {
                        byte[] tag = hmac.ComputeHash(authenticated);
                        data.Write(tag, 0, tag.Length);
                    }

                    return data.ToArray();
                }
            }
            finally
            {
                Array.Clear(keys, 0, keys.Length);
            }
        }

        /// <summary>지원 형식·매개변수·HMAC을 먼저 확인한 뒤 복호화한다. 잘못된 암호·키·변조를 같은 오류로 처리한다.</summary>
        public static byte[] Decrypt(byte[] file, byte[] recoveryKey, string password)
        {
            int headerLength = _backupMagic.Length + 1 + 4 + 16 + 16 + 4;

            if (file == null || file.Length < headerLength + 16 + 32 || file.Length > MaximumPlaintext + 1024)
            {
                throw new InvalidDataException("백업 파일 크기 또는 형식을 확인하세요.");
            }

            using (var data = new MemoryStream(file, false))
            using (var reader = new BinaryReader(data, Encoding.UTF8))
            {
                if (!reader.ReadBytes(_backupMagic.Length).SequenceEqual(_backupMagic))
                {
                    throw new InvalidDataException("지원하지 않는 TORUSS 백업 버전입니다.");
                }

                byte mode = reader.ReadByte();
                int iterations = reader.ReadInt32();
                byte[] salt = reader.ReadBytes(16);
                byte[] iv = reader.ReadBytes(16);
                int length = reader.ReadInt32();

                if (mode > 1 || iterations != Iterations || length < 16 || length % 16 != 0 || length > MaximumPlaintext + 16 || file.Length != headerLength + length + 32)
                {
                    throw new InvalidDataException("백업 암호화 매개변수 또는 길이가 올바르지 않습니다.");
                }

                if (mode == 0 && recoveryKey == null || mode == 1 && string.IsNullOrEmpty(password))
                {
                    throw new CryptographicException(mode == 0 ? "이 백업의 복구키 파일을 선택하세요." : "이 백업의 암호를 입력하세요.");
                }

                byte[] keys = mode == 0 ? ValidateKey(recoveryKey) : PasswordKeys(password, salt);

                try
                {
                    byte[] actual;

                    using (var hmac = new HMACSHA256(keys.Skip(32).Take(32).ToArray()))
                    {
                        actual = hmac.ComputeHash(file, 0, file.Length - 32);
                    }

                    int difference = 0;

                    for (int i = 0; i < actual.Length; i++)
                    {
                        difference |= actual[i] ^ file[file.Length - 32 + i];
                    }

                    if (difference != 0)
                    {
                        throw new CryptographicException("암호·복구키가 다르거나 백업이 손상되었습니다. 기존 설정은 유지합니다.");
                    }

                    using (var aes = Aes.Create())
                    {
                        aes.KeySize = 256;
                        aes.Mode = CipherMode.CBC;
                        aes.Padding = PaddingMode.PKCS7;
                        aes.Key = keys.Take(32).ToArray();
                        aes.IV = iv;

                        using (ICryptoTransform decryptor = aes.CreateDecryptor())
                        {
                            return decryptor.TransformFinalBlock(file, headerLength, length);
                        }
                    }
                }
                finally
                {
                    Array.Clear(keys, 0, keys.Length);
                }
            }
        }

        /// <summary>난수 생성기로 지정 길이의 salt·IV·키 재료를 생성한다.</summary>
        private static byte[] Random(int count)
        {
            byte[] bytes = new byte[count];

            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            return bytes;
        }

        /// <summary>복구키 길이를 확인하고 호출자 원본을 변경하지 않는 작업용 사본을 만든다.</summary>
        private static byte[] ValidateKey(byte[] key)
        {
            if (key == null || key.Length != 64)
            {
                throw new CryptographicException("복구키 길이가 올바르지 않습니다.");
            }

            return (byte[])key.Clone();
        }

        /// <summary>사용자 암호와 백업별 salt에서 SHA256 PBKDF2로 서로 다른 암호화·인증 키를 유도한다.</summary>
        private static byte[] PasswordKeys(string password, byte[] salt)
        {
            if (string.IsNullOrEmpty(password) || password.Length < 8 || password.Length > 1024)
            {
                throw new ArgumentException("백업 암호는 8~1,024자로 정하세요.");
            }

            using (var derive = new Rfc2898DeriveBytes(password, salt, Iterations, HashAlgorithmName.SHA256))
            {
                return derive.GetBytes(64);
            }
        }
    }
}
