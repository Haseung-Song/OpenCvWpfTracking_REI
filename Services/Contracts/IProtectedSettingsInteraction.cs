using OpenCvWpfTracking.Services.Configuration.Models;

namespace OpenCvWpfTracking.Services.Contracts
{
    /// <summary>파일 선택·입력·확인창을 운용 흐름에서 분리하는 화면 계약이다.</summary>
    public interface IProtectedSettingsInteraction
    {
        /// <summary>가져올 장비 CSV를 선택하며 취소하면 null을 반환한다.</summary>
        string ChooseDeviceCsv();

        /// <summary>가져올 사용자 설정을 선택하며 취소하면 null을 반환한다.</summary>
        string ChooseUserSettings();

        /// <summary>새 백업 저장 위치를 선택하며 취소하면 null을 반환한다.</summary>
        string ChooseExportPath();

        /// <summary>확인·복원할 백업 파일을 선택하며 취소하면 null을 반환한다.</summary>
        string ChooseBackupPath();

        /// <summary>내보내기 또는 선택된 백업에 맞는 보호 입력을 받고 취소하면 null을 반환한다.</summary>
        BackupProtectionOptions ChooseProtection(bool exporting, bool passwordProtected, string backupName);

        /// <summary>변경 내용을 확인하고 사용자 승인 여부를 반환한다.</summary>
        bool Confirm(string message);

        /// <summary>비밀정보 없는 오류 안내를 표시한다.</summary>
        void ShowError(string message);
    }
}
