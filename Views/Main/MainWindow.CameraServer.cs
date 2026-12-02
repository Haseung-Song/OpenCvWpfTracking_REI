using System;
using OpenCvWpfTracking.Common;
using System.Windows;
using OpenCvWpfTracking.ViewModels.Main;
using OpenCvWpfTracking.Views.Main;
using OpenCvWpfTracking.Views.Main.Interactions;

namespace OpenCvWpfTracking
{
    public partial class MainWindow
    {
        /// <summary>기존 화면의 운용 모델을 연결해 카메라 서버 관리 창을 모달로 표시한다.</summary>
        private void CameraServerSettings_Click(object sender, RoutedEventArgs e)
        {
            var model = DataContext as MainViewModel;

            if (model != null)
            {
                new CameraServerWindow(model.CreateCameraServerViewModel()) { Owner = this }.ShowDialog();
            }
        }

        /// <summary>설정 교체 중 운용이 계속되지 않도록 연결 종료 후 보호·백업 창을 표시한다.</summary>
        private async void ProtectedSettings_Click(object sender, RoutedEventArgs e)
        {
            var model = DataContext as MainViewModel;

            if (model == null || CenteredMessageBox.Show(this, ConfigurationNoticeText.Build("설정 보호·백업 화면을 엽니다.", "설정 가져오기·복원 전에 영상·AI·자동 작업을 종료합니다.", "진행하시겠습니까?"),
                "설정 보호·백업", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK)
            {
                return;
            }

            try
            {
                await model.PrepareCameraServerChangeAsync();
                var window = new ProtectedSettingsWindow(false) { Owner = this };
                window.ShowDialog();

                if (window.ChangedSettings)
                {
                    Close();
                }
            }
            catch (Exception error)
            {
                ConfigurationOperationLog.Failure("설정 작업 전 연결 정리", error);
                CenteredMessageBox.Show(this, "연결 정리를 완료하지 못해 설정 작업을 중단했습니다.",
                    "설정 작업 중단", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
