using System;

namespace OpenCvWpfTracking.ViewModels.Main
{
    /// <summary>WEB AGENT 추가 기능과 상태 응답을 기능 번호에 따라 처리한다.</summary>
    public partial class MainViewModel
    {
        internal const long LegacyEoLensAuthorityTicks = TimeSpan.TicksPerSecond * 3;

        internal const long WebAgentStatusWarningIntervalTicks = TimeSpan.TicksPerSecond * 5;

        public string WebAgentFovSyncStatusText => _webAgentProtocolFeature.WebAgentFovSyncStatusText;

        public bool IsWebAgentFovSyncOn => _webAgentProtocolFeature.IsWebAgentFovSyncOn;

        public bool CanRefreshWebAgentFovSync => _webAgentProtocolFeature.CanRefreshWebAgentFovSync;

        public bool CanEnableWebAgentFovSync => _webAgentProtocolFeature.CanEnableWebAgentFovSync;

        public bool CanDisableWebAgentFovSync => _webAgentProtocolFeature.CanDisableWebAgentFovSync;

        public System.Windows.Input.ICommand RefreshWebAgentFovSyncCommand => _webAgentProtocolFeature.RefreshWebAgentFovSyncCommand;

        public System.Windows.Input.ICommand EnableWebAgentFovSyncCommand => _webAgentProtocolFeature.EnableWebAgentFovSyncCommand;

        public System.Windows.Input.ICommand DisableWebAgentFovSyncCommand => _webAgentProtocolFeature.DisableWebAgentFovSyncCommand;

    }
}
