using System;
using OpenCvWpfTracking.Common;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using OpenCvWpfTracking.Services.Configuration;
using OpenCvWpfTracking.Views.Main;

namespace OpenCvWpfTracking
{
    public partial class App
    {
        private Mutex _protectedConfigurationMutex;

        /// <summary>현재 계정의 설정 복구·가져오기를 먼저 끝내고 한 운용 인스턴스만 보호 저장소를 사용한다.</summary>
        private bool InitializeProtectedSettings()
        {
            bool created;
            string identity = WindowsIdentity.GetCurrent().User.Value;
            _protectedConfigurationMutex = new Mutex(true, "Local\\TORUSS_REI_V35_RTSP_Config_" + identity, out created);

            if (!created)
            {
                _protectedConfigurationMutex.Dispose();
                _protectedConfigurationMutex = null;
                MessageBox.Show("같은 Windows 계정에서 연동·보안 버전이 이미 실행 중입니다.",
                    "TORUSS 실행 확인", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            Exit += ProtectedConfiguration_Exit;
            var service = new SettingsBackupService(ProtectedSettingsStore.Current, AppDomain.CurrentDomain.BaseDirectory);

            try
            {
                service.RecoverInterruptedRestore();
                service.CleanupAbandonedBackupWork();

                if (!service.IsReady())
                {
                    ShutdownMode previousMode = ShutdownMode;
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    bool ready = new ProtectedSettingsWindow(true).ShowDialog() == true;
                    MainWindow = null;
                    ShutdownMode = previousMode;

                    if (!ready)
                    {
                        return false;
                    }
                }

                service.ApplyPendingUserSettings();
                SettingsBackupService.CompleteStartup();
                return true;
            }
            catch (Exception error)
            {
                ConfigurationOperationLog.Failure("보호 설정 초기화·중단 복원", error);
                MessageBox.Show("보호 설정 또는 중단된 복원 기록을 읽지 못했습니다. 기존 파일을 보존하고 복구를 확인하세요.",
                    "설정 복구 오류", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>프로그램 종료 시 현재 계정의 보호 설정 운용 잠금을 해제한다.</summary>
        private void ProtectedConfiguration_Exit(object sender, ExitEventArgs e)
        {
            _protectedConfigurationMutex?.ReleaseMutex();
            _protectedConfigurationMutex?.Dispose();
            _protectedConfigurationMutex = null;
        }
    }
}
