using OpenCvWpfTracking.Common;
using OpenCvWpfTracking.Models.AI;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using static OpenCvWpfTracking.ViewModels.Main.MainViewModel;

namespace OpenCvWpfTracking.ViewModels.Main
{
    /// <summary>AI 연결과 탐지 결과에 필요한 협력 기능만 받는 경계입니다. 화면 객체의 내부 구현을 알지 않습니다.</summary>
    internal interface IAiFeatureContext
    {
        /// <summary>다른 제어 작업 전에 추적을 종료하고 보류 이동을 취소한다.</summary>
        void StopAutoTracking(string reason);

        /// <summary>표시 Hold 전의 실제 탐지 결과를 최신 표적 입력으로 전달한다.</summary>
        void QueueAutoTracking(AiDetectionResult result, DateTime receiveTime);

        Dictionary<string, AiEventTrack> ActiveAiEvents { get; }

        string AiControlAgentIpState { get; set; }

        Services.Communication.AI.IAiDetectorClientServicePort AiDetectorClientService { get; }

        Services.Communication.AI.IAiDetectorPacketParserPort AiDetectorPacketParser { get; }

        Services.Communication.AI.IAiDetectorPacketBuilderPort AiPacketBuilder { get; }

        CancellationTokenSource ControlAgentReconnectCts { get; set; }

        CancellationTokenSource Cts { get; set; }

        bool IsEoFrameDisplayed { get; set; }

        bool IsIrFrameDisplayed { get; set; }

        ref global::System.DateTime LastAiDetectorLogTime { get; }

        Models.Main.RtspSourceOption SelectedEoRtspSourceState { get; set; }

        Models.Main.RtspSourceOption SelectedIrRtspSourceState { get; set; }

        DispatcherTimer TestProgramEventTimer { get; set; }

        CancellationTokenSource VideoReconnectCts { get; set; }

        int ActiveAiCount { get; set; }

        int AiAgentPort { get; set; }

        string AiControlAgentIp { get; set; }

        double AiDisplayConfidenceThreshold { get; set; }

        double AiMappingConfidence { get; set; }

        double AiMappingIou { get; set; }

        ObservableCollection<AiMappingInfo> AiMappingList { get; }

        ObservableCollection<AiOnnxInfo> AiOnnxList { get; }

        string AiPowerStatusText { get; set; }

        string AiRtsp0Address { get; set; }

        int AiRtsp0OnnxIndex { get; set; }

        string AiRtsp1Address { get; set; }

        int AiRtsp1OnnxIndex { get; set; }

        ObservableCollection<AiRtspInfo> AiRtspList { get; }

        string AiSettingStatusText { get; set; }

        /// <summary>
        /// AI 연기 후보의 최근 프레임 정보를 비운다.
        /// </summary>
        void ClearAiSmokeCandidateSnapshots();

        /// <summary>
        /// 검출 OFF는 해당 종류의 ACTIVE만 해제한다. 이력과 다른 검출 종류는 보존한다.
        /// </summary>
        void ClearDisabledVisionEvents(bool fire, bool writeAudit = true);

        /// <summary>
        /// 영상 연결 해제 함수 1. [CaptureLoop] 종료 요청 2. [VD__VideoCapture] 해제 3. [FFmpeg] [EO /
        /// IR] [RTSP] Decoder 해제 4. [상태 문자열 갱신]
        /// </summary>
        void Disconnect();

        ObservableCollection<AiDetectionBox> EoDetectionBoxes { get; }

        ObservableCollection<VisionDetectionBox> EoFireSmokeDetectionBoxes { get; }

        string EoSourceAddress { get; set; }

        int EoVideoHeight { get; set; }

        int EoVideoWidth { get; set; }

        ObservableCollection<AiDetectionBox> IrDetectionBoxes { get; }

        ObservableCollection<VisionDetectionBox> IrFireSmokeDetectionBoxes { get; }

        string IrSourceAddress { get; set; }

        int IrVideoHeight { get; set; }

        int IrVideoWidth { get; set; }

        bool IsAutoTrackingEnabled { get; set; }

        bool IsFireDiagnosticEnabled { get; set; }

        /// <summary>
        /// 파노라마 촬영 이동 때문에 로컬 화재·연기 분석을 억제해야 하는지 확인한다.
        /// </summary>
        bool IsPanoramaMotionDetectionSuppressed();

        bool IsSmokeDetectionEnabled { get; set; }

        bool IsSmokeDiagnosticEnabled { get; set; }

        bool IsThermalFireDetectionEnabled { get; set; }

        /// <summary>
        /// AI 이벤트 수와 요약에 연결된 화면 속성의 변경을 알린다.
        /// </summary>
        void NotifyAiEventSummaryChanged();

        /// <summary>
        /// AI BBox 갱신·Hold 만료·연결 해제 시 계산 속성의 UI 바인딩을 갱신한다. Collection은 기존 모든 AI 클래스를 그대로
        /// 유지하고 경고 속성만 다시 계산한다.
        /// </summary>
        void NotifyFireSmokeWarningStateChanged(int rtspIndex);

        /// <summary>
        /// 바인딩 속성 변경 알림
        /// </summary>
        void OnPropertyChanged([global::System.Runtime.CompilerServices.CallerMemberName] string propertyName = null);

        /// <summary>
        /// 현재 선택값을 다음 연결용 설정으로 저장하며 로그의 인증정보는 가린다.
        /// </summary>
        void SaveRtspCommunicationSettings();

        Models.Main.RtspSourceOption SelectedAiEoRtspSource { get; set; }

        Models.Main.RtspSourceOption SelectedAiIrRtspSource { get; set; }

        /// <summary>
        /// AI 연결 상태에 맞춰 로컬 화재·연기 탐지기 사용 상태를 조정한다.
        /// </summary>
        void SetFireSmokeDetectorsForAiConnection(bool enabled, string reason);

        /// <summary>
        /// AI Agent의 프레임 결과를 RTSP 채널별 이벤트 생명주기로 변환한다. 프레임마다 행을 추가하지 않고 탐지 시작과 해제만 기록한다.
        /// </summary>
        void UpdateAiDetectionEvent(AiDetectionResult result, DateTime receiveTime);

        /// <summary>
        /// 채널별 최근 AI 연기 후보와 수신 시각을 보관한다.
        /// </summary>
        void UpdateAiSmokeCandidateSnapshot(AiDetectionResult result, DateTime receiveTime);

        Action DrainPendingAiUiUpdatesCallback { get; }

        Action<byte[], DateTime> OnAiDetectorPacketReceivedCallback { get; }
    }

    /// <summary>AI 연결과 탐지 결과 담당 객체입니다. 상태를 보관하고 입력을 받아 결과를 알립니다.</summary>
    internal sealed class AiFeature
    {

        #region [협력 객체와 초기화]

        private readonly IAiFeatureContext _context;

        /// <summary>
        /// AI 연결·탐지 결과 기능에서 사용할 협력 객체를 연결하고 초기 상태를 준비한다.
        /// </summary>
        internal AiFeature(IAiFeatureContext context)
        {
            _context = context ?? throw new System.ArgumentNullException(nameof(context));
        }

        /// <summary>
        /// 기능 객체가 사용하는 초기 상태·목록·타이머를 준비한다.
        /// </summary>
        internal void InitializeState()
        {
            _lastEoAiDisplayDetectionTime = DateTime.MinValue;
            _lastIrAiDisplayDetectionTime = DateTime.MinValue;
        }

        #endregion

        #region [상태 필드]

        internal readonly object _aiUiUpdateSync = new object();

        internal readonly Dictionary<int, Action> _pendingAiUiUpdates = new Dictionary<int, Action>();

        internal readonly Dictionary<int, bool> _pendingAiUiUpdateHasDetection = new Dictionary<int, bool>();

        internal bool _isAiUiDrainScheduled;

        internal bool _isApplicationShutdownRequested;

        internal int _coalescedAiUiUpdateCount;

        internal int _aiDetectionGeneration;

        internal bool _hasAppliedDefaultAiModelMapping;

        internal readonly object _aiRtspVideoSizeSync = new object();

        internal readonly Dictionary<int, Tuple<int, int, DateTime>> _aiRtspVideoSizes = new Dictionary<int, Tuple<int, int, DateTime>>();

        internal bool _aiRtspVideoSizeErrorActive;

        internal DateTime _lastEoAiDisplayDetectionTime;

        internal DateTime _lastIrAiDisplayDetectionTime;

        internal bool _isEoAiDisplayHoldActive;

        internal bool _isIrAiDisplayHoldActive;

        internal int _aiManualConnectionGeneration;

        private int _aiModelListRevision;

        private const int AiReconnectAttempts = 5;

        private const int AiReconnectIntervalMs = 12000;

        private CancellationTokenSource _aiConnectionCts;

        private string _aiConnectedHost;

        private int _aiConnectedPort;

        private string _aiConnectionState = "Disconnected";

        internal string AiConnectionStatusText { get; private set; } = "Disconnected";

        internal string AiConnectionStatusColor => PropertiesFeature.GetRtspConnectionStatusColor(_aiConnectionState);

        internal string AiConnectionStatusDetail { get; private set; } = "";

        internal bool CanConnectAiAgent => _aiConnectionCts == null && !_isApplicationShutdownRequested;

        #endregion

        #region [동작 처리]

        /// <summary>전송 상태, 재시도 횟수와 설정 상세를 연결 카드에 반영한다.</summary>
        private void SetAiConnectionStatus(string state, string detail = "", int retry = 0)
        {
            _aiConnectionState = state;

            AiConnectionStatusText = retry > 0 ? $"{state}... ({retry}/{AiReconnectAttempts})" : state;

            AiConnectionStatusDetail = detail;

            _context.OnPropertyChanged(nameof(AiConnectionStatusText));

            _context.OnPropertyChanged(nameof(AiConnectionStatusColor));

            _context.OnPropertyChanged(nameof(AiConnectionStatusDetail));
        }

        /// <summary>
        /// CONNECT를 누르면 화면의 서버 주소로 연결을 시작한다. 최초 연결 실패 시 같은 주소로 제한된 재시도를 수행한다.
        /// </summary>
        internal Task ConnectAiAgentFromSettingAsync()
        {
            return CanConnectAiAgent
                ? RunAiConnectionAsync(_context.AiControlAgentIp, _context.AiAgentPort, false)
                : Task.CompletedTask;
        }

        /// <summary>사용자가 연결한 AI 세션의 수신 연결이 끊기면 같은 주소의 복구를 시작한다.</summary>
        internal void CheckAiConnection()
        {
            if (CanConnectAiAgent && _aiConnectionState == "Connected" && !_context.AiDetectorClientService.IsConnected)
            {
                _ = RunAiConnectionAsync(_aiConnectedHost, _aiConnectedPort, true);
            }
        }

        /// <summary>최초 연결 또는 수신 단절 복구를 처리하고, 살아 있는 연결에 기존 초기 설정을 적용한다.</summary>
        private async Task RunAiConnectionAsync(string host, int port, bool recovering)
        {
            var attempt = new CancellationTokenSource();

            _aiConnectionCts = attempt;

            CancellationToken token = attempt.Token;

            Interlocked.Increment(ref _aiManualConnectionGeneration);

            try
            {
                _context.OnPropertyChanged(nameof(CanConnectAiAgent));

                _context.AiPowerStatusText = "OFF";

                _context.AiSettingStatusText = recovering ? "[AI] Reconnecting..." : "[AI] Connecting...";

                SetAiConnectionStatus(recovering ? "Reconnecting" : "Connecting");

                _context.SetFireSmokeDetectorsForAiConnection(false, recovering ? "AI transport lost" : "AI connect initialization");

                ClearAiDetectionState(recovering ? "AI transport lost" : "Connect initialization");

                ResetAiRtspVideoSizes();

                // 서비스의 이전 재연결 작업을 정리하고 현재 연결 처리에서만 재시도를 소유한다.
                try
                {
                    _context.AiDetectorClientService.StopAutoReconnect();
                }
                finally
                {
                    _context.AiDetectorClientService.Disconnect();
                }

                if (string.IsNullOrWhiteSpace(host) || port < 1 || port > 65535)
                {
                    _context.AiSettingStatusText = "[AI] Check server address and port";

                    SetAiConnectionStatus("Disconnected", "Check server address and port.");

                    return;
                }

                if (!await ConnectAiTransportAsync(host, port, recovering, token))
                {
                    _context.AiSettingStatusText = "[AI] Connect Failed";

                    SetAiConnectionStatus("Disconnected", $"Connection failed after {AiReconnectAttempts} retries.");

                    return;
                }

                token.ThrowIfCancellationRequested();

                _aiConnectedHost = host;

                _aiConnectedPort = port;

                _context.AiPowerStatusText = "ON";

                _context.AiSettingStatusText = "[AI] Connected";

                SetAiConnectionStatus("Connected", "Applying detector settings.");

                // 연결 버튼은 AI 통신만 변경하며 VP 기능은 자체 확인란으로 제어한다.
                _context.SetFireSmokeDetectorsForAiConnection(true, "AI connected");

                await InitializeAiConnectionAsync(host, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // 수동 해제 또는 창 종료의 상태를 유지한다.
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                _context.AiPowerStatusText = "OFF";

                _context.AiSettingStatusText = "[AI] Connect / Setting Incomplete";

                if (_aiConnectionState == "Connected")
                {
                    SetAiConnectionStatus("Connected", "Detector settings could not be initialized.");
                }
                else
                {
                    SetAiConnectionStatus("Disconnected", "Connection failed.");
                }

                _context.SetFireSmokeDetectorsForAiConnection(false, "AI connect exception");

                ConsoleLogHelper.Error("AI DETECTOR", "Connect / setting exception / " + ex.Message);
            }
            finally
            {
                _aiConnectionCts = null;

                attempt.Dispose();

                if (!_isApplicationShutdownRequested)
                {
                    _context.OnPropertyChanged(nameof(CanConnectAiAgent));
                }
            }
        }

        /// <summary>현재 연결 기준 시각부터 12초 간격으로 최대 다섯 번 TCP 재연결을 시도한다.</summary>
        private async Task<bool> ConnectAiTransportAsync(string host, int port, bool recovering, CancellationToken token)
        {
            var stopwatch = Stopwatch.StartNew();

            if (!recovering)
            {
                bool connected = await _context.AiDetectorClientService.ConnectAsync(host, port);

                token.ThrowIfCancellationRequested();

                if (connected && _context.AiDetectorClientService.IsConnected)
                {
                    return true;
                }
            }

            for (int retry = 1; retry <= AiReconnectAttempts; retry++)
            {
                token.ThrowIfCancellationRequested();

                SetAiConnectionStatus("Reconnecting", $"Retry {retry} of {AiReconnectAttempts}.", retry);

                int waitMs = (int)Math.Max(0, retry * AiReconnectIntervalMs - stopwatch.ElapsedMilliseconds);

                await Task.Delay(waitMs, token);

                token.ThrowIfCancellationRequested();

                ConsoleLogHelper.State("AI TCP", $"Reconnect attempt {retry}/{AiReconnectAttempts}");

                bool connected = await _context.AiDetectorClientService.ConnectAsync(host, port);

                token.ThrowIfCancellationRequested();

                if (connected && _context.AiDetectorClientService.IsConnected)
                {
                    return true;
                }
            }

            ConsoleLogHelper.Warning("AI TCP", $"Reconnect exhausted / ATTEMPTS={AiReconnectAttempts}");

            return false;
        }

        /// <summary>연결 후 기존 RTSP, 모델, 매핑 초기화를 순서대로 실행한다.</summary>
        private async Task InitializeAiConnectionAsync(string host, CancellationToken token)
        {
            bool rtspApplied = await RequestAiDetectorRtspAddressSetAsync();

            token.ThrowIfCancellationRequested();

            if (!rtspApplied)
            {
                _context.AiSettingStatusText = "[AI] RTSP Apply Failed";

                SetAiConnectionStatus("Connected", "RTSP address update failed.");

                return;
            }

            await Task.Delay(300, token);

            SetAiConnectionStatus("Connected", "Loading detector models.");

            int modelListRevision = _aiModelListRevision;

            bool hasSettings = await RequestAiDetectorInfoAsync() &&
                !token.IsCancellationRequested && await RequestAiDetectorRtspAddressAsync() &&
                !token.IsCancellationRequested && await RequestAiDetectorOnnxListAsync(host, token);

            token.ThrowIfCancellationRequested();

            if (!hasSettings)
            {
                _context.AiSettingStatusText = "[AI] Initial Setting Incomplete";

                SetAiConnectionStatus("Connected", "Detector model request failed.");

                return;
            }

            // ONNX 목록 응답이 UI 기본 선택으로 반영된 뒤 기존 Mapping을 전송한다.
            await WaitForInitialAiModelSelectionAsync(token);

            bool hasMapping = await RequestAiDetectorMappingSetAsync() && !token.IsCancellationRequested &&
                await RequestAiDetectorMappingAsync();

            token.ThrowIfCancellationRequested();

            if (!hasMapping)
            {
                _context.AiSettingStatusText = "[AI] Initial Setting Incomplete";

                SetAiConnectionStatus("Connected", "Detector mapping could not be confirmed.");

                return;
            }

            // CMD56 원본 크기 알림을 놓친 경우를 보완하기 위해 EO/IR을 1회 조회한다.
            await RequestAiDetectorRtspVideoSizeAsync(0);

            token.ThrowIfCancellationRequested();

            await RequestAiDetectorRtspVideoSizeAsync(1);

            token.ThrowIfCancellationRequested();

            if (_context.AiDetectorClientService.IsConnected)
            {
                _context.AiSettingStatusText = "[AI] Connect / Setting Complete";

                SetAiConnectionStatus("Connected", modelListRevision == _aiModelListRevision || _context.AiOnnxList.Count == 0
                    ? "Detector model list unconfirmed." : "");
            }
        }

        /// <summary>
        /// 2026-08-31: 최초 연결의 ONNX 목록 응답과 기본 모델 선택 완료를 제한 시간 동안 기다린다. 응답이 늦거나 모델이 없는 경우에는
        /// 기존 선택값으로 계속 연결한다.
        /// </summary>
        internal async Task WaitForInitialAiModelSelectionAsync(CancellationToken token)
        {
            const string DefaultModelName = "Real-Time-Smoke-Fire-Detection-YOLO11n-main.onnx";

            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (_context.AiOnnxList.Any(model => string.Equals(model.FileName, DefaultModelName, StringComparison.OrdinalIgnoreCase)) && _context.AiRtsp0OnnxIndex == _context.AiRtsp1OnnxIndex)
                {
                    return;
                }

                await Task.Delay(75, token);
            }

            ConsoleLogHelper.Warning("AI DETECTOR", "Default smoke model selection timeout; current mapping will be used");
        }

        /// <summary>
        /// [AI DISCONNECT] 버튼 기준 수동 연결 해제 자동 재연결 요청을 함께 중단하여 사용자가 다시 [AI CONNECT]를 누르기
        /// 전에는 AI Agent에 재접속하지 않는다.
        /// </summary>
        internal void DisconnectAiAgent()
        {
            _context.StopAutoTracking("DisconnectAiAgent");

            Interlocked.Increment(ref _aiManualConnectionGeneration);

            _aiConnectionCts?.Cancel();

            // 전체 해제는 단순 통신 상태 변경이 아니라 사용자의 기능 해제 요청이다.
            // AI 소켓이 이미 끊겨 있어도 소켓 정리 전에 기능 해제를 적용한다.
            TryRunAiUiAction(() =>
            {
                _context.IsThermalFireDetectionEnabled = false;
                _context.IsSmokeDetectionEnabled = false;
                _context.IsFireDiagnosticEnabled = false;
                _context.IsSmokeDiagnosticEnabled = false;
                _context.IsAutoTrackingEnabled = false;

                _context.ClearDisabledVisionEvents(true);

                _context.ClearDisabledVisionEvents(false);
            }, "AI/VP manual disconnect all-off");

            _context.AiPowerStatusText = "OFF";
            _context.AiSettingStatusText = "[AI] Disconnecting...";
            SetAiConnectionStatus("Disconnected");

            try
            {
                _context.AiDetectorClientService.StopAutoReconnect();

                _context.AiDetectorClientService.Disconnect();

                ResetAiRtspVideoSizes();

                // 2026-08-25: 수동 연결 해제 즉시 EO/IR BBox와 AI ACTIVE 상태를 정리한다.
                ClearAiDetectionState("Manual disconnect");

                _context.SetFireSmokeDetectorsForAiConnection(false, "AI manual disconnect");

                _context.AiSettingStatusText = "[AI] Disconnected";

                ConsoleLogHelper.Command("AI DETECTOR", "Manual disconnect completed / Detection overlay cleared");
            }
            catch (Exception ex)
            {
                ClearAiDetectionState("Manual disconnect exception fallback");

                _context.SetFireSmokeDetectorsForAiConnection(false, "AI disconnect exception");

                _context.AiSettingStatusText = "[AI] Disconnect Incomplete";
                SetAiConnectionStatus("Disconnected", "Check disconnection status.");

                ConsoleLogHelper.Error("AI DETECTOR", "Manual disconnect exception", ex);
            }
        }

        /// <summary>
        /// [AI Detector Agent] [TCP] 수신 [Packet] 처리 함수 공통 [Packet] 구조를 먼저 검증한 뒤, [CMD] 값에
        /// 따라 응답 처리 함수를 분기한다.
        /// </summary>
        internal void OnAiDetectorPacketReceived(byte[] packet, DateTime receiveTime)
        {
            // [AI Detector] 공통 [Packet] 구조 파싱
            //
            // [STX] / [CMD] / [SIZE] / [Payload] / [Checksum] / [ETX] 검증 후,
            // [CMD]와 [Payload]를 추출한다.
            //
            if (!_context.AiDetectorPacketParser.TryParseCommonPacket(packet, out string command, out string payload))
            {
                return;
            }

            // [CMD] 기준 응답 분기
            //
            // [CMD 51] : [AI Detector Info] 응답
            // [CMD 52] : [RTSP] 주소 조회 응답
            // [CMD 53] : [ONNX] 목록 조회 응답
            // [CMD 54] : [RTSP] / [ONNX] Mapping 조회 응답
            // [CMD 55] : 탐지데이터 응답
            // [CMD 56] : RTSP 원본 영상 크기 응답 또는 비동기 알림
            //
            switch (command)
            {
                case "50":

                    // [CMD 50] 설정 요청 결과 응답
                    //
                    // [CMD 02] RTSP 주소 설정,
                    // [CMD 05] RTSP / ONNX Mapping 설정 등
                    // 설정 계열 요청 이후 수신되는 결과 Packet.
                    //
                    // 현재 확인 기준:
                    // Payload "o" => 설정 성공
                    // 그 외 값       => Agent 응답 원문 출력
                    //
                    if (payload == "o")
                    {
                        Console.WriteLine();

                        Console.WriteLine("[AI DETECTOR RESPONSE] [CMD 50] Setting Result : OK");

                        _context.AiSettingStatusText = "[AI] Setting Result : OK";

                        Console.WriteLine();
                    }
                    else
                    {
                        Console.WriteLine();

                        Console.WriteLine($"[AI DETECTOR RESPONSE] [CMD 50] Setting Result : {payload}");

                        _context.AiSettingStatusText = $"[AI] Setting Result : {payload}";

                        Console.WriteLine();
                    }

                    break;
                case "51":
                    HandleAiDetectorInfoResponse(payload);
                    break;
                case "52":
                    HandleAiDetectorRtspResponse(payload);
                    break;
                case "53":
                    HandleAiDetectorOnnxResponse(payload);
                    break;
                case "54":
                    HandleAiDetectorMappingResponse(payload);
                    break;
                case "55":
                    HandleAiDetectorDetectionPacket(packet, receiveTime);
                    break;
                case "56":
                    HandleAiDetectorRtspVideoSizeResponse(payload, receiveTime);
                    break;
                case "99":
                    ConsoleLogHelper.Warning("AI DETECTOR RESPONSE", "CMD=99 / MESSAGE=" + payload);
                    break;
                default:
                    Console.WriteLine($"[AI DETECTOR] Unknown CMD : {command}, Payload : {payload}");
                    break;
            }
        }

        /// <summary>
        /// [CMD 55] 탐지데이터 [Packet] 처리 [AiDetectorPacketParser]에서 [AiDetectionResult]로 변환한
        /// 뒤, 화면 [Bounding Box] 반영 및 로그 출력을 수행한다.
        /// </summary>
        internal void HandleAiDetectorDetectionPacket(byte[] packet, DateTime receiveTime)
        {
            // 2026-08-25: Disconnect 이후 도착한 지연 CMD 55가 BBox를 다시 만들지 못하게 한다.
            if (_context.AiPowerStatusText != "ON")
            {
                return;
            }

            if (!_context.AiDetectorPacketParser.TryParseDetectionPacket(packet, out AiDetectionResult result))
            {
                return;
            }

            // 2026-10-01: 장비 전원 차단 뒤 지연 수신된 AI Packet이
            // 이미 Blackout된 화면 위에 BBox를 다시 생성하지 못하게 한다.
            bool isTargetFrameAvailable = result.RtspIndex == 0 ? _context.IsEoFrameDisplayed : result.RtspIndex == 1 && _context.IsIrFrameDisplayed;

            if (!isTargetFrameAvailable)
            {
                return;
            }

            HandleAiDetectionResult(result, receiveTime);
        }

        /// <summary>
        /// 접속 및 RTSP URL 변경 때 이전 원본 크기를 무효화한다.
        /// </summary>
        internal void ResetAiRtspVideoSizes()
        {
            _context.StopAutoTracking("ResetAiRtspVideoSizes");

            lock (_aiRtspVideoSizeSync)
            {
                _aiRtspVideoSizes.Clear();

                _aiRtspVideoSizeErrorActive = false;
            }
        }

        /// <summary>
        /// v2.91 CMD56의 RTSP 원본 영상 크기를 검증하고 최신값을 보관한다. 로컬 FFmpeg 해상도는 실제 표시 영상의 기준이므로 이
        /// 값으로 덮어쓰지 않는다.
        /// </summary>
        internal void HandleAiDetectorRtspVideoSizeResponse(string payload, DateTime receiveTime)
        {
            if (!_context.AiDetectorPacketParser.TryParseRtspVideoSizePayload(payload, out int rtspIndex, out int width, out int height))
            {
                if (!_aiRtspVideoSizeErrorActive)
                {
                    _aiRtspVideoSizeErrorActive = true;

                    ConsoleLogHelper.Warning("AI RTSP VIDEO SIZE", "CMD=56 / RESULT=INVALID_PAYLOAD / PAYLOAD=" + payload);
                }

                return;
            }

            _aiRtspVideoSizeErrorActive = false;

            lock (_aiRtspVideoSizeSync)
            {
                _aiRtspVideoSizes[rtspIndex] = Tuple.Create(width, height, receiveTime);
            }

            bool available = width > 0 && height > 0;

            ConsoleLogHelper.State("AI RTSP VIDEO SIZE", $"CMD=56 / INDEX={rtspIndex} / WIDTH={width} / HEIGHT={height} / AVAILABLE={available}");

            int localWidth = rtspIndex == 0 ? _context.EoVideoWidth : rtspIndex == 1 ? _context.IrVideoWidth : 0;

            int localHeight = rtspIndex == 0 ? _context.EoVideoHeight : rtspIndex == 1 ? _context.IrVideoHeight : 0;

            if (available && localWidth > 0 && localHeight > 0 && (localWidth != width || localHeight != height))
            {
                ConsoleLogHelper.Warning("AI RTSP VIDEO SIZE", $"SOURCE_SIZE_MISMATCH / INDEX={rtspIndex} / AI={width}x{height} / VIEWER={localWidth}x{localHeight}");
            }
        }

        /// <summary>
        /// [AI Detector] 탐지 결과 처리 함수 [AI Detector Agent]에서 파싱된 탐지 결과를 [RTSP Index] 기준으로
        /// 화면 [Bounding Box] 컬렉션에 반영한다. 현재 기준: [RTSP Index 0] =>; [EO] 화면 표시 [RTSP Index
        /// 1] =>; 수신은 하지만 [IR] 화면에는 표시하지 않음 현재 [AI Detector Agent]에서 [RTSP Index 0] / [1]
        /// 데이터가 모두 수신되므로, 데모 화면 기준상 [EO]에만 [Bounding Box]를 표시하고 [IR] [Bounding Box]는 항상
        /// 제거한다.
        /// </summary>
        internal void HandleAiDetectionResult(AiDetectionResult result, DateTime receiveTime, bool forcePrintLog = false)
        {
            /*
             * 2026-08-26: Dispatcher.Invoke는 UI가 파노라마 촬영 처리 중일 때
             * AI 수신 Thread까지 대기시켰다. 비동기 최신값 병합 Queue를 사용하여
             * 촬영 중에도 TCP 수신을 계속하고 UI 복귀 직후 최신 BBox를 반영한다.
             */
            bool containsDisplayDetection = result.Boxes.Any(box => box.NormalizedConfidence >= _context.AiDisplayConfidenceThreshold);

            int generation = Volatile.Read(ref _aiDetectionGeneration);

            // 추적은 표시용 검출 유지 정책과 분리하여 빈 프레임까지 최신값으로 전달한다.
            _context.QueueAutoTracking(result, receiveTime);

            QueueAiDetectionUiUpdate(result.RtspIndex, () =>
            {
                // 연결 해제·재연결 후 대기 중이던 결과로 경보를 되살리지 않는다.
                if (generation != Volatile.Read(ref _aiDetectionGeneration) || _context.AiPowerStatusText != "ON" || !(result.RtspIndex == 0 ? _context.IsEoFrameDisplayed : _context.IsIrFrameDisplayed))
                {
                    return;
                }

                // 2026-08-31: PTZ 이동·잔진동 프레임은 AI Agent가 SMOKE로
                // 오인할 수 있으므로 파노라마 안정 구간에서만 신규 AI 결과를 반영한다.
                if (_context.IsPanoramaMotionDetectionSuppressed())
                {
                    _context.ClearAiSmokeCandidateSnapshots();

                    List<AiEventTrack> motionClearedEvents = _context.ActiveAiEvents.Where(item => item.Value.RtspIndex == result.RtspIndex).Select(item => item.Value).ToList();

                    foreach (AiEventTrack motionClearedTrack in motionClearedEvents)
                    {
                        FireEventRecord motionClearedEvent = motionClearedTrack.Event;

                        motionClearedEvent.MarkCleared(receiveTime);

                        AppendFireEventAudit(motionClearedEvent, "PANORAMA_MOVE_CLEARED");

                        ConsoleLogHelper.State("AI EVENT", "AI event cleared for panorama motion / EVENT_ID=" + motionClearedEvent.EventId + " / CAMERA=" + motionClearedEvent.Camera);
                    }

                    foreach (string motionKey in _context.ActiveAiEvents.Where(item => item.Value.RtspIndex == result.RtspIndex).Select(item => item.Key).ToList())
                    {
                        _context.ActiveAiEvents.Remove(motionKey);
                    }

                    _context.ActiveAiCount = _context.ActiveAiEvents.Count;

                    _context.NotifyAiEventSummaryChanged();

                    if (result.RtspIndex == 0)
                    {
                        _context.EoDetectionBoxes.Clear();
                    }
                    else if (result.RtspIndex == 1)
                    {
                        _context.IrDetectionBoxes.Clear();
                    }

                    _context.NotifyFireSmokeWarningStateChanged(result.RtspIndex);

                    return;
                }

                // 2026-08-31: 현재 RTSP Mapping과 모델 클래스 목록으로 Class Index를 실제 명칭으로 해석한다.
                ResolveAiDetectionClassNames(result);

                _context.UpdateAiSmokeCandidateSnapshot(result, receiveTime);

                switch (result.RtspIndex)
                {
                    case 0:
                        if (!_context.IsEoFrameDisplayed)
                        {
                            return;
                        }

                        _context.UpdateAiDetectionEvent(result, receiveTime);

                        // [RTSP Index 0]
                        //
                        // 현재 [AI Detector Agent] 설정 기준:
                        // [RTSP Index 0] => [ONNX Index 1] [best_uav.onnx]
                        //
                        // [Drone] 전용 탐지 결과로 사용되며,
                        // [EO] 화면에 [Bounding Box]를 표시한다.
                        // [AI Detector] 표시 대상 [Bounding Box] 생성
                        //
                        // [Confidence] 기준 필터링 후
                        // [ConvertBoxForDisplay()]를 사용하여
                        // 현재 [EO] 영상 해상도 및 [Zoom] 상태가 반영된
                        // 화면 표시용 좌표로 변환한다.
                        //
                        List<AiDetectionBox> rtspIndex0DisplayBoxes = result.Boxes
                            .Where(box => box.NormalizedConfidence >= _context.AiDisplayConfidenceThreshold)
                            .Select((box, index) =>
                            {
                                // 2026-08-26: 화면에 남은 객체 기준으로 1부터 순번을 부여한다.
                                box.DisplayOrder = index + 1;

                                return ConvertBoxForDisplay(box, _context.EoVideoWidth, _context.EoVideoHeight);
                            })
                            .ToList();

                        UpdateDetectionBoxes(_context.EoDetectionBoxes, rtspIndex0DisplayBoxes, 0, receiveTime);
                        break;
                    case 1:
                        if (!_context.IsIrFrameDisplayed)
                        {
                            return;
                        }

                        _context.UpdateAiDetectionEvent(result, receiveTime);

                        // [RTSP Index 1]
                        //
                        // 현재 [AI Detector Agent] 설정 기준:
                        // [RTSP Index 1] => [ONNX Index 2] [best_yolov7.onnx]
                        //
                        // [YOLOv7] 탐지 결과로 사용되며,
                        // [IR] 화면에 [Bounding Box]를 표시한다.
                        // [AI Detector] 표시 대상 [Bounding Box] 생성
                        //
                        // [Confidence] 기준 필터링 후
                        // [ConvertBoxForDisplay()]를 사용하여
                        // 현재 [IR] 영상 해상도 및 [Zoom] 상태가 반영된
                        // 화면 표시용 좌표로 변환한다.
                        //
                        List<AiDetectionBox> rtspIndex1DisplayBoxes = result.Boxes
                            .Where(box => box.NormalizedConfidence >= _context.AiDisplayConfidenceThreshold)
                            .Select((box, index) =>
                            {
                                // 2026-08-26: EO와 동일한 AI BBox 순번 정책을 IR에도 적용한다.
                                box.DisplayOrder = index + 1;

                                return ConvertBoxForDisplay(box, _context.IrVideoWidth, _context.IrVideoHeight);
                            })
                            .ToList();

                        UpdateDetectionBoxes(_context.IrDetectionBoxes, rtspIndex1DisplayBoxes, 1, receiveTime);
                        break;
                    default:
                        Console.WriteLine($"[AI DETECT] Unknown RTSP Index : {result.RtspIndex}");
                        break;
                }
            }, containsDisplayDetection);

            // 탐지 객체 존재 여부
            //
            // 객체가 없는 경우에는
            // Console 출력만 생략한다.
            //
            bool hasDetection = result.DetectionCount > 0 || result.Boxes.Count > 0;

            bool canPrintAiLog = hasDetection && (forcePrintLog || CanPrintAiDetectorLog());

            // [AI Detector] 탐지 [Packet]은 매우 빠르게 들어오므로,
            // 일정 시간 이내라면 [Console] 출력만 생략한다.
            //
            // 실제 수신 / 파싱 / 화면 반영은 계속 수행된다.
            //
            if (canPrintAiLog)
            {
                ConsoleLogHelper.PrintLine();

                Console.WriteLine("[AI DETECTOR PACKET] Detection Data");

                Console.WriteLine();

                Console.WriteLine($"[AI DETECT] [Frame Time]   : {result.FrameTime}");

                Console.WriteLine($"[AI DETECT] [Inference ms] : {result.InferenceMs}");

                Console.WriteLine($"[AI DETECT] [RTSP Index]   : {result.RtspIndex}");

                Console.WriteLine($"[AI DETECT] [Count]        : {result.DetectionCount}");

                Console.WriteLine($"[AI DETECT] [Box Count]    : {result.Boxes.Count}");

                for (int i = 0; i < result.Boxes.Count; i++)
                {
                    AiDetectionBox box = result.Boxes[i];

                    Console.WriteLine($"[AI BOX #{i + 1}] [ID] {box.ObjectId}, " + $"[Class] {box.ClassIndex}, " + $"[Confidence] {box.NormalizedConfidence * 100:F1}%, " + $"[Box] {box.Left}, {box.Top}, {box.Right}, {box.Bottom}");
                }

                ConsoleLogHelper.PrintLine();
            }
        }

        /// <summary>
        /// 채널별 최신 탐지 화면 갱신을 병합하고 Dispatcher 실행을 한 번만 예약한다.
        /// </summary>
        internal void QueueAiDetectionUiUpdate(int rtspIndex, Action updateAction, bool containsDetection)
        {
            bool shouldSchedule = false;

            lock (_aiUiUpdateSync)
            {
                if (_isApplicationShutdownRequested)
                {
                    return;
                }

                if (_pendingAiUiUpdates.ContainsKey(rtspIndex))
                {
                    _coalescedAiUiUpdateCount++;

                    bool pendingHasDetection = _pendingAiUiUpdateHasDetection.TryGetValue(rtspIndex, out bool pendingValue) && pendingValue;

                    // 2026-09-02: UI가 바쁜 순간 검출 Frame 직후의 빈 Frame이
                    // pending 작업을 덮어써 BBox가 한 번도 보이지 않는 현상을 막는다.
                    if (pendingHasDetection && !containsDetection)
                    {
                        return;
                    }
                }

                _pendingAiUiUpdates[rtspIndex] = updateAction;

                _pendingAiUiUpdateHasDetection[rtspIndex] = containsDetection;

                if (!_isAiUiDrainScheduled)
                {
                    _isAiUiDrainScheduled = true;
                    shouldSchedule = true;
                }
            }

            if (!shouldSchedule)
            {
                return;
            }

            Application application = Application.Current;

            Dispatcher dispatcher = application?.Dispatcher;

            if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                ResetPendingAiUiUpdates();

                return;
            }

            try
            {
                dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(_context.DrainPendingAiUiUpdatesCallback));
            }
            catch (Exception ex)
            {
                ResetPendingAiUiUpdates();

                if (!_isApplicationShutdownRequested)
                {
                    ConsoleLogHelper.Error("AI UI / DISPATCH", "Detection UI update scheduling failed", ex);
                }
            }
        }

        /// <summary>
        /// 채널별로 모아 둔 최신 AI 화면 갱신을 UI 스레드에서 실행하고 대기 상태를 비운다.
        /// </summary>
        internal void DrainPendingAiUiUpdates()
        {
            List<Action> pendingActions;

            int coalescedCount;

            lock (_aiUiUpdateSync)
            {
                if (_isApplicationShutdownRequested)
                {
                    _pendingAiUiUpdates.Clear();

                    _pendingAiUiUpdateHasDetection.Clear();

                    _isAiUiDrainScheduled = false;
                    _coalescedAiUiUpdateCount = 0;

                    return;
                }

                pendingActions = _pendingAiUiUpdates.OrderBy(item => item.Key).Select(item => item.Value).ToList();

                _pendingAiUiUpdates.Clear();

                _pendingAiUiUpdateHasDetection.Clear();

                _isAiUiDrainScheduled = false;
                coalescedCount = _coalescedAiUiUpdateCount;
                _coalescedAiUiUpdateCount = 0;
            }

            foreach (Action pendingAction in pendingActions)
            {
                try
                {
                    pendingAction();
                }
                catch (Exception ex)
                {
                    ConsoleLogHelper.Error("AI UI / DISPATCH", "Detection UI update failed", ex);
                }
            }

            // 2026-08-26: 최신 프레임 병합은 유지하되 큰 적체만 기록하여 UI/디스크 부하를 줄인다.
            if (coalescedCount >= 25)
            {
                ConsoleLogHelper.State("AI UI / DISPATCH", "Latest detection state restored after UI delay / CHANNELS=" + pendingActions.Count + " / COALESCED=" + coalescedCount);
            }
        }

        /// <summary>
        /// 대기 중인 AI 화면 갱신과 병합 횟수·예약 상태를 잠금 안에서 초기화한다.
        /// </summary>
        internal void ResetPendingAiUiUpdates()
        {
            lock (_aiUiUpdateSync)
            {
                _pendingAiUiUpdates.Clear();

                _pendingAiUiUpdateHasDetection.Clear();

                _isAiUiDrainScheduled = false;
                _coalescedAiUiUpdateCount = 0;
            }
        }

        /// <summary>
        /// 2026-08-26: Application/Dispatcher 종료 상태를 확인한 뒤 UI 작업을 수행한다. 종료 이후 지연
        /// Callback이 Application.Current를 참조하여 발생하던 예외를 방지한다.
        /// </summary>
        internal bool TryRunAiUiAction(Action action, string operationName)
        {
            if (_isApplicationShutdownRequested)
            {
                return false;
            }

            Application application = Application.Current;

            Dispatcher dispatcher = application?.Dispatcher;

            if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return false;
            }

            try
            {
                if (dispatcher.CheckAccess())
                {
                    action();
                }
                else
                {
                    dispatcher.Invoke(action);
                }

                return true;
            }
            catch (Exception ex)
            {
                if (!_isApplicationShutdownRequested)
                {
                    ConsoleLogHelper.Error("AI UI / DISPATCH", operationName + " failed", ex);
                }

                return false;
            }
        }

        /// <summary>
        /// 2026-08-26: 메인 창 종료 전에 AI 수신, 이벤트 Timer와 장비 연결을 정리한다. 종료 뒤 Dispatcher Callback
        /// 및 Application.Current null 참조를 차단한다.
        /// </summary>
        internal void ShutdownForApplicationExit()
        {
            _context.StopAutoTracking("ShutdownForApplicationExit");

            lock (_aiUiUpdateSync)
            {
                if (_isApplicationShutdownRequested)
                {
                    return;
                }

                _isApplicationShutdownRequested = true;

                _pendingAiUiUpdates.Clear();

                _pendingAiUiUpdateHasDetection.Clear();

                _isAiUiDrainScheduled = false;
                _coalescedAiUiUpdateCount = 0;
            }

            ConsoleLogHelper.State("APPLICATION / SHUTDOWN", "ViewModel resource cleanup started");

            _aiConnectionCts?.Cancel();

            try
            {
                _context.TestProgramEventTimer?.Stop();
            }
            catch (Exception ex)
            {
                ConsoleLogHelper.Error("APPLICATION / SHUTDOWN", "Event timer stop failed", ex);
            }

            try
            {
                _context.AiDetectorClientService.PacketReceived -= _context.OnAiDetectorPacketReceivedCallback;

                _context.AiDetectorClientService.StopAutoReconnect();

                _context.AiDetectorClientService.Disconnect();
            }
            catch (Exception ex)
            {
                ConsoleLogHelper.Error("APPLICATION / SHUTDOWN", "AI detector cleanup failed", ex);
            }

            try
            {
                _context.Disconnect();
            }
            catch (Exception ex)
            {
                ConsoleLogHelper.Error("APPLICATION / SHUTDOWN", "Device/video cleanup failed", ex);

                _context.Cts?.Cancel();

                _context.ControlAgentReconnectCts?.Cancel();

                _context.VideoReconnectCts?.Cancel();
            }

            ConsoleLogHelper.State("APPLICATION / SHUTDOWN", "ViewModel resource cleanup completed");
        }

        /// <summary>
        /// [CMD 51] [AI Detector Info] 응답 처리 현재는 응답 [Payload] 구조 확인 단계이므로 [Raw Payload]를
        /// [Console]에 출력한다.
        /// </summary>
        internal void HandleAiDetectorInfoResponse(string payload)
        {
            ConsoleLogHelper.PrintLine();

            Console.WriteLine("[AI DETECTOR RESPONSE] [CMD 51] Detector Info");

            Console.WriteLine("[AI PAYLOAD] " + payload);

            ConsoleLogHelper.PrintLine();
        }

        /// <summary>
        /// [CMD 52] [RTSP] 주소 조회 응답 처리 현재는 응답 [Payload] 구조 확인 단계이므로 [Raw Payload]를
        /// [Console]에 출력한다.
        /// </summary>
        internal void HandleAiDetectorRtspResponse(string payload)
        {
            ConsoleLogHelper.PrintLine();

            Console.WriteLine("[AI DETECTOR RESPONSE] [CMD 52] RTSP List");

            Console.WriteLine();

            List<AiRtspInfo> rtspList = _context.AiDetectorPacketParser.ParseRtspListPayload(payload);

            foreach (AiRtspInfo rtsp in rtspList)
            {
                Console.WriteLine($"[RTSP] [Index] {rtsp.Index}, [URL] {ConsoleLogHelper.MaskRtspPassword(rtsp.Url)}");
            }

            // [AI Detector Agent][RTSP] 조회 결과를 [UI Collection]에 반영
            UpdateAiRtspList(rtspList);

            ConsoleLogHelper.PrintLine();
        }

        /// <summary>
        /// [CMD 53] [ONNX] 목록 조회 응답 처리 현재는 응답 [Payload] 구조 확인 단계이므로 [Raw Payload]를
        /// [Console]에 출력한다.
        /// </summary>
        internal void HandleAiDetectorOnnxResponse(string payload)
        {
            ConsoleLogHelper.PrintLine();

            Console.WriteLine("[AI DETECTOR RESPONSE] [CMD 53] ONNX List");

            List<AiOnnxInfo> onnxList = _context.AiDetectorPacketParser.ParseOnnxListPayload(payload);

            foreach (AiOnnxInfo onnx in onnxList)
            {
                Console.WriteLine($"[ONNX] [Index] {onnx.Index}, " + $"[File] {onnx.FileName}, " + $"[Classes] {string.Join(", ", onnx.Classes)}");
            }

            // [AI Detector Agent] [ONNX] 조회 결과를 [UI Collection]에 반영
            UpdateAiOnnxList(onnxList);

            ConsoleLogHelper.PrintLine();
        }

        /// <summary>
        /// [CMD 54] / [CMD 56] [RTSP] / [ONNX] Mapping 응답 처리 현재는 응답 [Payload] 구조 확인 단계이므로
        /// [Raw Payload]를 [Console]에 출력한다.
        /// </summary>
        internal void HandleAiDetectorMappingResponse(string payload)
        {
            ConsoleLogHelper.PrintLine();

            Console.WriteLine("[AI DETECTOR RESPONSE] Mapping Info");

            Console.WriteLine();

            List<AiMappingInfo> mappingList = _context.AiDetectorPacketParser.ParseMappingPayload(payload);

            foreach (AiMappingInfo mapping in mappingList)
            {
                Console.WriteLine($"[MAPPING] [RTSP] {mapping.RtspIndex}, " + $"[ONNX] {mapping.OnnxIndex}, " + $"[Confidence] {mapping.Confidence:F2}, " + $"[IOU] {mapping.Iou:F2}");
            }

            // [AI Detector Agent] [RTSP] / [ONNX] Mapping 조회 결과를 [UI Collection]에 반영
            UpdateAiMappingList(mappingList);

            ConsoleLogHelper.PrintLine();
        }

        /// <summary>
        /// [AI Detector Info] 조회 요청 요청 [CMD 01] 응답 [CMD 51]
        /// </summary>
        internal async Task<bool> RequestAiDetectorInfoAsync()
        {
            byte[] packet = _context.AiPacketBuilder.BuildAiDetectorInfoRequest();

            return await _context.AiDetectorClientService.SendAsync(packet);
        }

        /// <summary>
        /// [AI Detector Agent] [RTSP] 주소 설정 요청 UI에서 입력한 [RTSP 0] / [RTSP 1] 주소를 [AI
        /// Detector Agent]에 전달한다.
        /// </summary>
        internal async Task<bool> RequestAiDetectorRtspAddressSetAsync()
        {
            string eoAddress = _context.AiRtsp0Address?.Trim();

            string irAddress = _context.AiRtsp1Address?.Trim();

            if (!IsValidRtspAddress(eoAddress) || !IsValidRtspAddress(irAddress) || string.Equals(eoAddress, irAddress, StringComparison.OrdinalIgnoreCase))
            {
                _context.AiSettingStatusText = "RTSP CONFIG ERROR";

                ConsoleLogHelper.Warning("AI RTSP CONFIG ERROR", "Invalid or duplicated EO/IR RTSP URL");

                return false;
            }

            // [Viewer] 영상 연결 주소 갱신
            //
            // 이후 장비 연결 해제 후 다시 연결하면
            // 변경된 RTSP 주소로 [EO] / [IR] 영상 연결을 시도한다.
            //
            _context.EoSourceAddress = eoAddress;
            _context.IrSourceAddress = irAddress;
            _context.SelectedEoRtspSourceState = _context.SelectedAiEoRtspSource;
            _context.SelectedIrRtspSourceState = _context.SelectedAiIrRtspSource;

            _context.SaveRtspCommunicationSettings();

            _context.OnPropertyChanged(nameof(_context.EoSourceAddress));

            _context.OnPropertyChanged(nameof(_context.IrSourceAddress));

            byte[] packet = _context.AiPacketBuilder.BuildRtspAddressSetRequest(_context.AiRtsp0Address, _context.AiRtsp1Address);

            ResetAiRtspVideoSizes();

            return await _context.AiDetectorClientService.SendAsync(packet);
        }

        /// <summary>
        /// [RTSP] 주소 조회 요청 요청 [CMD 03] 응답 [CMD 52]
        /// </summary>
        internal async Task<bool> RequestAiDetectorRtspAddressAsync()
        {
            byte[] packet = _context.AiPacketBuilder.BuildRtspAddressRequest();

            return await _context.AiDetectorClientService.SendAsync(packet);
        }

        /// <summary>
        /// [ONNX/HEF] 파일 목록 조회 요청 2026-08-25: 웹 설정 API(5101/api/config)를 우선 사용한다. HTTP
        /// 조회가 실패하거나 모델이 없을 때만 기존 TCP CMD 04/53으로 복귀한다.
        /// </summary>
        internal Task<bool> RequestAiDetectorOnnxListAsync()
        {
            return RequestAiDetectorOnnxListAsync(_context.AiControlAgentIpState, CancellationToken.None);
        }

        /// <summary>연결에서 지정한 서버의 모델 목록을 조회하고 필요 시 기존 TCP 요청을 보낸다.</summary>
        private async Task<bool> RequestAiDetectorOnnxListAsync(string host, CancellationToken token)
        {
            if (await TryLoadAiDetectorModelListFromHttpAsync(host, token))
            {
                return true;
            }

            token.ThrowIfCancellationRequested();

            byte[] packet = _context.AiPacketBuilder.BuildOnnxListRequest();

            ConsoleLogHelper.Warning("AI MODEL / HTTP", "HTTP model list unavailable; TCP CMD 04 fallback requested");

            return await _context.AiDetectorClientService.SendAsync(packet);
        }

        /// <summary>
        /// 2026-08-25: AI 웹 뷰어 설정 API에서 ONNX/HEF 파일명을 읽어 기존 AiOnnxList에 반영한다. 모델 파일 자체는
        /// 다운로드하지 않는다.
        /// </summary>
        private async Task<bool> TryLoadAiDetectorModelListFromHttpAsync(string host, CancellationToken token)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(host))
                {
                    return false;
                }

                Uri configUri = new UriBuilder(Uri.UriSchemeHttp, host.Trim(), 5101, "api/config").Uri;

                using (HttpClientHandler handler = new HttpClientHandler
                {
                    UseProxy = false
                }

                )
                using (HttpClient client = new HttpClient(handler))
                {
                    client.Timeout = TimeSpan.FromSeconds(3);

                    using (HttpResponseMessage response = await client.GetAsync(configUri, token))
                    {
                        response.EnsureSuccessStatusCode();

                        string json = await response.Content.ReadAsStringAsync();

                        token.ThrowIfCancellationRequested();

                        List<AiOnnxInfo> models = ParseAiModelsFromHttpConfig(json);

                        if (models.Count == 0)
                        {
                            ConsoleLogHelper.Warning("AI MODEL / HTTP", "Config response contained no ONNX/HEF model names");

                            return false;
                        }

                        UpdateAiOnnxList(models);

                        ConsoleLogHelper.State("AI MODEL / HTTP", "Model and class list loaded / HOST=" + host + " / PORT=5101 / COUNT=" + models.Count + " / CLASS_COUNT=" + models.Sum(model => model.Classes.Count));

                        return true;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                ConsoleLogHelper.Error("AI MODEL / HTTP", "Model list request failed; TCP fallback will be used", exception);

                return false;
            }
        }

        /// <summary>
        /// 2026-08-31: AI 설정 API의 models 배열에서 파일명과 클래스 배열을 함께 읽는다. 배열 순서를 ONNX Index로
        /// 유지하여 CMD 54/56 Mapping과 정확히 대응시킨다.
        /// </summary>
        internal static List<AiOnnxInfo> ParseAiModelsFromHttpConfig(string json)
        {
            List<AiOnnxInfo> models = new List<AiOnnxInfo>();

            if (string.IsNullOrWhiteSpace(json))
            {
                return models;
            }

            MatchCollection objectMatches = Regex.Matches(json, @"\{(?<body>[^{}]*)\}", RegexOptions.Singleline);

            foreach (Match objectMatch in objectMatches)
            {
                string body = objectMatch.Groups["body"].Value;

                Match fileMatch = Regex.Match(body, @"""filename""\s*:\s*""(?<name>(?:\\.|[^""\\])*?\.(?:onnx|hef))""", RegexOptions.IgnoreCase);

                if (!fileMatch.Success)
                {
                    continue;
                }

                string rawName = Regex.Unescape(fileMatch.Groups["name"].Value).Replace("\\/", "/");

                int separatorIndex = Math.Max(rawName.LastIndexOf('/'), rawName.LastIndexOf('\\'));

                string fileName = separatorIndex >= 0 ? rawName.Substring(separatorIndex + 1) : rawName;

                AiOnnxInfo model = new AiOnnxInfo
                {
                    Index = models.Count,
                    FileName = fileName
                };

                Match classesMatch = Regex.Match(body, @"""classes""\s*:\s*\[(?<items>.*?)\]", RegexOptions.IgnoreCase | RegexOptions.Singleline);

                if (classesMatch.Success)
                {
                    MatchCollection classMatches = Regex.Matches(classesMatch.Groups["items"].Value, @"""(?<class>(?:\\.|[^""\\])*)""");

                    foreach (Match classMatch in classMatches)
                    {
                        string className = Regex.Unescape(classMatch.Groups["class"].Value).Trim();

                        if (!string.IsNullOrWhiteSpace(className))
                        {
                            model.Classes.Add(className);
                        }
                    }
                }

                models.Add(model);
            }

            return models;
        }

        /// <summary>
        /// [AI Detector Agent] [RTSP] / [ONNX] Mapping 설정 요청 UI에서 입력한 [RTSP 0] / [RTSP
        /// 1]별 [ONNX Index], [Confidence], [IOU] 값을 기준으로 [CMD 05] Packet을 송신한다.
        /// </summary>
        internal async Task<bool> RequestAiDetectorMappingSetAsync()
        {
            _context.StopAutoTracking("RequestAiDetectorMappingSetAsync");

            byte[] packet = _context.AiPacketBuilder.BuildRtspOnnxMappingSetRequest(_context.AiRtsp0OnnxIndex, _context.AiRtsp1OnnxIndex, _context.AiMappingConfidence, _context.AiMappingIou);

            return await _context.AiDetectorClientService.SendAsync(packet);
        }

        /// <summary>
        /// [RTSP] / [ONNX] Mapping 조회 요청 요청 [CMD 06] 응답 [CMD 54]
        /// </summary>
        internal async Task<bool> RequestAiDetectorMappingAsync()
        {
            byte[] packet = _context.AiPacketBuilder.BuildRtspOnnxMappingRequest();

            return await _context.AiDetectorClientService.SendAsync(packet);
        }

        /// <summary>
        /// v2.91 CMD07로 지정 RTSP Index의 원본 영상 크기를 조회한다.
        /// </summary>
        internal async Task<bool> RequestAiDetectorRtspVideoSizeAsync(int rtspIndex)
        {
            byte[] packet = _context.AiPacketBuilder.BuildRtspVideoSizeRequest(rtspIndex);

            bool sent = await _context.AiDetectorClientService.SendAsync(packet);

            ConsoleLogHelper.Command("AI RTSP VIDEO SIZE", $"CMD=07 / INDEX={rtspIndex} / SENT={sent}");

            return sent;
        }

        /// <summary>
        /// 2026-08-31: CMD 55의 RTSP Index와 Class Index를 현재 Mapping 및 모델별 클래스 목록에 연결한다. 조회
        /// 실패나 범위 초과 시 기존 Class n 표시를 유지한다.
        /// </summary>
        internal void ResolveAiDetectionClassNames(AiDetectionResult result)
        {
            if (result == null || result.Boxes == null)
            {
                return;
            }

            int selectedOnnxIndex = result.RtspIndex == 0 ? _context.AiRtsp0OnnxIndex : result.RtspIndex == 1 ? _context.AiRtsp1OnnxIndex : -1;

            AiMappingInfo mapping = _context.AiMappingList.LastOrDefault(item => item.RtspIndex == result.RtspIndex);

            int mappedOnnxIndex = mapping?.OnnxIndex ?? selectedOnnxIndex;

            AiOnnxInfo model = _context.AiOnnxList.FirstOrDefault(item => item.Index == mappedOnnxIndex);

            foreach (AiDetectionBox box in result.Boxes)
            {
                box.ModelFileName = model?.FileName;

                box.ResolvedClassName = model != null && box.ClassIndex >= 0 && box.ClassIndex < model.Classes.Count ? model.Classes[box.ClassIndex] : null;
            }
        }

        /// <summary>
        /// [AI Detector] 탐지 결과 [Bounding Box] 목록 갱신 기존 [Bounding Box] 목록을 초기화한 뒤, 새로 수신한
        /// 탐지 결과를 화면 표시용 [Collection]에 반영한다.
        /// </summary>
        internal void UpdateDetectionBoxes(ObservableCollection<AiDetectionBox> targetBoxes, List<AiDetectionBox> sourceBoxes, int rtspIndex, DateTime receiveTime)
        {
            bool hasDetection = sourceBoxes != null && sourceBoxes.Count > 0;

            DateTime lastDetectionTime = rtspIndex == 0 ? _lastEoAiDisplayDetectionTime : _lastIrAiDisplayDetectionTime;

            bool holdActive = !hasDetection && (receiveTime - lastDetectionTime).TotalMilliseconds >= 0 && (receiveTime - lastDetectionTime).TotalMilliseconds < AiDisplayHoldMilliseconds;

            SetAiDisplayHoldState(rtspIndex, holdActive);

            if (hasDetection)
            {
                if (rtspIndex == 0)
                {
                    _lastEoAiDisplayDetectionTime = receiveTime;
                }
                else
                {
                    _lastIrAiDisplayDetectionTime = receiveTime;
                }
            }

            // 2026-09-09: 객체별 Event Track을 단일 상태 원본으로 사용한다.
            // 이번 패킷에서 빠진 객체도 750ms Hold 동안 기존 BBox와 ACTIVE Event를 함께 유지한다.
            Dictionary<string, AiDetectionBox> merged = new Dictionary<string, AiDetectionBox>(StringComparer.Ordinal);

            foreach (AiDetectionBox box in sourceBoxes ?? new List<AiDetectionBox>())
            {
                merged[GetAiEventKey(rtspIndex, box)] = box;
            }

            foreach (AiDetectionBox previousBox in targetBoxes)
            {
                string key = GetAiEventKey(rtspIndex, previousBox);

                if (!merged.ContainsKey(key) && _context.ActiveAiEvents.ContainsKey(key))
                {
                    merged[key] = previousBox;
                }
            }

            targetBoxes.Clear();

            int displayOrder = 1;

            int frameWidth = Math.Max(1, rtspIndex == 0 ? _context.EoVideoWidth : _context.IrVideoWidth);

            int frameHeight = Math.Max(1, rtspIndex == 0 ? _context.EoVideoHeight : _context.IrVideoHeight);

            foreach (AiDetectionBox box in merged.Values.OrderBy(item => item.DetectionEventId))
            {
                box.DisplayOrder = displayOrder++;

                PrepareAiOverlayLayout(box, frameWidth, frameHeight);

                targetBoxes.Add(box);
            }

            // 2026-09-17: IR/EO 하이브리드 탐지에서 AI와 로컬 FIRE/SMOKE가
            // 같은 객체를 표시하면 AI BBox를 우선하고 로컬 중복 표시를 제거한다.
            SuppressLocalBoxesOverlappingAi(rtspIndex == 0 ? _context.EoFireSmokeDetectionBoxes : _context.IrFireSmokeDetectionBoxes, targetBoxes);

            // 2026-09-22: AI FIRE/FLAME/SMOKE BBox의 생성·유지·제거 상태를
            // 메인/분리 영상 상단 경고에 즉시 반영한다.
            _context.NotifyFireSmokeWarningStateChanged(rtspIndex);

#if DEBUG
            int channelEventCount = _context.ActiveAiEvents.Count(item => item.Value.RtspIndex == rtspIndex);

            if (targetBoxes.Count != channelEventCount)
            {
                ConsoleLogHelper.Warning("EVENT SYNC WARNING", "AI_BBOX_ACTIVE=" + targetBoxes.Count + " / AI_EVENT_ACTIVE=" + channelEventCount + " / CHANNEL=" + (rtspIndex == 0 ? "EO" : "IR"));
            }
#endif
        }

        /// <summary>
        /// 영상 크기에 맞춰 AI 사각형의 테두리·라벨 배치를 계산한다.
        /// </summary>
        internal static void PrepareAiOverlayLayout(AiDetectionBox box, int frameWidth, int frameHeight)
        {
            const int strokeInset = 2;

            const int labelHeight = 24;

            int left = Math.Max(strokeInset, Math.Min(frameWidth - strokeInset - 1, box.Left));

            int top = Math.Max(strokeInset, Math.Min(frameHeight - strokeInset - 1, box.Top));

            int right = Math.Max(left + 1, Math.Min(frameWidth - strokeInset, box.Right));

            int bottom = Math.Max(top + 1, Math.Min(frameHeight - strokeInset, box.Bottom));

            int labelWidth = Math.Max(40, Math.Min((int)Math.Ceiling(box.DisplayText.Length * 9.5 + 12.0), frameWidth - 4));

            int labelLeft = Math.Max(2, Math.Min(frameWidth - labelWidth - 2, left));

            int labelTop = top - labelHeight >= 2 ? top - labelHeight : Math.Max(2, Math.Min(frameHeight - labelHeight - 2, top + 2));

            int overlayLeft = Math.Min(left, labelLeft);

            int overlayTop = Math.Min(top, labelTop);

            box.OverlayLeft = overlayLeft;
            box.OverlayTop = overlayTop;

            box.OverlayWidth = Math.Max(1, Math.Max(right, labelLeft + labelWidth) - overlayLeft);

            box.OverlayHeight = Math.Max(1, Math.Max(bottom, labelTop + labelHeight) - overlayTop);

            box.BoxOffsetX = left - overlayLeft;

            box.BoxOffsetY = top - overlayTop;

            box.RenderWidth = right - left;

            box.RenderHeight = bottom - top;

            box.LabelOffsetX = labelLeft - overlayLeft;

            box.LabelOffsetY = labelTop - overlayTop;

            box.LabelWidth = labelWidth;
        }

        /// <summary>
        /// 잠시 유지할 AI 탐지 표시 상태를 설정한다.
        /// </summary>
        internal void SetAiDisplayHoldState(int rtspIndex, bool active)
        {
            bool previous = rtspIndex == 0 ? _isEoAiDisplayHoldActive : _isIrAiDisplayHoldActive;

            if (previous == active)
            {
                return;
            }

            if (rtspIndex == 0)
            {
                _isEoAiDisplayHoldActive = active;
            }
            else
            {
                _isIrAiDisplayHoldActive = active;
            }

            ConsoleLogHelper.State("AI BBOX HOLD", (active ? "Short detection gap retained" : "Hold ended") + " / CHANNEL=" + (rtspIndex == 0 ? "EO" : "IR") + " / HOLD_MS=" + AiDisplayHoldMilliseconds);
        }

        /// <summary>
        /// 2026-08-25: AI 연결 전환 또는 해제 시 화면 BBox와 ACTIVE 이벤트 상태를 UI Dispatcher에서 함께 정리하여
        /// 연결이 끊긴 뒤 이전 탐지 결과가 남지 않게 한다.
        /// </summary>
        internal void ClearAiDetectionState(string reason, bool writeAudit = true)
        {
            Interlocked.Increment(ref _aiDetectionGeneration);

            lock (_aiUiUpdateSync)
            {
                _pendingAiUiUpdates.Clear();

                _pendingAiUiUpdateHasDetection.Clear();
            }

            int eoBoxCount = 0;

            int irBoxCount = 0;

            int activeEventCount = 0;

            _context.ClearAiSmokeCandidateSnapshots();

            Action clearAction = () =>
            {
                eoBoxCount = _context.EoDetectionBoxes.Count;
                irBoxCount = _context.IrDetectionBoxes.Count;
                activeEventCount = _context.ActiveAiEvents.Count;

                _context.EoDetectionBoxes.Clear();

                _context.IrDetectionBoxes.Clear();

                _context.NotifyFireSmokeWarningStateChanged(0);

                _context.NotifyFireSmokeWarningStateChanged(1);

                _lastEoAiDisplayDetectionTime = DateTime.MinValue;
                _lastIrAiDisplayDetectionTime = DateTime.MinValue;
                _isEoAiDisplayHoldActive = false;
                _isIrAiDisplayHoldActive = false;

                DateTime clearedTime = DateTime.Now;

                foreach (AiEventTrack activeTrack in _context.ActiveAiEvents.Values.ToList())
                {
                    FireEventRecord activeEvent = activeTrack.Event;

                    activeEvent.MarkCleared(clearedTime);

                    try
                    {
                        if (writeAudit)
                        {
                            AppendFireEventAudit(activeEvent, "CLEARED");
                        }
                    }
                    catch (Exception auditException)
                    {
                        ConsoleLogHelper.Error("AI EVENT", "Disconnect audit write failed / EVENT_ID=" + activeEvent.EventId, auditException);
                    }
                }

                _context.ActiveAiEvents.Clear();

                _context.ActiveAiCount = 0;

                _context.NotifyAiEventSummaryChanged();
            };

            try
            {
                if (!TryRunAiUiAction(clearAction, "Detection state clear"))
                {
                    return;
                }

                ConsoleLogHelper.State("AI DETECTOR", "Detection state cleared / REASON=" + reason + " / EO_BOXES=" + eoBoxCount + " / IR_BOXES=" + irBoxCount + " / ACTIVE_EVENTS=" + activeEventCount);
            }
            catch (Exception ex)
            {
                ConsoleLogHelper.Error("AI DETECTOR", "Detection state clear failed / REASON=" + reason, ex);
            }
        }

        /// <summary>
        /// [AI Detector Agent] [RTSP] 조회 결과를 [UI Collection]에 반영한다.
        /// </summary>
        internal void UpdateAiRtspList(List<AiRtspInfo> rtspList)
        {
            TryRunAiUiAction(() =>
            {
                _context.AiRtspList.Clear();

                foreach (AiRtspInfo rtspInfo in rtspList)
                {
                    _context.AiRtspList.Add(rtspInfo);
                }
            }, "RTSP list update");
        }

        /// <summary>
        /// [AI Detector Agent] [ONNX] 조회 결과를 [UI Collection]에 반영한다.
        /// </summary>
        internal void UpdateAiOnnxList(List<AiOnnxInfo> onnxList)
        {
            TryRunAiUiAction(() =>
            {
                _context.AiOnnxList.Clear();

                foreach (AiOnnxInfo onnxInfo in onnxList)
                {
                    _context.AiOnnxList.Add(onnxInfo);
                }

                /*
                 * 2026-08-31: 최초 ONNX 목록 수신 시 EO와 IR 모두
                 * Real-Time Smoke/Fire 모델을 기본 Mapping으로 선택한다.
                 * 이후 사용자가 UI에서 변경한 값은 목록 새로 고침으로 덮어쓰지 않는다.
                 */
                if (!_hasAppliedDefaultAiModelMapping)
                {
                    AiOnnxInfo smokeDefault = _context.AiOnnxList.FirstOrDefault(model => string.Equals(model.FileName, "Real-Time-Smoke-Fire-Detection-YOLO11n-main.onnx", StringComparison.OrdinalIgnoreCase));

                    if (smokeDefault != null)
                    {
                        _context.AiRtsp0OnnxIndex = smokeDefault.Index;
                        _context.AiRtsp1OnnxIndex = smokeDefault.Index;
                    }

                    _hasAppliedDefaultAiModelMapping = true;

                    ConsoleLogHelper.State("AI DETECTOR", "Default model mapping selected / EO=" + (smokeDefault?.FileName ?? "CURRENT") + " / IR=" + (smokeDefault?.FileName ?? "CURRENT"));
                }

                // [ONNX] 목록 조회 후 선택값 보정
                //
                // 현재 선택된 [ONNX Index]가 목록에 없으면
                // 데모 기본 Mapping 기준으로 다시 설정한다.
                //
                if (!_context.AiOnnxList.Any(onnx => onnx.Index == _context.AiRtsp0OnnxIndex))
                {
                    _context.AiRtsp0OnnxIndex = _context.AiOnnxList.Any(onnx => onnx.Index == 1) ? 1 : _context.AiOnnxList.FirstOrDefault()?.Index ?? 0;
                }

                if (!_context.AiOnnxList.Any(onnx => onnx.Index == _context.AiRtsp1OnnxIndex))
                {
                    _context.AiRtsp1OnnxIndex = _context.AiOnnxList.Any(onnx => onnx.Index == 2) ? 2 : _context.AiOnnxList.FirstOrDefault()?.Index ?? 0;
                }

                _context.OnPropertyChanged(nameof(_context.AiRtsp0OnnxIndex));

                _context.OnPropertyChanged(nameof(_context.AiRtsp1OnnxIndex));

                _aiModelListRevision++;

                if (onnxList.Count > 0 && AiConnectionStatusDetail == "Detector model list unconfirmed." &&
                    _context.AiDetectorClientService.IsConnected)
                {
                    SetAiConnectionStatus("Connected");
                }
            }, "Model list update");
        }

        /// <summary>
        /// [AI Detector Agent] [RTSP] / [ONNX] Mapping 조회 결과를 [UI Collection]에 반영한다.
        /// </summary>
        internal void UpdateAiMappingList(List<AiMappingInfo> mappingList)
        {
            TryRunAiUiAction(() =>
            {
                _context.AiMappingList.Clear();

                foreach (AiMappingInfo mappingInfo in mappingList)
                {
                    _context.AiMappingList.Add(mappingInfo);
                }
            }, "Mapping list update");
        }

        /// <summary>
        /// [AI Detector] 탐지 로그 출력 여부 확인 현재 시간과 마지막 출력 시간을 비교하여 일정 시간 이내면 =>; [Console] 출력
        /// 생략
        /// </summary>
        internal bool CanPrintAiDetectorLog()
        {
            if ((DateTime.Now - _context.LastAiDetectorLogTime).TotalSeconds < AiDetectorLogIntervalSeconds)
            {
                return false;
            }

            _context.LastAiDetectorLogTime = DateTime.Now;

            return true;
        }

        /// <summary>
        /// [AI Detector] [Bounding Box] 표시 좌표 보정 현재 [AI Agent] 좌표와 [Viewer] 표시 좌표가 [Zoom]
        /// 상태에 따라 어긋나는 경우를 보정하기 위한 함수이다. 기본 기준: - [Zoom] 기준값 : 5 - 현재 [EO Zoom] 값이 커질수록
        /// 중앙 기준으로 [Box] 확대 - 현재 [EO Zoom] 값이 작아질수록 중앙 기준으로 [Box] 축소
        /// </summary>
        internal AiDetectionBox ConvertBoxForDisplay(AiDetectionBox sourceBox, int videoWidth, int videoHeight)
        {
            return sourceBox;
        }

        #endregion

    }
}
