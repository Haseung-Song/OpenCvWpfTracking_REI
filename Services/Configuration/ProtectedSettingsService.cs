using System;
using System.IO;
using System.Threading;
using OpenCvWpfTracking.Common;
using OpenCvWpfTracking.Services.Contracts;
using OpenCvWpfTracking.Services.Configuration.Models;

namespace OpenCvWpfTracking.Services.Configuration
{
    /// <summary>기존 보호 저장·백업 엔진에 입력 옵션을 전달하고 키 파일의 수명을 관리한다.</summary>
    public sealed class ProtectedSettingsService : IProtectedSettingsService
    {
        private readonly SettingsBackupService _backup;

        public bool RestartRequired => SettingsBackupService.RestartRequired;

        /// <summary>보호 저장소와 운용 자료 경로를 기존 백업 서비스에 연결한다.</summary>
        public ProtectedSettingsService(ProtectedSettingsStore store, string applicationRoot)
        {
            _backup = new SettingsBackupService(store, applicationRoot);
        }

        /// <summary>현재 계정 장비 설정의 유효성을 반환한다.</summary>
        public bool IsReady() => _backup.IsReady();

        /// <summary>장비 CSV를 검증·보호 저장하고 장비 수를 반환한다.</summary>
        public int ImportDeviceCsv(string path) => _backup.ImportDeviceCsv(path);

        /// <summary>기존 사용자 설정을 보호 복원 경로로 가져온다.</summary>
        public void ImportUserSettings(string path) => _backup.ImportUserSettings(path);

        /// <summary>작은 헤더만 검사해 암호 입력 필요 여부를 반환한다.</summary>
        public bool RequiresPassword(string path) => PortableSettingsProtection.RequiresPassword(path);

        /// <summary>저장 대상 파일이 있는지 반환한다.</summary>
        public bool DestinationExists(string path) => File.Exists(path);

        /// <summary>키 파일을 필요한 동안만 읽어 기존 스트림 백업 엔진에 전달한다.</summary>
        public void Export(string path, BackupProtectionOptions options, Action<string> progress, CancellationToken cancellation, bool overwrite)
        {
            WithKey(options, key =>
            {
                _backup.Export(path, key, options.Password, options.IncludePanoramas, progress, cancellation, overwrite);
                return true;
            });
        }

        /// <summary>백업을 인증·검증하고 키 메모리를 지운 뒤 미리보기를 반환한다.</summary>
        public SettingsRestorePreview Preview(string path, BackupProtectionOptions options, Action<string> progress, CancellationToken cancellation)
        {
            return WithKey(options, key => _backup.Preview(path, key, options.Password, progress, cancellation));
        }

        /// <summary>기존 원복 보장 경로로 미리보기를 복원한다.</summary>
        public void Restore(SettingsRestorePreview preview, Action<string> progress, CancellationToken cancellation)
        {
            _backup.Restore(preview, progress, cancellation);
        }

        /// <summary>새 복구키 파일 생성 결과를 공통 로그에 기록한다.</summary>
        public void CreateRecoveryKey(string path)
        {
            ConfigurationOperationLog.Run("복구키 생성", () => PortableSettingsProtection.CreateKeyFile(path));
        }

        /// <summary>키 형식을 확인한 뒤 읽은 키 바이트를 항상 지운다.</summary>
        public void ValidateRecoveryKey(string path)
        {
            byte[] key = null;

            try
            {
                key = PortableSettingsProtection.ReadKeyFile(path);
            }
            finally
            {
                if (key != null)
                {
                    Array.Clear(key, 0, key.Length);
                }
            }
        }

        /// <summary>선택 옵션의 키를 작업 안에서만 사용하고 성공·실패·취소 모두 메모리 사본을 지운다.</summary>
        private static T WithKey<T>(BackupProtectionOptions options, Func<byte[], T> action)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            byte[] key = null;

            try
            {
                if (!options.UsePassword)
                {
                    if (string.IsNullOrEmpty(options.KeyFilePath)) throw new InvalidOperationException("복구키 파일을 선택하거나 새로 만드세요.");
                    key = PortableSettingsProtection.ReadKeyFile(options.KeyFilePath);
                }

                return action(key);
            }
            finally
            {
                if (key != null) Array.Clear(key, 0, key.Length);
            }
        }
    }
}
