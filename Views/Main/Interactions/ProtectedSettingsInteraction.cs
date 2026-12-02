using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;
using OpenCvWpfTracking.Services.Contracts;
using OpenCvWpfTracking.Services.Configuration.Models;

namespace OpenCvWpfTracking.Views.Main.Interactions
{
    /// <summary>파일 선택·암호 입력·확인창만 담당하며 백업 엔진과 진행 상태를 소유하지 않는다.</summary>
    internal sealed class ProtectedSettingsInteraction : IProtectedSettingsInteraction
    {
        private readonly Window _owner;

        private readonly IProtectedSettingsService _service;

        /// <summary>대화상자 소유 창과 입력 검증 서비스를 연결한다.</summary>
        internal ProtectedSettingsInteraction(Window owner, IProtectedSettingsService service)
        {
            _owner = owner;
            _service = service;
        }

        /// <summary>장비 CSV 파일 선택 결과를 반환한다.</summary>
        public string ChooseDeviceCsv() => Choose(new OpenFileDialog { Filter = "장비 CSV|Devices.csv|CSV 파일|*.csv", CheckFileExists = true });

        /// <summary>백업 파일 선택 결과를 반환한다.</summary>
        public string ChooseBackupPath() => Choose(new OpenFileDialog { Filter = "TORUSS 암호화 백업|*.rei-backup", CheckFileExists = true });

        /// <summary>새 백업 저장 위치를 선택한다. 덮어쓰기 승인은 ViewModel이 별도로 요청한다.</summary>
        public string ChooseExportPath()
        {
            return OnUi(() =>
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "TORUSS 암호화 백업|*.rei-backup",
                    FileName = DefaultBackupFileName(DateTime.Now),
                    OverwritePrompt = false,
                    AddExtension = true,
                    DefaultExt = ".rei-backup"
                };
                return dialog.ShowDialog(_owner) == true ? dialog.FileName : null;
            });
        }

        /// <summary>실행 파일의 릴리스 버전과 전달받은 PC 날짜를 백업 기본 파일명으로 조합한다.</summary>
        internal static string DefaultBackupFileName(DateTime localDate)
        {
            var release = typeof(ProtectedSettingsInteraction).Assembly
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(attribute => attribute.Key == "ReiReleaseVersion").Value;

            return release + "_설정백업_" + localDate.ToString("yyMMdd", CultureInfo.InvariantCulture) + ".rei-backup";
        }

        /// <summary>선택한 작업의 보호 입력을 받아 한 작업 동안만 전달한다.</summary>
        public BackupProtectionOptions ChooseProtection(bool exporting, bool passwordProtected, string backupName)
        {
            return OnUi(() =>
            {
                var window = new BackupProtectionWindow(exporting, passwordProtected, backupName, _service) { Owner = _owner };
                return window.ShowDialog() == true ? window.Selection : null;
            });
        }

        /// <summary>UI 스레드에서 변경 승인 결과를 반환한다.</summary>
        public bool Confirm(string message)
        {
            return OnUi(() => CenteredMessageBox.Show(_owner, message, "설정 작업 확인", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK);
        }

        /// <summary>열린 화면에만 처리된 오류 안내를 표시한다.</summary>
        public void ShowError(string message)
        {
            OnUi(() =>
            {
                if (_owner.IsLoaded)
                {
                    CenteredMessageBox.Show(_owner, message, "설정 작업 안내", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                return true;
            });
        }

        /// <summary>공통 파일 선택창을 열고 취소 시 null을 반환한다.</summary>
        private string Choose(OpenFileDialog dialog) => OnUi(() => dialog.ShowDialog(_owner) == true ? dialog.FileName : null);

        /// <summary>작업 스레드에서 요청한 확인도 소유 창의 UI 문맥에서 실행한다.</summary>
        private T OnUi<T>(Func<T> action) => _owner.Dispatcher.CheckAccess() ? action() : _owner.Dispatcher.Invoke(action);
    }
}
