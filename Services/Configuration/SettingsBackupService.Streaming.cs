using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;
using OpenCvWpfTracking.Services.Communication.CameraServer;

namespace OpenCvWpfTracking.Services.Configuration
{
    public sealed partial class SettingsBackupService
    {
        private const int MaximumStreamingFiles = 100000;
        private static readonly byte[] _archiveMagic = Encoding.ASCII.GetBytes("TORUSS_REI_V35_ASSETS_02");

        /// <summary>백업 후보의 압축 전 자료 용량을 내용 적재 없이 계산한다.</summary>
        public long EstimateBackupBytes(bool includePanoramas)
        {
            return EnumerateAssets(includePanoramas).Sum(x => new FileInfo(x).Length);
        }

        /// <summary>설정은 작은 메모리 사본으로, 큰 운용 자료는 읽기 전용 파일 스트림으로 압축·암호화한다.</summary>
        private void ExportStreaming(string destination, byte[] key, string password, bool includePanoramas,
            Action<string> progress, CancellationToken cancellation, bool overwrite, Action<int> reportPercent)
        {
            if (!IsReady()) throw new InvalidDataException("장비 보호 설정을 먼저 가져오거나 복원하세요.");
            var secure = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (string name in _stores.Where(x => x != "UserSettings"))
                {
                    if (_store.Exists(name)) secure["secure/" + name + ".json"] = Encoding.UTF8.GetBytes(_store.Read(name));
                }

                var settings = CurrentUserSettings();
                secure["secure/UserSettings.json"] = Encoding.UTF8.GetBytes(CameraServerJson.Write(settings));
                secure["secure/Session.json"] = Encoding.UTF8.GetBytes(CameraServerJson.Write(AddressNames().ToDictionary(x => x, x => (object)CameraServerJson.Text(settings, x))));
                string[] paths = EnumerateAssets(includePanoramas).Take(MaximumStreamingFiles + 1).ToArray();

                if (paths.Length + secure.Count > MaximumStreamingFiles)
                    throw new InvalidDataException("백업 자료가 100,000개를 초과합니다. 자료를 나눠 보관하세요.");

                long total = checked(paths.Sum(x => new FileInfo(x).Length) + secure.Values.Sum(x => (long)x.Length));
                EnsureSpace(destination, checked(total + total / 20 + 1048576));
                progress?.Invoke("백업 준비 · 압축 전 " + FormatBytes(total) + " / " + (paths.Length + secure.Count) + "개");
                long completed = 0;
                Action<long> reportCompression = bytes =>
                {
                    completed += bytes;
                    reportPercent?.Invoke(PercentOfBytes(completed, total, 85));
                    progress?.Invoke("백업 중 · " + FormatBytes(completed) + " / " + FormatBytes(total));
                };

                PortableSettingsProtection.WriteStreamingBackup(destination, key, password, output =>
                {
                    using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, true))
                    using (var writer = new BinaryWriter(deflate, Encoding.UTF8, true))
                    {
                        writer.Write(_archiveMagic);
                        writer.Write(paths.Length + secure.Count);

                        foreach (var item in secure)
                        {
                            using (var input = new MemoryStream(item.Value, false))
                                WriteStreamingEntry(writer, item.Key, input, item.Value.LongLength, cancellation,
                                    reportCompression);
                        }

                        foreach (string path in paths)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            EnsureRegularParents(path);

                            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
                            {
                                string relative = "assets/" + path.Substring(_applicationRoot.Length + 1).Replace('\\', '/');
                                WriteStreamingEntry(writer, relative, input, input.Length, cancellation,
                                    reportCompression);
                            }
                        }
                    }

                    progress?.Invoke("암호화 백업 무결성·복호화 대조 중…");
                }, cancellation, overwrite, percent => reportPercent?.Invoke(85 + percent * 14 / 100));
            }
            finally
            {
                ClearFiles(secure);
            }
        }

        /// <summary>운용 자료 후보만 순회하고 링크·장비 원본·로그·캐시 폴더는 제외한다.</summary>
        private IEnumerable<string> EnumerateAssets(bool includePanoramas)
        {
            var folders = new Stack<string>((includePanoramas ? new[] { "Config", "Panoramas" } : new[] { "Config" })
                .Select(x => Path.Combine(_applicationRoot, x)));

            while (folders.Count > 0)
            {
                string folder = folders.Pop();
                if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;

                foreach (string path in Directory.GetFiles(folder))
                {
                    string relative = path.Substring(_applicationRoot.Length + 1).Replace('\\', '/');
                    if (IsAllowedAsset(relative) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                    {
                        ValidatePath("assets/" + relative);
                        yield return path;
                    }
                }

                foreach (string child in Directory.GetDirectories(folder))
                    if (!new[] { "Logs", "Log", "Cache", "Temp", "bin", "obj" }.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase)) folders.Push(child);
            }
        }

        /// <summary>길이가 정해진 한 파일을 순차 복사하고 경로·원본 길이·해시를 함께 기록한다.</summary>
        private static void WriteStreamingEntry(BinaryWriter writer, string name, Stream input, long length,
            CancellationToken cancellation, Action<long> progress)
        {
            ValidatePath(name);
            byte[] path = Encoding.UTF8.GetBytes(name);
            if (path.Length > 4096) throw new InvalidDataException("백업 상대 경로가 너무 깁니다.");
            writer.Write(path.Length);
            writer.Write(path);
            writer.Write(length);
            writer.Flush();

            using (var hash = SHA256.Create())
            {
                CopyExact(input, writer.BaseStream, length, hash, cancellation, progress);
                hash.TransformFinalBlock(new byte[0], 0, 0);
                writer.Write(hash.Hash);
            }
        }

        /// <summary>인증한 백업을 순차 복호화하고 암호화 작업 블록에 저장한 뒤 모든 경로·해시·설정을 검증한다.</summary>
        private SettingsRestorePreview PreviewStreaming(string path, byte[] key, string password,
            Action<string> progress, CancellationToken cancellation, Action<int> reportPercent)
        {
            var cache = new ProtectedBackupCache(Path.Combine(_store.RootDirectory, "BackupPreview"));

            try
            {
                var files = new Dictionary<string, CachedBackupFile>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                progress?.Invoke("백업 인증정보·전체 무결성 확인 중…");

                using (var crypto = PortableSettingsProtection.OpenStreamingBackup(path, key, password, cancellation,
                    percent => reportPercent?.Invoke(Math.Min(99, percent))))
                using (var compressed = new DeflateStream(crypto, CompressionMode.Decompress, true))
                using (var reader = new BinaryReader(compressed, new UTF8Encoding(false, true), true))
                {
                    if (!reader.ReadBytes(_archiveMagic.Length).SequenceEqual(_archiveMagic))
                        throw new InvalidDataException("대용량 백업의 내용 버전이 올바르지 않습니다.");

                    int count = reader.ReadInt32();
                    if (count < 2 || count > MaximumStreamingFiles) throw new InvalidDataException("백업 자료 개수가 올바르지 않습니다.");

                    for (int index = 0; index < count; index++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        int nameLength = reader.ReadInt32();
                        if (nameLength < 1 || nameLength > 4096) throw new InvalidDataException("백업 경로 길이가 올바르지 않습니다.");
                        byte[] nameBytes = reader.ReadBytes(nameLength);
                        if (nameBytes.Length != nameLength) throw new EndOfStreamException();
                        string name = new UTF8Encoding(false, true).GetString(nameBytes);
                        ValidatePath(name);
                        long length = reader.ReadInt64();
                        if (length < 0 || files.ContainsKey(name) || name.StartsWith("secure/") && length > 1048576)
                            throw new InvalidDataException("백업 중복 항목 또는 설정 크기를 확인하세요.");

                        total = checked(total + length);
                        EnsureSpace(cache.DirectoryPath, checked(length + length / 100 + 1048576));
                        var item = cache.Stage(compressed, length, cancellation,
                            n => progress?.Invoke("자료 검증 중 · " + (index + 1) + " / " + count + "개 · " + FormatBytes(total)));
                        byte[] expected = reader.ReadBytes(32);

                        if (expected.Length != 32 || item.Hash != BitConverter.ToString(expected).Replace("-", string.Empty))
                            throw new InvalidDataException("백업 자료의 해시가 일치하지 않습니다.");

                        files.Add(name, item);
                        ValidateStreamingFile(cache, name, item);
                    }

                    if (compressed.ReadByte() != -1) throw new InvalidDataException("백업에 선언하지 않은 자료가 있습니다.");
                    crypto.CopyTo(Stream.Null, 65536);
                }

                if (!files.ContainsKey("secure/Devices.json") || !files.ContainsKey("secure/UserSettings.json"))
                    throw new InvalidDataException("백업 필수 설정이 누락되었습니다.");

                string[] ids = DeviceCatalog.LoadText(ReadSmall(cache, files["secure/Devices.json"]))
                    .Select(x => x.Id).ToArray();
                return new SettingsRestorePreview(cache, files, ids, total);
            }
            catch
            {
                cache.Dispose();
                throw;
            }
        }

        /// <summary>작은 보안 설정은 스키마로, XML 자료는 외부 엔터티 없이 검증한다.</summary>
        private static void ValidateStreamingFile(ProtectedBackupCache cache, string name, CachedBackupFile file)
        {
            if (name == "secure/Devices.json") DeviceCatalog.LoadText(ReadSmall(cache, file));
            else if (name.StartsWith("secure/", StringComparison.Ordinal))
                ValidateSecureObject(Path.GetFileNameWithoutExtension(name), CameraServerJson.Object(CameraServerJson.Read(ReadSmall(cache, file))));

            if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                using (var input = cache.Open(file))
                using (var reader = XmlReader.Create(input, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = checked(file.Length + 1)
                }))
                    while (reader.Read()) { }
            }
        }

        /// <summary>1MB 이하로 검증된 보안 설정만 문자열로 읽는다.</summary>
        private static string ReadSmall(ProtectedBackupCache cache, CachedBackupFile file)
        {
            if (file.Length > 1048576) throw new InvalidDataException("보안 설정 항목이 1MB를 초과합니다.");

            using (var input = cache.Open(file))
            using (var reader = new StreamReader(input, new UTF8Encoding(false, true)))
                return reader.ReadToEnd();
        }

        /// <summary>이전 파일을 블록별 DPAPI 기록으로 보존한 뒤 새 자료를 순차 복원한다.</summary>
        private void RestoreStreaming(SettingsRestorePreview preview, Action<string> progress, CancellationToken cancellation,
            Action<int> reportPercent)
        {
            string journal = Path.Combine(_store.RootDirectory, "RestoreJournal.protected");
            if (File.Exists(journal)) throw new IOException("중단된 복원 기록을 먼저 복구해야 합니다.");
            var rollbackCache = new ProtectedBackupCache(Path.Combine(_store.RootDirectory, "RestoreWork"));
            bool committedJournal = false;

            try
            {
                var rollback = new Dictionary<string, object>();
                long priorBytes = preview.LargeFiles.Keys.Sum(x => File.Exists(Destination(x)) ? new FileInfo(Destination(x)).Length : 0);
                EnsureSpace(rollbackCache.DirectoryPath, checked(priorBytes + priorBytes / 100 + 1048576));
                EnsureSpace(_applicationRoot, checked(preview.TotalBytes + preview.TotalBytes / 100 + 1048576));

                long totalBytes = checked(priorBytes + 2 * preview.TotalBytes);
                long completed = 0;
                Action<long> reportBytes = bytes =>
                {
                    completed += bytes;
                    reportPercent?.Invoke(PercentOfBytes(completed, totalBytes, 99));
                };

                foreach (var item in preview.LargeFiles)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string destination = Destination(item.Key);
                    EnsureRegularParents(destination);
                    progress?.Invoke("기존 설정·자료의 암호화 복구 기록 준비 중…");

                    if (File.Exists(destination))
                    {
                        using (var input = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
                        {
                            var prior = rollbackCache.Stage(input, input.Length, cancellation, reportBytes);
                            rollback[item.Key] = new Dictionary<string, object> { { "token", prior.Token }, { "length", prior.Length }, { "hash", prior.Hash } };
                        }
                    }
                    else rollback[item.Key] = null;
                }

                var record = new Dictionary<string, object>
                {
                    { "format", 2 }, { "root", _applicationRoot }, { "cache", rollbackCache.Id }, { "files", rollback }
                };
                byte[] plain = Encoding.UTF8.GetBytes(StreamingJournalSerializer().Serialize(record));

                try { WriteNewFile(journal, ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser)); }
                finally { Array.Clear(plain, 0, plain.Length); }
                committedJournal = true;

                try
                {
                    int index = 0;

                    foreach (var item in preview.LargeFiles)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        progress?.Invoke("복원 중 · " + (++index) + " / " + preview.FileCount + "개");

                        if (item.Key.StartsWith("secure/", StringComparison.Ordinal))
                        {
                            _store.Write(Path.GetFileNameWithoutExtension(item.Key), ReadSmall(preview.LargeCache, item.Value));
                            reportBytes(item.Value.Length);
                        }
                        else
                        {
                            using (var input = preview.LargeCache.Open(item.Value))
                                AtomicWriteStreaming(Destination(item.Key), input, item.Value.Length, item.Value.Hash, cancellation,
                                    reportBytes);
                        }
                    }

                    progress?.Invoke("복원한 자료의 무결성을 확인하는 중…");

                    foreach (var item in preview.LargeFiles)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        string actual;

                        if (item.Key.StartsWith("secure/", StringComparison.Ordinal))
                        {
                            actual = Hash(Encoding.UTF8.GetBytes(_store.Read(Path.GetFileNameWithoutExtension(item.Key))));
                            reportBytes(item.Value.Length);
                        }
                        else
                        {
                            using (var input = File.OpenRead(Destination(item.Key))) actual = HashStream(input, cancellation, reportBytes);
                        }

                        if (actual != item.Value.Hash) throw new IOException("복원 후 파일 대조에 실패했습니다.");
                    }

                    File.Delete(journal);
                    committedJournal = false;
                    RestartRequired = true;
                }
                catch
                {
                    rollbackCache.KeepFiles();
                    RecoverInterruptedRestore();
                    committedJournal = false;
                    throw;
                }
            }
            finally
            {
                if (committedJournal) rollbackCache.KeepFiles();
                rollbackCache.Dispose();
            }
        }

        /// <summary>복구 기록의 블록 참조를 확인하고 이전 파일을 스트림으로 되돌린다. 실패 시 기록을 유지한다.</summary>
        private void RecoverStreamingRestore(Dictionary<string, object> record)
        {
            var files = CameraServerJson.Object(CameraServerJson.Get(record, "files"));
            if (files.Count > MaximumStreamingFiles) throw new InvalidDataException("복구 항목 수를 확인하세요.");
            var cache = new ProtectedBackupCache(Path.Combine(_store.RootDirectory, "RestoreWork"), CameraServerJson.Text(record, "cache"));

            try
            {
                foreach (var item in files)
                {
                    ValidatePath(item.Key);
                    EnsureRegularParents(Destination(item.Key));

                    if (item.Value != null)
                    {
                        var saved = CameraServerJson.Object(item.Value);
                        var file = new CachedBackupFile(CameraServerJson.Text(saved, "token"),
                            CameraServerValidation.Integral(CameraServerJson.Get(saved, "length")), CameraServerJson.Text(saved, "hash"));
                        using (var input = cache.Open(file))
                            if (HashStream(input, CancellationToken.None) != file.Hash) throw new InvalidDataException("복구 블록 검증에 실패했습니다.");
                    }
                }

                foreach (var item in files)
                {
                    string destination = Destination(item.Key);

                    if (item.Value == null) File.Delete(destination);
                    else
                    {
                        var saved = CameraServerJson.Object(item.Value);
                        var file = new CachedBackupFile(CameraServerJson.Text(saved, "token"),
                            CameraServerValidation.Integral(CameraServerJson.Get(saved, "length")), CameraServerJson.Text(saved, "hash"));
                        using (var input = cache.Open(file))
                            AtomicWriteStreaming(destination, input, file.Length, file.Hash, CancellationToken.None, null);
                    }
                }

                File.Delete(Path.Combine(_store.RootDirectory, "RestoreJournal.protected"));
            }
            catch
            {
                cache.KeepFiles();
                throw;
            }
            finally { cache.Dispose(); }
        }

        /// <summary>현재 파일 옆에 순차 기록·해시 대조한 임시 파일을 만든 뒤 원자적으로 교체한다.</summary>
        private static void AtomicWriteStreaming(string destination, Stream input, long length, string expected,
            CancellationToken cancellation, Action<long> progress)
        {
            EnsureRegularParents(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
                using (var hash = SHA256.Create())
                {
                    CopyExact(input, output, length, hash, cancellation, progress);
                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    if (BitConverter.ToString(hash.Hash).Replace("-", string.Empty) != expected)
                        throw new InvalidDataException("운용 자료 복원 중 해시가 달라졌습니다.");
                    output.Flush(true);
                }

                cancellation.ThrowIfCancellationRequested();
                EnsureRegularParents(destination);
                if (File.Exists(destination)) File.Replace(temporary, destination, null, true);
                else File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        /// <summary>고정 버퍼로 지정 길이만 복사하고 취소·해시·진행 정보를 반영한다.</summary>
        private static void CopyExact(Stream input, Stream output, long length, HashAlgorithm hash,
            CancellationToken cancellation, Action<long> progress)
        {
            byte[] buffer = new byte[65536];

            try
            {
                long remaining = length;

                while (remaining > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int count = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (count == 0) throw new EndOfStreamException("백업 자료가 예상보다 짧습니다.");
                    hash.TransformBlock(buffer, 0, count, buffer, 0);
                    output.Write(buffer, 0, count);
                    remaining -= count;
                    progress?.Invoke(count);
                }
            }
            finally { Array.Clear(buffer, 0, buffer.Length); }
        }

        /// <summary>전체 파일을 메모리에 올리지 않고 순차 SHA-256을 구한다.</summary>
        private static string HashStream(Stream input, CancellationToken cancellation, Action<long> progress = null)
        {
            using (var hash = SHA256.Create())
            {
                byte[] buffer = new byte[65536];

                try
                {
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        hash.TransformBlock(buffer, 0, count, buffer, 0);
                        progress?.Invoke(count);
                    }

                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    return BitConverter.ToString(hash.Hash).Replace("-", string.Empty);
                }
                finally { Array.Clear(buffer, 0, buffer.Length); }
            }
        }

        /// <summary>실제 처리한 바이트를 해당 작업 구간의 진행률로 환산한다.</summary>
        private static int PercentOfBytes(long processed, long total, int maximum)
        {
            return total > 0 ? (int)Math.Min(maximum, processed * (double)maximum / total) : 0;
        }

        /// <summary>지원하는 로컬 드라이브의 여유 공간을 확인한다. UNC는 실제 쓰기 오류로 판단한다.</summary>
        private static void EnsureSpace(string path, long bytes)
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path));
            if (root.StartsWith("\\\\", StringComparison.Ordinal)) return;
            var drive = new DriveInfo(root);

            if (drive.IsReady && drive.AvailableFreeSpace < checked(bytes + 67108864))
                throw new IOException("디스크 여유 공간이 부족합니다. 필요한 자료 " + FormatBytes(bytes) + "와 작업 여유 공간을 확보하세요.");
        }

        /// <summary>개인 경로 없이 자료 크기만 사용자에게 표시한다.</summary>
        private static string FormatBytes(long bytes)
        {
            return bytes >= 1073741824 ? (bytes / 1073741824.0).ToString("F2") + " GB" : (bytes / 1048576.0).ToString("F1") + " MB";
        }

        /// <summary>대용량 원문 대신 작은 경로·블록 메타데이터만 직렬화한다.</summary>
        private static JavaScriptSerializer StreamingJournalSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 33554432, RecursionLimit = 16 };
        }

        /// <summary>다음 시작 시 사용 중인 복구 기록이 없을 때 자신이 만든 암호화 임시 자료만 정리한다.</summary>
        public void CleanupAbandonedBackupWork()
        {
            if (File.Exists(Path.Combine(_store.RootDirectory, "RestoreJournal.protected"))) return;

            foreach (string name in new[] { "BackupPreview", "RestoreWork" })
            {
                string parent = Path.Combine(_store.RootDirectory, name);
                if (!Directory.Exists(parent)) continue;
                EnsureRegularParents(parent);

                foreach (string child in Directory.GetDirectories(parent))
                {
                    string id = Path.GetFileName(child);
                    Guid parsed;

                    if (id.Length == 32 && Guid.TryParseExact(id, "N", out parsed))
                    {
                        using (var cache = new ProtectedBackupCache(parent, id)) { }
                    }
                }
            }
        }
    }
}
