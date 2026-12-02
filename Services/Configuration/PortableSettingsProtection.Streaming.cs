using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using OpenCvWpfTracking.Common;

namespace OpenCvWpfTracking.Services.Configuration
{
    public static partial class PortableSettingsProtection
    {
        private static readonly byte[] _streamMagic = Encoding.ASCII.GetBytes("TORUSS35BACKUP02");

        /// <summary>고정 길이 헤더의 형식과 보호 방식만 읽는다. 진위·암호 검증은 Preview의 HMAC 검사에서 수행한다.</summary>
        public static bool RequiresPassword(string path)
        {
            using (var input = File.OpenRead(path))
            using (var reader = new BinaryReader(input, Encoding.UTF8))
            {
                byte[] magic = reader.ReadBytes(_backupMagic.Length);
                bool streaming = magic.SequenceEqual(_streamMagic);

                if (!streaming && !magic.SequenceEqual(_backupMagic))
                {
                    throw new InvalidDataException("지원하지 않는 TORUSS 백업 버전입니다.");
                }

                byte mode = reader.ReadByte();
                int iterations = reader.ReadInt32();
                byte[] salt = reader.ReadBytes(16);
                byte[] iv = reader.ReadBytes(16);
                long length = streaming ? reader.ReadInt64() : reader.ReadInt32();

                if (mode > 1 || iterations != Iterations || salt.Length != 16 || iv.Length != 16 ||
                    length < 16 || length % 16 != 0 || length != input.Length - input.Position - 32 ||
                    !streaming && input.Length > MaximumPlaintext + 1024)
                {
                    throw new InvalidDataException("백업 길이 또는 암호화 매개변수가 올바르지 않습니다.");
                }

                return mode == 1;
            }
        }

        /// <summary>파일의 식별자만 읽어 대용량 스트림 백업인지 확인한다. 인증은 복호화 진입점에서 수행한다.</summary>
        public static bool IsStreamingBackup(string path)
        {
            using (var input = File.OpenRead(path))
            {
                var bytes = new byte[_streamMagic.Length];
                return input.Read(bytes, 0, bytes.Length) == bytes.Length && bytes.SequenceEqual(_streamMagic);
            }
        }

        /// <summary>입력 콜백의 자료를 직접 암호화 파일에 쓰고 HMAC 및 복호화 대조 후 새 백업으로 확정한다.</summary>
        public static void WriteStreamingBackup(string destination, byte[] recoveryKey, string password,
            Action<Stream> writePlaintext, CancellationToken cancellationToken = default(CancellationToken), bool overwrite = false,
            Action<int> reportVerificationPercent = null)
        {
            destination = Path.GetFullPath(destination);
            var original = new FileInfo(destination);
            original.Refresh();
            bool existed = original.Exists;
            long originalLength = existed ? original.Length : 0;
            DateTime originalTime = existed ? original.LastWriteTimeUtc : DateTime.MinValue;

            if (existed && !overwrite)
            {
                throw new IOException("기존 백업 교체 확인이 필요합니다.");
            }

            if (Directory.Exists(destination)) throw new IOException("저장 대상이 폴더입니다.");

            if (existed)
            {
                if ((original.Attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                    throw new UnauthorizedAccessException("읽기 전용 또는 링크 파일은 교체할 수 없습니다.");

                // 쓰기 권한·공유 잠금을 먼저 확인한다. 기존 내용을 변경하지 않는다.
                using (var probe = new FileStream(destination, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { }
            }

            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool passwordMode = recoveryKey == null;
            byte[] salt = Random(16);
            byte[] iv = Random(16);
            byte[] keys = passwordMode ? PasswordKeys(password, salt) : ValidateKey(recoveryKey);
            byte[] expected = null;

            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536))
                {
                    using (var header = new BinaryWriter(output, Encoding.UTF8, true))
                    {
                        header.Write(_streamMagic);
                        header.Write((byte)(passwordMode ? 1 : 0));
                        header.Write(Iterations);
                        header.Write(salt);
                        header.Write(iv);
                        header.Write((long)0);
                    }

                    long headerLength = output.Position;

                    using (var aes = Aes.Create())
                    using (var hash = SHA256.Create())
                    {
                        aes.KeySize = 256;
                        aes.Mode = CipherMode.CBC;
                        aes.Padding = PaddingMode.PKCS7;
                        aes.Key = keys.Take(32).ToArray();
                        aes.IV = iv;

                        using (var crypto = new CryptoStream(output, aes.CreateEncryptor(), CryptoStreamMode.Write, true))
                        using (var measured = new HashingWriteStream(crypto, hash, cancellationToken))
                        {
                            writePlaintext(measured);
                            hash.TransformFinalBlock(new byte[0], 0, 0);
                            expected = (byte[])hash.Hash.Clone();
                            crypto.FlushFinalBlock();
                        }
                    }

                    long encryptedLength = output.Length - headerLength;
                    output.Position = headerLength - 8;

                    using (var header = new BinaryWriter(output, Encoding.UTF8, true))
                    {
                        header.Write(encryptedLength);
                    }

                    output.Position = 0;

                    using (var mac = new HMACSHA256(keys.Skip(32).ToArray()))
                    using (var bounded = new LimitedReadStream(output, output.Length, true, cancellationToken,
                        (processed, total) => reportVerificationPercent?.Invoke((int)(processed * 35.0 / total))))
                    {
                        byte[] tag = mac.ComputeHash(bounded);
                        output.Position = output.Length;
                        output.Write(tag, 0, tag.Length);
                    }

                    output.Flush(true);
                }

                // 최종 파일 확정 전에 같은 임시 파일을 인증·복호화하여 처음 쓴 스트림과 대조한다.
                using (var check = OpenStreamingBackup(temporary, recoveryKey, password, cancellationToken,
                    percent => reportVerificationPercent?.Invoke(35 + percent * 65 / 100)))
                using (var hash = SHA256.Create())
                {
                    if (!Equal(hash.ComputeHash(check), expected))
                    {
                        throw new CryptographicException("백업 복호화 대조에 실패했습니다.");
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (existed)
                {
                    var current = new FileInfo(destination);
                    if (!current.Exists || current.Length != originalLength || current.LastWriteTimeUtc != originalTime)
                        throw new IOException("백업 생성 중 저장 대상이 변경됐습니다. 다시 확인하세요.");

                    // 삭제 후 이동하지 않는다. 같은 폴더의 검증된 파일만 OS 교체 연산으로 확정한다.
                    File.Replace(temporary, destination, null);
                    ConfigurationOperationLog.State("백업 저장", "기존 파일 교체 완료");
                }
                else
                {
                    File.Move(temporary, destination);
                }
            }
            finally
            {
                Array.Clear(keys, 0, keys.Length);

                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { ConfigurationOperationLog.State("백업 정리", "암호화 임시 파일 정리 재확인 필요"); }
                    catch (UnauthorizedAccessException) { ConfigurationOperationLog.State("백업 정리", "암호화 임시 파일 정리 권한 확인 필요"); }
                }
            }
        }

        /// <summary>전체 HMAC을 먼저 확인한 같은 읽기 전용 핸들에서 암호화 본문만 복호화하는 스트림을 반환한다.</summary>
        public static Stream OpenStreamingBackup(string path, byte[] recoveryKey, string password,
            CancellationToken cancellationToken = default(CancellationToken), Action<int> reportPercent = null)
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            byte[] keys = null;

            try
            {
                using (var reader = new BinaryReader(file, Encoding.UTF8, true))
                {
                    if (!reader.ReadBytes(_streamMagic.Length).SequenceEqual(_streamMagic))
                    {
                        throw new InvalidDataException("지원하지 않는 대용량 백업 형식입니다.");
                    }

                    byte mode = reader.ReadByte();
                    int iterations = reader.ReadInt32();
                    byte[] salt = reader.ReadBytes(16);
                    byte[] iv = reader.ReadBytes(16);
                    long length = reader.ReadInt64();
                    long headerLength = file.Position;

                    if (mode > 1 || iterations != Iterations || salt.Length != 16 || iv.Length != 16 ||
                        length < 16 || length % 16 != 0 || length != file.Length - headerLength - 32)
                    {
                        throw new InvalidDataException("백업 길이 또는 암호화 매개변수가 올바르지 않습니다.");
                    }

                    if (mode == 0 && recoveryKey == null || mode == 1 && string.IsNullOrEmpty(password))
                    {
                        throw new CryptographicException(mode == 0 ? "이 백업의 복구키 파일을 선택하세요." : "이 백업의 암호를 입력하세요.");
                    }

                    keys = mode == 0 ? ValidateKey(recoveryKey) : PasswordKeys(password, salt);
                    file.Position = 0;
                    byte[] actual;

                    using (var mac = new HMACSHA256(keys.Skip(32).ToArray()))
                    using (var bounded = new LimitedReadStream(file, file.Length - 32, true, cancellationToken,
                        (processed, total) => reportPercent?.Invoke((int)(processed * 50.0 / total))))
                    {
                        actual = mac.ComputeHash(bounded);
                    }

                    byte[] supplied = reader.ReadBytes(32);

                    if (!Equal(actual, supplied))
                    {
                        throw new CryptographicException("암호·복구키가 다르거나 백업이 손상되었습니다. 기존 설정은 유지합니다.");
                    }

                    file.Position = headerLength;

                    using (var aes = Aes.Create())
                    {
                        aes.KeySize = 256;
                        aes.Mode = CipherMode.CBC;
                        aes.Padding = PaddingMode.PKCS7;
                        aes.Key = keys.Take(32).ToArray();
                        aes.IV = iv;
                        var result = new AuthenticatedReadStream(new CryptoStream(
                            new LimitedReadStream(file, length, false, cancellationToken,
                                (processed, total) => reportPercent?.Invoke(50 + (int)(processed * 50.0 / total))),
                            aes.CreateDecryptor(), CryptoStreamMode.Read), file);
                        file = null;
                        return result;
                    }
                }
            }
            finally
            {
                if (keys != null)
                {
                    Array.Clear(keys, 0, keys.Length);
                }

                file?.Dispose();
            }
        }

        /// <summary>동일 길이의 인증값을 모든 바이트까지 비교한다.</summary>
        private static bool Equal(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            int difference = 0;

            for (int i = 0; i < left.Length; i++)
            {
                difference |= left[i] ^ right[i];
            }

            return difference == 0;
        }

        /// <summary>취소·검증 실패로 읽기를 중단할 때 .NET Framework의 정리 중 패딩 예외가 원래 오류를 가리지 않게 한다.</summary>
        private sealed class AuthenticatedReadStream : Stream
        {
            private readonly Stream _crypto;
            private readonly Stream _file;
            private bool _completed;

            /// <summary>HMAC을 확인한 복호화 스트림의 소유권을 받는다.</summary>
            internal AuthenticatedReadStream(Stream crypto, Stream file) { _crypto = crypto; _file = file; }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            /// <summary>읽기 중의 실제 패딩·파일 오류는 전달하고 정상 끝까지 읽었는지 기록한다.</summary>
            public override int Read(byte[] buffer, int offset, int count)
            {
                int read = _crypto.Read(buffer, offset, count);
                if (count > 0 && read == 0) _completed = true;
                return read;
            }

            /// <summary>완료 전 정리에서만 중복 패딩 예외를 억제한다. 읽기 중 발생한 예외는 억제하지 않는다.</summary>
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    try { _crypto.Dispose(); }
                    catch (CryptographicException) when (!_completed) { }
                    finally { _file.Dispose(); }
                }

                base.Dispose(disposing);
            }

            /// <summary>읽기 스트림은 출력 버퍼가 없다.</summary>
            public override void Flush() { }

            /// <summary>읽기 전용 스트림의 쓰기를 거부한다.</summary>
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            /// <summary>순차 복호화 스트림의 위치 이동을 거부한다.</summary>
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }

            /// <summary>순차 읽기 스트림의 길이 변경을 거부한다.</summary>
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }

        /// <summary>호출자가 쓰는 바이트만 순차 해시에 반영하고 암호화 스트림으로 전달한다.</summary>
        private sealed class HashingWriteStream : Stream
        {
            private readonly Stream _output;
            private readonly HashAlgorithm _hash;
            private readonly CancellationToken _cancellation;

            /// <summary>대상 스트림과 해시·취소 토큰을 받아 소유권을 호출자에게 유지한다.</summary>
            public HashingWriteStream(Stream output, HashAlgorithm hash, CancellationToken cancellation)
            {
                _output = output;
                _hash = hash;
                _cancellation = cancellation;
            }

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            /// <summary>쓰기 전 취소를 확인하고 같은 바이트를 해시와 출력에 반영한다.</summary>
            public override void Write(byte[] buffer, int offset, int count)
            {
                _cancellation.ThrowIfCancellationRequested();
                _hash.TransformBlock(buffer, offset, count, buffer, offset);
                _output.Write(buffer, offset, count);
            }

            /// <summary>아래 출력 버퍼를 비운다.</summary>
            public override void Flush() { _output.Flush(); }

            /// <summary>쓰기 전용 스트림이므로 읽기 요청을 거부한다.</summary>
            public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            /// <summary>순차 스트림의 위치 이동을 거부한다.</summary>
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }

            /// <summary>순차 스트림의 길이 변경을 거부한다.</summary>
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }

        /// <summary>지정 길이까지만 읽어 인증 태그가 암호화 본문에 섞이지 않게 한다.</summary>
        private sealed class LimitedReadStream : Stream
        {
            private readonly Stream _input;
            private readonly bool _leaveOpen;
            private readonly CancellationToken _cancellation;
            private readonly long _length;

            private readonly Action<long, long> _reportRead;

            private long _remaining;

            /// <summary>읽기 범위와 스트림 소유권, 취소 토큰을 지정한다.</summary>
            public LimitedReadStream(Stream input, long count, bool leaveOpen, CancellationToken cancellation,
                Action<long, long> reportRead = null)
            {
                _input = input;
                _remaining = count;
                _length = count;
                _reportRead = reportRead;
                _leaveOpen = leaveOpen;
                _cancellation = cancellation;
            }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            /// <summary>남은 길이 안에서 읽으며 예정보다 짧은 파일과 취소를 즉시 알린다.</summary>
            public override int Read(byte[] buffer, int offset, int count)
            {
                _cancellation.ThrowIfCancellationRequested();

                if (count == 0 || _remaining == 0)
                {
                    return 0;
                }

                int read = _input.Read(buffer, offset, (int)Math.Min(count, _remaining));

                if (read == 0)
                {
                    throw new EndOfStreamException("백업 본문이 중간에 끝났습니다.");
                }

                _remaining -= read;
                _reportRead?.Invoke(_length - _remaining, _length);
                return read;
            }

            /// <summary>소유한 입력 핸들만 닫는다.</summary>
            protected override void Dispose(bool disposing)
            {
                if (disposing && !_leaveOpen)
                {
                    _input.Dispose();
                }

                base.Dispose(disposing);
            }

            /// <summary>읽기 전용 스트림은 비울 출력이 없다.</summary>
            public override void Flush() { }

            /// <summary>읽기 전용 스트림의 쓰기를 거부한다.</summary>
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            /// <summary>제한된 순차 읽기 스트림의 위치 이동을 거부한다.</summary>
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }

            /// <summary>제한된 읽기 스트림의 길이 변경을 거부한다.</summary>
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }
    }
}
