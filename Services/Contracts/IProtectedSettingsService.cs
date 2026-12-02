using System;
using System.Threading;
using OpenCvWpfTracking.Services.Configuration;
using OpenCvWpfTracking.Services.Configuration.Models;

namespace OpenCvWpfTracking.Services.Contracts
{
    /// <summary>설정 작업의 검증·키 처리·백업·복원을 화면 구현과 분리한다.</summary>
    public interface IProtectedSettingsService
    {
        bool RestartRequired { get; }

        /// <summary>현재 계정의 장비 보호 설정이 유효한지 반환한다.</summary>
        bool IsReady();

        /// <summary>선택한 CSV를 보호 저장하고 장비 수를 반환한다.</summary>
        int ImportDeviceCsv(string path);

        /// <summary>백업 헤더를 읽어 필요한 보호 방식을 반환한다. 인증은 미리보기에서 수행한다.</summary>
        bool RequiresPassword(string path);

        /// <summary>사용자가 선택한 저장 대상 파일의 존재 여부를 반환한다.</summary>
        bool DestinationExists(string path);

        /// <summary>선택한 보호 방식으로 백업을 검증한 뒤 저장하거나 승인된 기존 파일을 교체한다.</summary>
        void Export(string path, BackupProtectionOptions options, Action<string> progress, CancellationToken cancellation, bool overwrite, Action<int> reportPercent = null);

        /// <summary>필요한 키를 작업 동안만 읽고 검증된 복원 미리보기를 반환한다.</summary>
        SettingsRestorePreview Preview(string path, BackupProtectionOptions options, Action<string> progress, CancellationToken cancellation, Action<int> reportPercent = null);

        /// <summary>검증된 미리보기를 반영하며 실패·취소 시 이전 설정으로 원복한다.</summary>
        void Restore(SettingsRestorePreview preview, Action<string> progress, CancellationToken cancellation, Action<int> reportPercent = null);

        /// <summary>새 파일에 복구키를 생성하며 기존 키는 덮어쓰지 않는다.</summary>
        void CreateRecoveryKey(string path);

        /// <summary>키 파일의 형식과 길이를 확인하고 작업용 키 메모리를 지운다.</summary>
        void ValidateRecoveryKey(string path);
    }
}
