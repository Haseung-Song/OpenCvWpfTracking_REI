using OpenCvWpfTracking.Common;
using OpenCvWpfTracking.Services.Communication;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Input;
using System.Windows.Threading;

namespace OpenCvWpfTracking.ViewModels.Main
{
    internal sealed partial class WebAgentProtocolFeature
    {
        private const string FovSyncLogCategory = "WEB AGENT FOV SYNC";

        private FovSyncRequest _fovSyncRequest;

        private bool? _confirmedFovSyncMode;

        private bool _hasFovSyncCameras;

        internal string WebAgentFovSyncStatusText { get; private set; } = "미확인";

        internal bool IsWebAgentFovSyncOn => _confirmedFovSyncMode == true;

        internal bool CanRefreshWebAgentFovSync =>
            _fovSyncRequest == null &&
            !string.IsNullOrEmpty(_context.ConnectionSessionId) &&
            _context.ConnectionSessionId != "-" &&
            _context.IsWebAgentFovSyncTransportReady;

        internal bool CanEnableWebAgentFovSync =>
            CanRefreshWebAgentFovSync && _hasFovSyncCameras && _confirmedFovSyncMode == false;

        internal bool CanDisableWebAgentFovSync =>
            CanRefreshWebAgentFovSync && _confirmedFovSyncMode == true;

        internal ICommand RefreshWebAgentFovSyncCommand { get; }

        internal ICommand EnableWebAgentFovSyncCommand { get; }

        internal ICommand DisableWebAgentFovSyncCommand { get; }

        /// <summary>활성 WEB 연결에서 현재 화각 동기화 모드와 선택 채널을 조회한다.</summary>
        private void RequestWebAgentFovSyncStatus()
        {
            if (CanRefreshWebAgentFovSync)
            {
                SendWebAgentFovSyncRequest(null);
            }
        }

        /// <summary>확인된 모드가 바뀌는 경우에만 선택 채널을 보존한 채 ON 또는 OFF를 요청한다.</summary>
        private void RequestWebAgentFovSyncMode(bool enabled)
        {
            if (enabled ? CanEnableWebAgentFovSync : CanDisableWebAgentFovSync)
            {
                SendWebAgentFovSyncRequest(enabled);
            }
        }

        /// <summary>조회 또는 모드 저장을 한 건씩 보내고 해당 응답을 기다린다.</summary>
        private void SendWebAgentFovSyncRequest(bool? enabled)
        {
            var request = new FovSyncRequest(enabled);
            request.Timer.Tick += OnWebAgentFovSyncTimeout;
            Volatile.Write(ref _fovSyncRequest, request);

            string pendingStatus = enabled.HasValue ? "저장 중" : "조회 중";
            SetWebAgentFovSyncStatus(pendingStatus, _confirmedFovSyncMode, _hasFovSyncCameras);

            bool sent = _context.ControlCommandService.SendCommand(0x00, request.Command, request.Data1, request.Data2);
            ConsoleLogHelper.Command(FovSyncLogCategory,
                $"CMD2=0x{request.Command:X2} / DATA1=0x{request.Data1:X2} / DATA2=0x{request.Data2:X2} / SENT={sent}");

            if (sent)
            {
                request.Timer.Start();
            }
            else
            {
                ResetWebAgentFovSyncStatus("미확인 · 송신 실패");
            }
        }

        /// <summary>응답 제한 시간이 지나면 상태를 미확인으로 표시하고 다시 조회를 허용한다.</summary>
        private void OnWebAgentFovSyncTimeout(object sender, EventArgs e)
        {
            var request = _fovSyncRequest;
            if (request == null || !ReferenceEquals(sender, request.Timer))
            {
                return;
            }

            ConsoleLogHelper.Warning(FovSyncLogCategory, $"CMD2=0x{request.Command:X2} / RESULT=TIMEOUT");
            ResetWebAgentFovSyncStatus(request.Enabled.HasValue ? "미확인 · 저장 응답 없음" : "미확인 · 응답 없음");
        }

        /// <summary>이전 요청의 타이머를 해제하고 응답 상태 또는 초기 표시를 반영한다.</summary>
        private void ResetWebAgentFovSyncStatus(string status = "미확인", bool? enabled = null, bool hasCameras = false)
        {
            var request = Interlocked.Exchange(ref _fovSyncRequest, null);
            if (request != null)
            {
                request.Timer.Stop();
                request.Timer.Tick -= OnWebAgentFovSyncTimeout;
            }

            SetWebAgentFovSyncStatus(status, enabled, hasCameras);
        }

        /// <summary>상태 문구, 확인된 모드와 조작 가능 여부를 함께 갱신한다.</summary>
        private void SetWebAgentFovSyncStatus(string status, bool? enabled, bool hasCameras)
        {
            WebAgentFovSyncStatusText = status;
            _confirmedFovSyncMode = enabled;
            _hasFovSyncCameras = hasCameras;
            _context.NotifyWebAgentFovSyncStatusChanged();
        }

        /// <summary>요청과 일치하는 전체 설정 응답에서 저장 결과와 실제 서버 모드를 확인한다.</summary>
        private void ParseWebAgentFovSyncStatus(byte[] payload)
        {
            var request = Volatile.Read(ref _fovSyncRequest);
            if (request == null ||
                !WebAgentFovSyncProtocol.TryReadSettings(payload, request.Command, out byte result,
                    out bool enabled, out byte availableMask, out byte selectedMask))
            {
                return;
            }

            if (result != 0)
            {
                PostWebAgentFovSyncFailure(request, result == 0x02, "REJECTED", result);
                return;
            }

            var channels = new List<string>(3);
            if ((selectedMask & 0x01) != 0)
            {
                channels.Add("EO");
            }

            if ((selectedMask & 0x02) != 0)
            {
                channels.Add("IR");
            }

            if ((selectedMask & 0x04) != 0)
            {
                channels.Add("SWIR");
            }

            string selection = channels.Count == 0 ? "선택 없음" : string.Join(" / ", channels);
            string status = $"{(enabled ? "ON" : "OFF")} · {selection}";
            bool matches = !request.Enabled.HasValue || request.Enabled.Value == enabled;
            if (!matches)
            {
                status += " · 요청 모드와 다름";
            }

            PostWebAgentFovSyncResult(request, status, enabled, availableMask != 0, matches ? "OK" : "MODE_MISMATCH", result);
        }

        /// <summary>일반 오류 응답의 원래 요청을 확인하고 화각 동기화 요청에 해당하는 경우 처리한다.</summary>
        private bool TryHandleWebAgentFovSyncUnavailable(byte[] payload)
        {
            var request = Volatile.Read(ref _fovSyncRequest);
            if (request == null || payload[0] != 0x01 || payload[1] > 0x01 || payload[2] != 0x00 ||
                payload[3] != request.Command || payload[4] != request.Data1 || payload[5] != request.Data2)
            {
                return false;
            }

            PostWebAgentFovSyncFailure(request, payload[1] == 0x00, "UNAVAILABLE", payload[1]);
            return true;
        }

        /// <summary>실패가 발생한 요청 종류와 미지원 여부에 맞춰 상태를 표시한다.</summary>
        private void PostWebAgentFovSyncFailure(FovSyncRequest request, bool unsupported, string outcome, byte result)
        {
            string operation = request.Enabled.HasValue ? "저장" : "조회";
            string status = unsupported ? $"{operation} 지원 안 함" : $"미확인 · {operation} 실패";
            if (unsupported && !request.Enabled.HasValue)
            {
                status = "지원 안 함";
            }

            PostWebAgentFovSyncResult(request, status, null, false, outcome, result);
        }

        /// <summary>현재 연결의 요청에 대한 결과만 UI 스레드에서 반영하고 로그에 기록한다.</summary>
        private void PostWebAgentFovSyncResult(FovSyncRequest request, string status, bool? enabled,
            bool hasCameras, string outcome, byte result)
        {
            var dispatcher = request.Timer.Dispatcher;
            if (dispatcher.HasShutdownStarted)
            {
                return;
            }

            _ = dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(request, _fovSyncRequest) || !_context.IsWebAgentFovSyncTransportReady)
                {
                    return;
                }

                ConsoleLogHelper.State(FovSyncLogCategory,
                    $"CMD2=0x{request.Command:X2} / RESULT={outcome} / CODE=0x{result:X2} / STATUS={status}");
                ResetWebAgentFovSyncStatus(status, enabled, hasCameras);
            }));
        }

        private sealed class FovSyncRequest
        {
            internal bool? Enabled { get; }

            internal byte Command => Enabled.HasValue ? WebAgentFovSyncProtocol.SetModeCommand : WebAgentFovSyncProtocol.QueryCommand;

            internal byte Data1 => Enabled == true ? (byte)0x01 : (byte)0x00;

            internal byte Data2 => Enabled.HasValue ? WebAgentFovSyncProtocol.PreserveSelectedMask : (byte)0x00;

            internal DispatcherTimer Timer { get; }

            /// <summary>조회 또는 목표 모드와 응답 제한 타이머를 한 요청으로 보관한다.</summary>
            internal FovSyncRequest(bool? enabled)
            {
                Enabled = enabled;
                Timer = new DispatcherTimer(DispatcherPriority.Normal)
                {
                    Interval = TimeSpan.FromSeconds(2)
                };
            }
        }
    }
}
