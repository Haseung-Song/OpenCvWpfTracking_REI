using System;
using System.ComponentModel;
using System.Windows;
using OpenCvWpfTracking.Common;
using OpenCvWpfTracking.Services.Configuration;
using OpenCvWpfTracking.Services.Contracts;
using OpenCvWpfTracking.ViewModels.Main;
using OpenCvWpfTracking.Views.Main.Interactions;

namespace OpenCvWpfTracking.Views.Main
{
    /// <summary>설정 창의 바인딩·창 수명만 연결한다. 작업 흐름은 ViewModel에 위임한다.</summary>
    public partial class ProtectedSettingsWindow : Window
    {
        private readonly ProtectedSettingsViewModel _viewModel;

        private readonly IProtectedSettingsService _service;

        private readonly bool _startup;

        public bool ChangedSettings => _viewModel.ChangedSettings;

        /// <summary>보호 설정 서비스·화면 어댑터를 조립하고 기존 창 크기 규칙을 적용한다.</summary>
        public ProtectedSettingsWindow(bool startup)
        {
            InitializeComponent();
            _startup = startup;
            _service = new ProtectedSettingsService(ProtectedSettingsStore.Current, AppDomain.CurrentDomain.BaseDirectory);
            _viewModel = new ProtectedSettingsViewModel(_service, new ProtectedSettingsInteraction(this, _service));
            DataContext = _viewModel;
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
            MinWidth = Math.Min(MinWidth, Width);
            MinHeight = Math.Min(MinHeight, Height);
            Closing += Window_Closing;
            Closed += (sender, e) => _viewModel.Dispose();
        }

        /// <summary>작업이 끝나고 시작에 필요한 설정이 준비된 경우 창을 닫는다.</summary>
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.CanClose) DialogResult = !_startup || _service.IsReady();
        }

        /// <summary>작업 중에는 창을 유지하고 적용된 설정이 있으면 닫기 전에 재실행 안내를 표시한다.</summary>
        private void Window_Closing(object sender, CancelEventArgs e)
        {
            e.Cancel = !_viewModel.CanClose;

            if (!e.Cancel && !_startup && ChangedSettings)
            {
                string message = ConfigurationNoticeText.Build("설정을 교체했습니다.",
                    "새 설정을 적용하려면 프로그램을 다시 실행하세요.\n현재 프로그램을 종료합니다.");
                CenteredMessageBox.Show(this, message, "설정 적용 완료", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
