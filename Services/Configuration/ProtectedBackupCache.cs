using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OpenCvWpfTracking.Services.Configuration
{
    /// <summary>큰 복원 자료를 1MB 단위 DPAPI 블록으로 보관하여 평문 임시 파일과 전체 메모리 적재를 피한다.</summary>
    internal sealed class ProtectedBackupCache : IDisposable
    {
        internal const int BlockSize = 1048576;

        private readonly string _parent;
        private bool _keep;
        private int _next;

        internal string Id { get; }

        internal string DirectoryPath { get; }

        /// <summary>지정 저장소의 GUID 작업 폴더를 새로 만들거나 복구 기록에 있는 폴더를 연다.</summary>
        internal ProtectedBackupCache(string parent, string id = null)
        {
            _parent = Path.GetFullPath(parent);
            Id = id ?? Guid.NewGuid().ToString("N");
            Guid parsed;

            if (Id.Length != 32 || !Guid.TryParseExact(Id, "N", out parsed))
            {
                throw new InvalidDataException("백업 작업 폴더 식별자가 올바르지 않습니다.");
            }

            DirectoryPath = Path.Combine(_parent, Id);
            CheckParents(DirectoryPath);

            if (id == null)
            {
                Directory.CreateDirectory(DirectoryPath);
            }
            else if (!Directory.Exists(DirectoryPath))
            {
                throw new IOException("중단된 복원의 암호화 작업 자료가 없습니다.");
            }
        }

        /// <summary>입력의 지정 길이를 블록별로 보호 저장하고 원본 전체의 해시와 크기를 반환한다.</summary>
        internal CachedBackupFile Stage(Stream input, long length, CancellationToken cancellation,
            Action<long> progress = null)
        {
            if (length < 0)
            {
                throw new InvalidDataException("백업 항목 길이가 올바르지 않습니다.");
            }

            string token = (_next++).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
            string folder = Path.Combine(DirectoryPath, token);
            CheckParents(folder);
            Directory.CreateDirectory(folder);
            byte[] buffer = new byte[BlockSize];
            long remaining = length;
            int block = 0;

            try
            {
                using (var hash = SHA256.Create())
                {
                    while (remaining > 0)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        int count = (int)Math.Min(BlockSize, remaining);
                        int offset = 0;

                        while (offset < count)
                        {
                            int read = input.Read(buffer, offset, count - offset);

                            if (read == 0)
                            {
                                throw new EndOfStreamException("복원 자료가 선언한 길이보다 짧습니다.");
                            }

                            offset += read;
                        }

                        hash.TransformBlock(buffer, 0, count, buffer, 0);
                        byte[] plain = count == buffer.Length ? buffer : new byte[count];

                        if (!ReferenceEquals(plain, buffer))
                        {
                            Buffer.BlockCopy(buffer, 0, plain, 0, count);
                        }

                        byte[] encrypted = null;

                        try
                        {
                            encrypted = ProtectedData.Protect(plain, Entropy(token, block), DataProtectionScope.CurrentUser);
                            File.WriteAllBytes(Path.Combine(folder, block.ToString("D8") + ".protected"), encrypted);
                        }
                        finally
                        {
                            if (encrypted != null) Array.Clear(encrypted, 0, encrypted.Length);
                            if (!ReferenceEquals(plain, buffer)) Array.Clear(plain, 0, plain.Length);
                        }

                        remaining -= count;
                        block++;
                        progress?.Invoke(count);
                    }

                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    return new CachedBackupFile(token, length, BitConverter.ToString(hash.Hash).Replace("-", string.Empty));
                }
            }
            finally
            {
                Array.Clear(buffer, 0, buffer.Length);
            }
        }

        /// <summary>복원 자료를 한 블록씩 자동 복호화하는 읽기 스트림을 만든다.</summary>
        internal Stream Open(CachedBackupFile file)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(file.Token, "^[0-9]{8}$") || file.Length < 0)
            {
                throw new InvalidDataException("복구 블록 식별자가 올바르지 않습니다.");
            }

            return new BlockReader(this, file);
        }

        /// <summary>복원 실패 기록이 참조하는 자료는 창을 닫아도 삭제하지 않는다.</summary>
        internal void KeepFiles() { _keep = true; }

        /// <summary>블록 위치를 DPAPI 추가 자료에 묶어 다른 파일·순서로 바꾼 블록을 거부한다.</summary>
        private byte[] Entropy(string token, int block)
        {
            return Encoding.UTF8.GetBytes("TORUSS35CACHE/" + Id + "/" + token + "/" + block.ToString("D8"));
        }

        /// <summary>파일과 상위 폴더가 연결 경로가 아닌지 확인한다.</summary>
        private static void CheckParents(string path)
        {
            for (string current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("연결 경로에는 백업 작업 자료를 저장하지 않습니다.");
                }
            }
        }

        /// <summary>자신이 생성한 GUID 작업 폴더만 확인 후 삭제한다. 복구 대기 자료는 유지한다.</summary>
        public void Dispose()
        {
            if (!_keep && Directory.Exists(DirectoryPath))
            {
                if (!DirectoryPath.StartsWith(_parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException("작업 폴더의 범위를 확인하세요.");
                }

                CheckParents(DirectoryPath);
                Directory.Delete(DirectoryPath, true);
            }
        }

        /// <summary>암호화 작업 블록을 순서대로 읽으며 한 블록의 평문만 메모리에 유지한다.</summary>
        private sealed class BlockReader : Stream
        {
            private readonly ProtectedBackupCache _owner;
            private readonly CachedBackupFile _file;
            private byte[] _buffer;
            private int _offset;
            private int _block;
            private long _position;

            /// <summary>작업 캐시와 검증할 파일 메타데이터를 연결한다.</summary>
            internal BlockReader(ProtectedBackupCache owner, CachedBackupFile file)
            {
                _owner = owner;
                _file = file;
            }

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => _file.Length;

            public override long Position { get => _position; set => throw new NotSupportedException(); }

            /// <summary>현재 블록을 소진하면 다음 블록만 복호화하여 요청 길이만큼 반환한다.</summary>
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (count == 0 || _position == _file.Length) return 0;

                if (_buffer == null || _offset == _buffer.Length)
                {
                    if (_buffer != null) Array.Clear(_buffer, 0, _buffer.Length);
                    string path = Path.Combine(_owner.DirectoryPath, _file.Token, _block.ToString("D8") + ".protected");
                    CheckParents(path);

                    if (new FileInfo(path).Length > BlockSize + 8192)
                    {
                        throw new InvalidDataException("작업 블록 크기가 올바르지 않습니다.");
                    }

                    byte[] encrypted = File.ReadAllBytes(path);

                    try
                    {
                        _buffer = ProtectedData.Unprotect(encrypted, _owner.Entropy(_file.Token, _block), DataProtectionScope.CurrentUser);
                    }
                    finally
                    {
                        Array.Clear(encrypted, 0, encrypted.Length);
                    }

                    if (_buffer.Length != Math.Min(BlockSize, _file.Length - _position))
                    {
                        throw new InvalidDataException("작업 블록의 원본 길이가 일치하지 않습니다.");
                    }

                    _block++;
                    _offset = 0;
                }

                int copied = Math.Min(count, _buffer.Length - _offset);
                Buffer.BlockCopy(_buffer, _offset, buffer, offset, copied);
                _offset += copied;
                _position += copied;
                return copied;
            }

            /// <summary>마지막 평문 블록을 지우고 읽기 자원을 해제한다.</summary>
            protected override void Dispose(bool disposing)
            {
                if (_buffer != null) Array.Clear(_buffer, 0, _buffer.Length);
                base.Dispose(disposing);
            }

            /// <summary>읽기 전용 캐시는 출력 버퍼가 없다.</summary>
            public override void Flush() { }

            /// <summary>캐시 읽기 스트림의 쓰기를 거부한다.</summary>
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            /// <summary>암호화 블록은 순서대로만 읽는다.</summary>
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }

            /// <summary>읽기 스트림의 길이 변경을 거부한다.</summary>
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }
    }

    /// <summary>평문 내용 대신 작업 블록 식별자·길이·해시만 보관한다.</summary>
    internal sealed class CachedBackupFile
    {
        internal string Token { get; }

        internal long Length { get; }

        internal string Hash { get; }

        /// <summary>자료 블록의 위치와 검증할 원본 정보를 저장한다.</summary>
        internal CachedBackupFile(string token, long length, string hash)
        {
            Token = token;
            Length = length;
            Hash = hash;
        }
    }
}
