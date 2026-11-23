using System;
using OpenCvWpfTracking.Common;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Threading;
using OpenCvWpfTracking.Services.Communication.CameraServer;

namespace OpenCvWpfTracking.Services.Configuration
{
    /// <summary>장비·직접 입력 주소·카메라 서버·운용 자료를 순차 처리하여 암호화 백업을 만든다.</summary>
    public sealed partial class SettingsBackupService
    {
        private const long MaximumBytes = 134217728;

        private readonly ProtectedSettingsStore _store;

        private readonly string _applicationRoot;

        private static readonly string[] _stores = { "Devices", "Session", "CameraServers", "UserSettings" };

        public static bool RestartRequired { get; private set; }

        /// <summary>시작 단계에서 복원한 설정 적용이 끝났음을 기록하고 새 운용 세션의 저장을 허용한다.</summary>
        public static void CompleteStartup()
        {
            RestartRequired = false;
        }

        /// <summary>보호 저장소와 현재 프로그램의 자료 루트를 받아 백업 범위를 고정한다.</summary>
        public SettingsBackupService(ProtectedSettingsStore store, string applicationRoot)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _applicationRoot = Path.GetFullPath(applicationRoot).TrimEnd(Path.DirectorySeparatorChar);
        }

        /// <summary>현재 장비 설정이 정상 복호화·검증되는지 확인한다. 실패 시 자동 초기화하지 않는다.</summary>
        public bool IsReady()
        {
            try
            {
                DeviceCatalog.LoadText(_store.Read("Devices"));

                foreach (string name in _stores.Skip(1))
                {
                    if (_store.Exists(name))
                    {
                        ValidateSecureObject(name, CameraServerJson.Object(CameraServerJson.Read(_store.Read(name))));
                    }
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>사용자가 지정한 기존 장비 CSV를 검증해 현재 PC 보호 저장소에 저장한다. 원본 파일은 유지한다.</summary>
        public int ImportDeviceCsv(string path)
        {
            return ConfigurationOperationLog.Run("장비 설정 가져오기", () => ImportDeviceCsvCore(path));
        }

        /// <summary>검증한 CSV를 현재 계정의 보호 저장소로 가져온다.</summary>
        private int ImportDeviceCsvCore(string path)
        {
            if (new FileInfo(path).Length > 1048576)
            {
                throw new InvalidDataException("장비 CSV가 1MB 제한을 초과합니다.");
            }

            string text = File.ReadAllText(path, new UTF8Encoding(false, true));
            var devices = DeviceCatalog.LoadText(text.TrimStart('\uFEFF'));
            _store.Write("Devices", text.TrimStart('\uFEFF'));
            RestartRequired = true;

            return devices.Count;
        }

        /// <summary>사용자가 선택한 기존 user.config의 알려진 문자열 설정만 읽어 보호된 복원 대기값으로 보관한다.</summary>
        public void ImportUserSettings(string path)
        {
            ConfigurationOperationLog.Run("사용자 설정 가져오기", () => ImportUserSettingsCore(path));
        }

        /// <summary>검증한 사용자 설정을 보호 복원 경로에 전달한다.</summary>
        private void ImportUserSettingsCore(string path)
        {
            if (new FileInfo(path).Length > 1048576)
            {
                throw new InvalidDataException("사용자 설정 파일이 1MB 제한을 초과합니다.");
            }

            var xml = new XmlDocument { XmlResolver = null };

            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                xml.Load(reader);
            }

            var values = new Dictionary<string, object>();

            foreach (XmlElement element in xml.SelectNodes("/configuration/userSettings/OpenCvWpfTracking.Properties.Settings/setting"))
            {
                string name = element.GetAttribute("name");

                if (Properties.Settings.Default.Properties[name] != null && !values.ContainsKey(name))
                {
                    values.Add(name, element.SelectSingleNode("value")?.InnerText ?? string.Empty);
                }
            }

            if (values.Count == 0)
            {
                throw new InvalidDataException("알려진 REI 사용자 설정 항목이 없습니다.");
            }

            ValidateUserSettings(values);
            var session = _store.Exists("Session")
                ? CameraServerJson.Object(CameraServerJson.Read(_store.Read("Session")))
                : new Dictionary<string, object>();

            foreach (string name in AddressNames())
            {
                if (values.ContainsKey(name))
                {
                    session[name] = values[name];
                }
                else if (!session.ContainsKey(name))
                {
                    session[name] = string.Empty;
                }
            }
            var files = new Dictionary<string, byte[]>
            {
                { "secure/Session.json", Encoding.UTF8.GetBytes(CameraServerJson.Write(session)) },
                { "secure/UserSettings.json", Encoding.UTF8.GetBytes(CameraServerJson.Write(values)) }
            };

            using (var preview = new SettingsRestorePreview(files, new string[0]))
            {
                Restore(preview);
            }
        }

        /// <summary>현재 메모리의 사용자 선택값과 보호 주소를 수집하여 백업에 포함할 문자열 설정을 만든다.</summary>
        public Dictionary<string, object> CurrentUserSettings()
        {
            if (_store.Exists("UserSettings"))
            {
                return CameraServerJson.Object(CameraServerJson.Read(_store.Read("UserSettings")));
            }

            var settings = new Dictionary<string, object>();

            foreach (System.Configuration.SettingsProperty property in Properties.Settings.Default.Properties)
            {
                string value = Convert.ToString(Properties.Settings.Default[property.Name], CultureInfo.InvariantCulture);
                settings[property.Name] = IsAddressSetting(property.Name) ? ReadSessionValue(property.Name, value) : value;
            }

            return settings;
        }

        /// <summary>실행 시 복원 대기 선택값을 적용하고 인증 포함 URL은 user.config에 기록하지 않는다.</summary>
        public void ApplyPendingUserSettings()
        {
            if (!_store.Exists("UserSettings"))
            {
                return;
            }

            var values = CameraServerJson.Object(CameraServerJson.Read(_store.Read("UserSettings")));
            ValidateUserSettings(values);

            foreach (var item in values)
            {
                Properties.Settings.Default[item.Key] = IsAddressSetting(item.Key) ? string.Empty : item.Value;
            }

            Properties.Settings.Default.Save();
            File.Delete(Path.Combine(_store.RootDirectory, "UserSettings.protected"));
        }

        /// <summary>설정과 운용 자료를 작은 버퍼로 순차 압축·암호화하고 검증한 백업만 저장한다.</summary>
        public void Export(string destination, byte[] key, string password, bool includePanoramas,
            Action<string> progress = null, CancellationToken cancellation = default(CancellationToken), bool overwrite = false)
        {
            ConfigurationOperationLog.Run("백업 내보내기", () =>
                ExportStreaming(destination, key, password, includePanoramas, progress, cancellation, overwrite));
        }

        /// <summary>암호화 백업을 검증·복호화하고 대상 장비 수와 자료 목록을 복원 전 확인용으로 반환한다.</summary>
        public SettingsRestorePreview Preview(string path, byte[] key, string password,
            Action<string> progress = null, CancellationToken cancellation = default(CancellationToken))
        {
            return ConfigurationOperationLog.Run("백업 검증·미리보기", () => PreviewCore(path, key, password, progress, cancellation));
        }

        /// <summary>인증이 끝난 백업만 복원 미리보기로 반환한다.</summary>
        private SettingsRestorePreview PreviewCore(string path, byte[] key, string password,
            Action<string> progress, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();

            if (PortableSettingsProtection.IsStreamingBackup(path))
            {
                return PreviewStreaming(path, key, password, progress, cancellation);
            }

            // 구형 01 형식만 이전 메모리/128MB 검사로 읽어 기존 백업과 호환한다.
            if (new FileInfo(path).Length > MaximumBytes + 1024)
            {
                throw new InvalidDataException("백업 파일이 128MB 제한을 초과합니다.");
            }

            byte[] plain = PortableSettingsProtection.Decrypt(File.ReadAllBytes(path), key, password);

            try
            {
                var files = ReadArchive(plain);
                var devices = DeviceCatalog.LoadText(Encoding.UTF8.GetString(files["secure/Devices.json"]));

                return new SettingsRestorePreview(files, devices.Select(x => x.Id).ToArray());
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>검증한 백업을 복원하고 현재 값을 DPAPI 복구 기록으로 보존한다. 실패·중단 시 이전 상태로 되돌린다.</summary>
        public void Restore(SettingsRestorePreview preview, Action<string> progress = null,
            CancellationToken cancellation = default(CancellationToken))
        {
            ConfigurationOperationLog.Run("백업 복원", () => RestoreCore(preview, progress, cancellation));
        }

        /// <summary>검증한 자료를 반영하고 실패·취소 시 보호 복구 기록으로 원복한다.</summary>
        private void RestoreCore(SettingsRestorePreview preview, Action<string> progress, CancellationToken cancellation)
        {
            if (preview?.LargeFiles != null)
            {
                RestoreStreaming(preview, progress, cancellation);
                return;
            }

            if (preview == null || preview.Files == null)
            {
                throw new ArgumentNullException(nameof(preview));
            }

            var rollback = new Dictionary<string, object>();

            foreach (var item in preview.Files)
            {
                string destination = Destination(item.Key);
                EnsureRegularParents(destination);
                rollback[item.Key] = File.Exists(destination) ? Convert.ToBase64String(File.ReadAllBytes(destination)) : null;
            }

            string journal = Path.Combine(_store.RootDirectory, "RestoreJournal.protected");
            Directory.CreateDirectory(_store.RootDirectory);
            byte[] record = Encoding.UTF8.GetBytes(JournalSerializer().Serialize(new Dictionary<string, object>
            {
                { "root", _applicationRoot }, { "files", rollback }
            }));

            try
            {
                WriteNewFile(journal, ProtectedData.Protect(record, null, DataProtectionScope.CurrentUser));
            }
            finally
            {
                Array.Clear(record, 0, record.Length);
            }

            try
            {
                foreach (var item in preview.Files)
                {
                    if (item.Key.StartsWith("secure/", StringComparison.Ordinal))
                    {
                        _store.Write(Path.GetFileNameWithoutExtension(item.Key), Encoding.UTF8.GetString(item.Value));
                    }
                    else
                    {
                        AtomicWrite(Destination(item.Key), item.Value);
                    }
                }

                foreach (var item in preview.Files)
                {
                    byte[] actual = item.Key.StartsWith("secure/", StringComparison.Ordinal)
                        ? Encoding.UTF8.GetBytes(_store.Read(Path.GetFileNameWithoutExtension(item.Key))) : File.ReadAllBytes(Destination(item.Key));

                    try
                    {
                        if (Hash(actual) != Hash(item.Value))
                        {
                            throw new IOException("복원 후 파일 대조에 실패했습니다.");
                        }
                    }
                    finally
                    {
                        Array.Clear(actual, 0, actual.Length);
                    }
                }

                File.Delete(journal);
                RestartRequired = true;
            }
            catch
            {
                RecoverInterruptedRestore();
                throw;
            }
        }

        /// <summary>이전 복원 중 종료된 경우 현재 실행 폴더와 일치하는 DPAPI 기록으로 원복한다.</summary>
        public void RecoverInterruptedRestore()
        {
            if (!File.Exists(Path.Combine(_store.RootDirectory, "RestoreJournal.protected"))) return;

            ConfigurationOperationLog.Run("중단된 복원 원복", () => RecoverInterruptedRestoreCore());
        }

        /// <summary>기록이 남아 있는 미완료 복원의 이전 상태를 복구한다.</summary>
        private void RecoverInterruptedRestoreCore()
        {
            string journal = Path.Combine(_store.RootDirectory, "RestoreJournal.protected");

            if (!File.Exists(journal))
            {
                return;
            }

            if (new FileInfo(journal).Length > MaximumBytes * 2)
            {
                throw new InvalidDataException("복원 복구 기록 크기를 확인하세요.");
            }

            byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(journal), null, DataProtectionScope.CurrentUser);

            try
            {
                var record = CameraServerJson.Object(JournalSerializer().DeserializeObject(Encoding.UTF8.GetString(plain)));

                if (!string.Equals(CameraServerJson.Text(record, "root"), _applicationRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("중단된 복원의 원래 실행 폴더에서 복구해야 합니다.");
                }

                if (record.ContainsKey("format"))
                {
                    if (CameraServerValidation.Integral(CameraServerJson.Get(record, "format")) != 2)
                    {
                        throw new InvalidDataException("지원하지 않는 복구 기록 형식입니다.");
                    }

                    RecoverStreamingRestore(record);
                    return;
                }

                var files = CameraServerJson.Object(CameraServerJson.Get(record, "files"));

                foreach (var item in files)
                {
                    ValidatePath(item.Key);
                    EnsureRegularParents(Destination(item.Key));
                }

                foreach (var item in files)
                {
                    string destination = Destination(item.Key);

                    if (item.Value == null)
                    {
                        File.Delete(destination);
                    }
                    else
                    {
                        AtomicWrite(destination, Convert.FromBase64String((string)item.Value));
                    }
                }

                File.Delete(journal);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>ZIP 중복·경로·개수·확장 크기·해시·장비와 사용자 설정 스키마를 모두 확인한다.</summary>
        private static Dictionary<string, byte[]> ReadArchive(byte[] plain)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            using (var zip = new ZipArchive(new MemoryStream(plain, false), ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > 4096 || zip.Entries.Sum(x => x.Length) > MaximumBytes)
                {
                    throw new InvalidDataException("백업 자료 수 또는 압축 해제 크기 제한을 초과합니다.");
                }

                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (entry.FullName != "manifest.json")
                    {
                        ValidatePath(entry.FullName);
                    }

                    if (files.ContainsKey(entry.FullName) || entry.Length > MaximumBytes)
                    {
                        throw new InvalidDataException("백업 중복 항목 또는 크기 오류입니다.");
                    }

                    using (Stream input = entry.Open())
                    using (var bytes = new MemoryStream())
                    {
                        byte[] buffer = new byte[8192];
                        int count;

                        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (bytes.Length + count > entry.Length)
                            {
                                throw new InvalidDataException("백업 항목 길이가 일치하지 않습니다.");
                            }

                            bytes.Write(buffer, 0, count);
                        }

                        files.Add(entry.FullName, bytes.ToArray());
                    }
                }
            }

            if (!files.ContainsKey("manifest.json") || !files.ContainsKey("secure/Devices.json") || !files.ContainsKey("secure/UserSettings.json"))
            {
                throw new InvalidDataException("백업 필수 설정이 누락되었습니다.");
            }

            var manifest = CameraServerJson.Object(CameraServerJson.Read(Encoding.UTF8.GetString(files["manifest.json"])));

            if (CameraServerValidation.Integral(CameraServerJson.Get(manifest, "version")) != 1)
            {
                throw new InvalidDataException("지원하지 않는 백업 내용 버전입니다.");
            }

            var hashes = CameraServerJson.Object(CameraServerJson.Get(manifest, "files"));
            files.Remove("manifest.json");

            if (hashes.Count != files.Count || files.Any(x => CameraServerJson.Text(hashes, x.Key) != Hash(x.Value)))
            {
                throw new InvalidDataException("백업 파일 목록 또는 해시가 일치하지 않습니다.");
            }

            DeviceCatalog.LoadText(Encoding.UTF8.GetString(files["secure/Devices.json"]));

            foreach (var item in files.Where(x => x.Key.StartsWith("secure/", StringComparison.Ordinal) && x.Key != "secure/Devices.json"))
            {
                var value = CameraServerJson.Object(CameraServerJson.Read(Encoding.UTF8.GetString(item.Value)));

                ValidateSecureObject(Path.GetFileNameWithoutExtension(item.Key), value);
            }

            foreach (var item in files.Where(x => x.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                using (var input = new MemoryStream(item.Value, false))
                using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                {
                    while (reader.Read()) { }
                }
            }

            return files;
        }

        /// <summary>백업 상대 이름을 보호 저장소 또는 현재 프로그램의 운용 자료 경로로 변환한다.</summary>
        private string Destination(string relative)
        {
            ValidatePath(relative);

            return relative.StartsWith("secure/", StringComparison.Ordinal)
                ? Path.Combine(_store.RootDirectory, Path.GetFileNameWithoutExtension(relative) + ".protected")
                : Path.Combine(_applicationRoot, relative.Substring("assets/".Length).Replace('/', Path.DirectorySeparatorChar));
        }

        /// <summary>허용한 보호 설정 이름과 상대 운용 경로만 백업·복원 대상으로 인정한다.</summary>
        private static void ValidatePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Contains("\\") || path.Contains(":") ||
                path.Any(char.IsControl) || path.IndexOfAny(new[] { '*', '?', '<', '>', '|', '"' }) >= 0 ||
                path.Split('/').Any(x => x.Length == 0 || x == "." || x == ".." || x.EndsWith(".") || x.EndsWith(" ") ||
                    System.Text.RegularExpressions.Regex.IsMatch(x, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            {
                throw new InvalidDataException("백업 상대 경로가 올바르지 않습니다.");
            }

            if (_stores.Any(name => path == "secure/" + name + ".json"))
            {
                return;
            }

            if (!path.StartsWith("assets/", StringComparison.Ordinal) || !IsAllowedAsset(path.Substring("assets/".Length)))
            {
                throw new InvalidDataException("허용하지 않은 백업 자료입니다.");
            }
        }

        /// <summary>장비 원본·로그·실행 파일·키를 제외하고 Config와 파노라마의 운용 자료 확장자를 허용한다.</summary>
        private static bool IsAllowedAsset(string relative)
        {
            if (!relative.StartsWith("Config/", StringComparison.Ordinal) && !relative.StartsWith("Panoramas/", StringComparison.Ordinal))
            {
                return false;
            }

            string name = Path.GetFileName(relative);

            if (name.StartsWith("Devices", StringComparison.OrdinalIgnoreCase) || relative.Split('/').Any(x => new[] { "Log", "Logs", "Temp", "Cache" }.Contains(x, StringComparer.OrdinalIgnoreCase)))
            {
                return false;
            }

            return new[] { ".csv", ".tsv", ".xml", ".json", ".png", ".jpg", ".jpeg", ".bmp", ".xlsx" }.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase) ||
                new[] { ".equipment-id", ".device", ".panorama-context" }.Contains(name, StringComparer.Ordinal);
        }

        /// <summary>복원 대상의 기존 부모·파일이 연결 경로이면 거부해 허용 루트 밖 쓰기를 막는다.</summary>
        private static void EnsureRegularParents(string path)
        {
            string current = Path.GetFullPath(path);

            while (!string.IsNullOrEmpty(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("연결 폴더 또는 연결 파일에는 복원하지 않습니다.");
                }

                current = Path.GetDirectoryName(current);
            }
        }

        /// <summary>검증한 파일을 같은 폴더의 임시 파일을 거쳐 교체한다.</summary>
        private static void AtomicWrite(string path, byte[] content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllBytes(temp, content);

                if (File.Exists(path))
                {
                    File.Replace(temp, path, null, true);
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        /// <summary>기존 파일을 덮어쓰지 않고 암호화된 최종 파일을 새로 저장한다.</summary>
        private static void WriteNewFile(string path, byte[] content)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(content, 0, content.Length);
                    output.Flush(true);
                }

                File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        /// <summary>크기가 제한된 복구 기록의 Base64 파일 자료를 직렬화하는 전용 JSON 처리기를 만든다.</summary>
        private static System.Web.Script.Serialization.JavaScriptSerializer JournalSerializer()
        {
            return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 402653184, RecursionLimit = 16 };
        }

        /// <summary>대조용 SHA-256을 구하며 원문 자료를 로그에 전달하지 않는다.</summary>
        private static string Hash(byte[] value)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(value)).Replace("-", string.Empty);
            }
        }

        /// <summary>파일 내용 사본을 작업 완료 후 지운다.</summary>
        private static void ClearFiles(Dictionary<string, byte[]> files)
        {
            foreach (byte[] value in files.Values)
            {
                Array.Clear(value, 0, value.Length);
            }
        }

        /// <summary>직접 입력 영상 주소를 보호 저장소에서 읽는다.</summary>
        private string ReadSessionValue(string name, string fallback)
        {
            return _store.Exists("Session") ? CameraServerJson.Text(CameraServerJson.Object(CameraServerJson.Read(_store.Read("Session"))), name) : fallback;
        }

        /// <summary>사용자 설정은 현재 프로그램이 아는 문자열 항목만 허용하고 URL은 RTSP 형식을 검사한다.</summary>
        private static void ValidateUserSettings(Dictionary<string, object> values)
        {
            foreach (var item in values)
            {
                if (Properties.Settings.Default.Properties[item.Key] == null || !(item.Value is string) || ((string)item.Value).Length > 8192)
                {
                    throw new InvalidDataException("사용자 설정의 이름·형식·길이를 확인하세요.");
                }

                Uri uri;
                string value = (string)item.Value;

                if (IsAddressSetting(item.Key) && value.Length != 0 && (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                    (uri.Scheme != "rtsp" && uri.Scheme != "rtsps") || string.IsNullOrEmpty(uri.Host) || uri.Fragment.Length != 0))
                {
                    throw new InvalidDataException("사용자 영상 주소 형식을 확인하세요.");
                }
            }
        }

        /// <summary>영상 주소를 저장하는 네 항목을 구분한다.</summary>
        private static bool IsAddressSetting(string name)
        {
            return name == "SavedEoRtspUrl" || name == "SavedIrRtspUrl" || name == "SavedAiEoRtspUrl" || name == "SavedAiIrRtspUrl";
        }

        /// <summary>영상 주소를 보호하는 네 설정 이름을 반환한다.</summary>
        private static string[] AddressNames()
        {
            return new[] { "SavedEoRtspUrl", "SavedIrRtspUrl", "SavedAiEoRtspUrl", "SavedAiIrRtspUrl" };
        }

        /// <summary>복원할 보호 JSON의 종류별 항목·형식을 확인해 잘못된 값을 빈 기본값으로 바꾸지 않는다.</summary>
        private static void ValidateSecureObject(string name, Dictionary<string, object> value)
        {
            if (name == "UserSettings")
            {
                ValidateUserSettings(value);
            }
            else if (name == "Session")
            {
                if (value.Count != 4 || AddressNames().Any(x => !value.ContainsKey(x)))
                {
                    throw new InvalidDataException("영상 주소 보호 설정 네 항목을 확인하세요.");
                }

                ValidateUserSettings(value);
            }
            else if (name == "CameraServers")
            {
                if (value.Count > 512)
                {
                    throw new InvalidDataException("카메라 서버 연결 설정 수가 제한을 초과합니다.");
                }

                foreach (var item in value)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(item.Key, @"^[A-Za-z0-9_-]{1,128}\|(EO|IR)$"))
                    {
                        throw new InvalidDataException("카메라 서버의 장비 ID·채널을 확인하세요.");
                    }

                    var profile = CameraServerJson.Object(item.Value);

                    if (profile.Count != 4 || new[] { "address", "user", "password", "uuid" }.Any(x => !profile.ContainsKey(x) || !(profile[x] is string) || ((string)profile[x]).Length > 8192))
                    {
                        throw new InvalidDataException("카메라 서버 보호 설정의 필드·형식을 확인하세요.");
                    }

                    CameraServerClient.ValidateOrigin(CameraServerJson.Text(profile, "address"));

                    if (string.IsNullOrWhiteSpace(CameraServerJson.Text(profile, "uuid")))
                    {
                        throw new InvalidDataException("카메라 서버 UUID가 누락되었습니다.");
                    }
                }
            }
        }
    }

    /// <summary>복원 전 장비 ID·자료 수 확인에 사용하며 폐기 시 메모리의 파일 사본을 지운다.</summary>
    public sealed class SettingsRestorePreview : IDisposable
    {
        internal Dictionary<string, byte[]> Files { get; private set; }

        public string[] DeviceIds { get; }

        internal ProtectedBackupCache LargeCache { get; private set; }

        internal Dictionary<string, CachedBackupFile> LargeFiles { get; private set; }

        public long TotalBytes { get; }

        public int FileCount => LargeFiles?.Count ?? Files?.Count ?? 0;

        /// <summary>인증·검증한 대용량 작업 블록과 장비 정보를 복원 확인용으로 보관한다.</summary>
        internal SettingsRestorePreview(ProtectedBackupCache cache, Dictionary<string, CachedBackupFile> files,
            string[] deviceIds, long totalBytes)
        {
            LargeCache = cache;
            LargeFiles = files;
            DeviceIds = deviceIds;
            TotalBytes = totalBytes;
        }

        /// <summary>검증한 파일 자료와 고정 장비 ID 목록을 복원 미리보기에 연결한다.</summary>
        internal SettingsRestorePreview(Dictionary<string, byte[]> files, string[] deviceIds)
        {
            Files = files;
            DeviceIds = deviceIds;
            TotalBytes = files.Values.Sum(x => (long)x.Length);
        }

        /// <summary>복원 또는 취소 후 평문 자료의 작업용 사본을 해제한다.</summary>
        public void Dispose()
        {
            LargeCache?.Dispose();
            LargeCache = null;
            LargeFiles = null;

            if (Files != null)
            {
                foreach (byte[] file in Files.Values)
                {
                    Array.Clear(file, 0, file.Length);
                }

                Files = null;
            }
        }
    }
}
