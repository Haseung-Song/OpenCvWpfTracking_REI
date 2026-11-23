using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using OpenCvWpfTracking.Services.Communication.CameraServer;

namespace OpenCvWpfTracking.Services.Configuration
{
    /// <summary>현재 Windows 계정의 장비 설정을 DPAPI로 보호하며 평문 임시 파일을 만들지 않는다.</summary>
    public sealed class ProtectedSettingsStore
    {
        private static readonly byte[] _purpose = Encoding.UTF8.GetBytes("TORUSS.REI.V35.RTSP.Config.20261120");

        private static readonly object _gate = new object();

        private readonly string _root;

        public static ProtectedSettingsStore Current { get; } = new ProtectedSettingsStore(CurrentRoot());

        public string RootDirectory => _root;

        /// <summary>보호 저장소 경로가 첫 실제 접근 전에만 초기화되도록 해 격리 시험 경로를 확정한다.</summary>
        static ProtectedSettingsStore()
        {
        }

        /// <summary>프로그램은 계정별 경로를 사용하고 모의 시험 실행기는 프로세스 내부에서만 격리 경로를 지정한다.</summary>
        private static string CurrentRoot()
        {
            return AppDomain.CurrentDomain.GetData("TORUSS.ProtectedConfiguration.Root") as string ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TORUSS", "REI", "V35_RTSP_Config");
        }

        /// <summary>보호 설정 저장 폴더를 입력받아 절대 경로로 정규화한다.</summary>
        public ProtectedSettingsStore(string root)
        {
            _root = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));
        }

        /// <summary>지정 설정 파일의 존재를 확인하며 복호화 실패를 미생성 상태로 취급하지 않는다.</summary>
        public bool Exists(string name)
        {
            return File.Exists(PathFor(name));
        }

        /// <summary>읽기 전 파일 크기와 DPAPI 무결성을 확인하고 메모리에서 UTF-8 설정을 반환한다.</summary>
        public string Read(string name)
        {
            lock (_gate)
            {
                string path = PathFor(name);

                if (new FileInfo(path).Length > 16777216)
                {
                    throw new InvalidDataException("보호 설정 크기가 제한을 초과합니다.");
                }

                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(path), _purpose, DataProtectionScope.CurrentUser);

                try
                {
                    return new UTF8Encoding(false, true).GetString(plain);
                }
                finally
                {
                    Array.Clear(plain, 0, plain.Length);
                }
            }
        }

        /// <summary>보호 설정을 암호화된 임시 파일로 기록·재검증한 뒤 원자적으로 교체한다. 이전 보호본을 남긴다.</summary>
        public void Write(string name, string value)
        {
            byte[] plain = Encoding.UTF8.GetBytes(value ?? throw new ArgumentNullException(nameof(value)));

            if (plain.Length > 8388608)
            {
                Array.Clear(plain, 0, plain.Length);
                throw new InvalidDataException("보호 설정이 8MB 제한을 초과합니다.");
            }

            try
            {
                byte[] encrypted = ProtectedData.Protect(plain, _purpose, DataProtectionScope.CurrentUser);

                lock (_gate)
                {
                    Directory.CreateDirectory(_root);
                    string path = PathFor(name);
                    string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

                    try
                    {
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            output.Write(encrypted, 0, encrypted.Length);
                            output.Flush(true);
                        }

                        byte[] check = ProtectedData.Unprotect(File.ReadAllBytes(temp), _purpose, DataProtectionScope.CurrentUser);

                        try
                        {
                            if (check.Length != plain.Length)
                            {
                                throw new CryptographicException("보호 설정 검증에 실패했습니다.");
                            }

                            int difference = 0;

                            for (int i = 0; i < plain.Length; i++)
                            {
                                difference |= check[i] ^ plain[i];
                            }

                            if (difference != 0)
                            {
                                throw new CryptographicException("보호 설정 검증에 실패했습니다.");
                            }
                        }
                        finally
                        {
                            Array.Clear(check, 0, check.Length);
                        }

                        if (File.Exists(path))
                        {
                            File.Replace(temp, path, path + ".previous", true);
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
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>설정 이름을 허용 목록으로 제한해 임의 경로에 읽기·쓰기를 하지 못하게 한다.</summary>
        private string PathFor(string name)
        {
            if (name != "Devices" && name != "Session" && name != "CameraServers" && name != "UserSettings")
            {
                throw new ArgumentException("지원하지 않는 보호 설정 종류입니다.");
            }

            return Path.Combine(_root, name + ".protected");
        }

        /// <summary>직접 입력한 영상 주소를 보호 저장소에서 읽고 아직 이전되지 않은 설정만 호출자에게 돌려준다.</summary>
        public static string ReadSessionValue(string key, string legacy)
        {
            if (!Current.Exists("Session"))
            {
                return legacy;
            }

            var values = CameraServerJson.Object(CameraServerJson.Read(Current.Read("Session")));

            return CameraServerJson.Text(values, key);
        }

        /// <summary>네 개 영상 주소를 하나의 보호된 설정으로 저장하고 디스크 기록 전에 검증한다.</summary>
        public static void WriteSession(string eo, string ir, string aiEo, string aiIr)
        {
            if (SettingsBackupService.RestartRequired)
            {
                throw new InvalidOperationException("설정 교체 후 다시 실행하기 전에는 이전 운용 값으로 저장하지 않습니다.");
            }

            var values = new Dictionary<string, object>
            {
                { "SavedEoRtspUrl", eo ?? string.Empty },
                { "SavedIrRtspUrl", ir ?? string.Empty },
                { "SavedAiEoRtspUrl", aiEo ?? string.Empty },
                { "SavedAiIrRtspUrl", aiIr ?? string.Empty }
            };

            Current.Write("Session", CameraServerJson.Write(values));
        }
    }
}
