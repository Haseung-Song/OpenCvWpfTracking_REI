using System;
using OpenCvWpfTracking.Common;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using OpenCvWpfTracking.ViewModels.Main;

namespace OpenCvWpfTracking.Views.Main
{
    /// <summary>입력 비밀번호를 표시 속성에 바인딩하지 않고 카메라 서버 화면 이벤트만 전달한다.</summary>
    public partial class CameraServerWindow : Window
    {
        private readonly CameraServerViewModel _viewModel;

        /// <summary>기존 운용 화면의 변경 준비 콜백과 연결된 ViewModel을 받아 창을 구성한다.</summary>
        public CameraServerWindow(CameraServerViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
            DataContext = _viewModel;
            _viewModel.OperationFailed += ShowOperationFailure;
            ((DataGridComboBoxColumn)ProfileGrid.Columns[4]).ItemsSource = new[] { "auto", "passthrough", "transcode" };
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
            MinWidth = Math.Min(MinWidth, Width);
            MinHeight = Math.Min(MinHeight, Height);
            Closed += Window_Closed;
        }

        /// <summary>현재 계정으로 연결·조회하고 인증정보를 로그에 전달하지 않는다.</summary>
        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            await _viewModel.ConnectAsync(PasswordInput.Password);
        }

        /// <summary>동일 세션의 상태와 출력 프로필을 다시 조회한다.</summary>
        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await _viewModel.RefreshAsync();
        }

        /// <summary>현재 장비 ID·채널의 보호 연결 정보를 입력란에 불러온다.</summary>
        private void LoadConnection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                PasswordInput.Password = _viewModel.LoadSavedConnection();
            }
            catch (Exception error)
            {
                ConfigurationOperationLog.Failure("서버 연결정보 불러오기", error);
                MessageBox.Show(this, ConfigurationNoticeText.Build("연결정보를 불러오지 못했습니다.", ConfigurationOperationLog.FileError(error)), "연결정보 안내", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>사용자가 확인한 서버 연결정보를 보호 저장소에 기록한다.</summary>
        private void SaveConnection_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.SaveConnection(PasswordInput.Password);
        }

        /// <summary>선택한 입력 카메라의 현재 속성과 허용 범위를 조회한다.</summary>
        private async void ReadControls_Click(object sender, RoutedEventArgs e)
        {
            await _viewModel.ReadControlsAsync();
        }

        /// <summary>대상 채널·프로필과 연결 종료 영향을 확인한 뒤 주소를 반영한다.</summary>
        private async void UseRtsp_Click(object sender, RoutedEventArgs e)
        {
            if (Confirm(ConfigurationNoticeText.Build("영상·AI 주소를 반영합니다.", _viewModel.Channel + "에 " + _viewModel.Profile + " 프로필을 반영합니다.\n현재 영상·AI 연결과 자동 추적을 종료합니다.", "반영하시겠습니까?")))
            {
                await _viewModel.UseRtspAsync(PasswordInput.Password);
            }
        }

        /// <summary>편집값을 확정하고 두 프로필의 변경 내용을 보여 준 뒤 전체 설정 적용을 요청한다.</summary>
        private async void ApplyProfiles_Click(object sender, RoutedEventArgs e)
        {
            ProfileGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            ProfileGrid.CommitEdit(DataGridEditingUnit.Row, true);

            if (System.Windows.Controls.Validation.GetHasError(ProfileGrid))
            {
                return;
            }

            string details = string.Join("\n", _viewModel.Profiles.Select(x => x.Name + ": " + x.Width + "×" + x.Height + " / " + x.Bitrate + "kbps / " + x.Mode + " / 제공=" + x.Enabled));

            if (Confirm(ConfigurationNoticeText.Build("다음 출력 프로필을 함께 적용합니다.", details + "\n\n현재 영상·AI 연결과 자동 추적을 종료합니다.\n송출이 재시작될 수 있습니다.", "적용하시겠습니까?")))
            {
                await _viewModel.ApplyProfilesAsync();
            }
        }

        /// <summary>속성 이름과 전송 값을 확인한 뒤 선택 항목 하나만 변경한다.</summary>
        private async void ApplyControl_Click(object sender, RoutedEventArgs e)
        {
            ControlGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            ControlGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var row = ControlGrid.SelectedItem as CameraServerControl;

            if (row != null && Confirm(ConfigurationNoticeText.Build("카메라 속성 하나를 변경합니다.", row.Name + " = " + row.ValueText + "\n현재 영상·AI 연결과 자동 추적을 종료합니다.", "적용하시겠습니까?")))
            {
                await _viewModel.ApplyControlAsync(row);
            }
        }

        /// <summary>쓰기 불가·범위 누락·지원하지 않는 유형의 값 입력을 화면에서도 막는다.</summary>
        private void ControlGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            var row = e.Row.Item as CameraServerControl;
            e.Cancel = row == null || !row.CanEdit;
        }

        /// <summary>장비에 영향을 주는 변경 내용을 사용자가 확인한 경우에만 승인한다.</summary>
        private bool Confirm(string message)
        {
            return MessageBox.Show(this, message, "카메라 서버 변경 확인", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK;
        }

        /// <summary>진행 중인 HTTP 작업을 취소한다.</summary>
        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.Cancel();
        }

        /// <summary>창을 닫고 연결을 정리하는 종료 이벤트로 이동한다.</summary>
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        /// <summary>비밀번호 입력과 인증 세션을 창 종료 시 해제한다.</summary>
        private void Window_Closed(object sender, EventArgs e)
        {
            _viewModel.OperationFailed -= ShowOperationFailure;
            PasswordInput.Clear();
            _viewModel.Dispose();
        }

        /// <summary>처리한 서버 오류를 원시 응답 없이 안내창으로 표시한다.</summary>
        private void ShowOperationFailure(string message)
        {
            if (IsLoaded)
                MessageBox.Show(this, ConfigurationNoticeText.Build("카메라 서버 작업을 완료하지 못했습니다.", message), "카메라 서버 안내", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
