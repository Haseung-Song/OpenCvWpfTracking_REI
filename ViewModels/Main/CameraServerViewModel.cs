using System;
using OpenCvWpfTracking.Services.Contracts;
using OpenCvWpfTracking.Common;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using OpenCvWpfTracking.Services.Communication.CameraServer;

namespace OpenCvWpfTracking.ViewModels.Main
{
    /// <summary>카메라 서버 창의 조회·프로필·V4L2 작업을 관리하고 기존 PTZF 상태와 분리한다.</summary>
    public sealed class CameraServerViewModel : INotifyPropertyChanged, IDisposable
    {
        private ICameraServerClient _client;

        private readonly Func<string, string, string, ICameraServerClient> _clientFactory;

        private CancellationTokenSource _cancellation;

        private Dictionary<string, object> _status;

        private string _configurationFingerprint;

        private int _generation;

        private bool _isBusy;

        private string _stateText = "서버 주소와 계정을 입력한 뒤 조회하세요.";

        private string _serverIdentity = "미확인";

        private CameraServerCamera _selectedCamera;

        private string _connectedAddress;

        private string _connectedUser;

        private string _credentialFingerprint;

        private string _expectedUuid;

        private bool _writeUncertain;

        private bool _postSent;

        private readonly Func<Task> _prepareVideoChange;

        private readonly Action<string, string> _useRtsp;

        public event PropertyChangedEventHandler PropertyChanged;

        public event Action<string> OperationFailed;

        public string BaseAddress { get; set; } = "http://";

        public string DeviceId { get; }

        public string UserName { get; set; } = string.Empty;

        public string Channel { get; set; } = "EO";

        public string Profile { get; set; } = "primary";

        public bool IsServerIdentityConfirmed { get; set; }

        public ObservableCollection<CameraServerCamera> Cameras { get; } = new ObservableCollection<CameraServerCamera>();

        public ObservableCollection<CameraServerControl> Controls { get; } = new ObservableCollection<CameraServerControl>();

        public ObservableCollection<CameraServerProfile> Profiles { get; } = new ObservableCollection<CameraServerProfile>();

        public CameraServerCamera SelectedCamera
        {
            get { return _selectedCamera; }
            set { _selectedCamera = value; Changed(); }
        }

        public bool IsBusy
        {
            get { return _isBusy; }
            private set { _isBusy = value; Changed(); Changed(nameof(CanOperate)); }
        }

        public bool CanOperate => !IsBusy;

        public string StateText
        {
            get { return _stateText; }
            private set { _stateText = value; Changed(); }
        }

        public string ServerIdentity
        {
            get { return _serverIdentity; }
            private set { _serverIdentity = value; Changed(); }
        }

        /// <summary>영상 변경 전 정리와 선택 RTSP 주소 반영 콜백을 연결한다. 이 생성자는 통신하지 않는다.</summary>
        public CameraServerViewModel(Func<Task> prepareVideoChange, Action<string, string> useRtsp, string deviceId = null, Func<string, string, string, ICameraServerClient> clientFactory = null)
        {
            _prepareVideoChange = prepareVideoChange ?? throw new ArgumentNullException(nameof(prepareVideoChange));
            _useRtsp = useRtsp ?? throw new ArgumentNullException(nameof(useRtsp));
            DeviceId = deviceId;
            _clientFactory = clientFactory ?? ((address, user, password) => new CameraServerClient(address, user, password));
        }

        /// <summary>입력 계정으로 새 조회 세션을 만들고 이전 요청·인증·화면 결과를 폐기한다.</summary>
        public async Task ConnectAsync(string password)
        {
            if (IsBusy)
            {
                return;
            }

            Cancel();
            _client?.Dispose();
            _client = null;
            _status = null;
            _configurationFingerprint = null;
            IsServerIdentityConfirmed = false;
            Changed(nameof(IsServerIdentityConfirmed));
            Cameras.Clear();
            Controls.Clear();
            Profiles.Clear();
            ServerIdentity = "미확인";

            try
            {
                _client = _clientFactory(BaseAddress, UserName, password);
                _connectedAddress = BaseAddress;
                _connectedUser = UserName;
                _credentialFingerprint = CredentialFingerprint(password);
                _cancellation?.Dispose();
                _cancellation = new CancellationTokenSource();
                await RunAsync("연결·상태 조회", RefreshCoreAsync);
            }
            catch (Exception exception)
            {
                Report(exception);
            }
        }

        /// <summary>현재 인증 세션으로 상태와 장치 목록을 다시 조회한다.</summary>
        public Task RefreshAsync()
        {
            return RunAsync("상태 재조회", RefreshCoreAsync);
        }

        /// <summary>서버 생존·설정·UUID·카메라를 조회하고 HTTP 상태와 영상 상태를 구분해 표시한다.</summary>
        private async Task RefreshCoreAsync(CancellationToken token, int generation)
        {
            await _client.GetAsync("/healthz", token);
            var status = CameraServerJson.Object(await _client.GetAsync("/api/status", token));
            var device = CameraServerJson.Object(await _client.GetAsync("/api/device", token));
            var cameras = await _client.GetAsync("/api/cameras", token) as object[];

            if (cameras == null)
            {
                throw new FormatException("카메라 목록의 최상위 JSON 배열을 확인하세요.");
            }

            CheckGeneration(generation, token);
            string identity = CameraServerJson.Text(device, "uuid");

            if (string.IsNullOrWhiteSpace(identity))
            {
                throw new FormatException("서버 UUID를 확인할 수 없습니다.");
            }

            if (!string.IsNullOrEmpty(_expectedUuid) && _expectedUuid != identity)
            {
                throw new InvalidOperationException("저장한 서버 UUID와 실제 서버가 다릅니다. 장비·주소를 확인하세요.");
            }

            if (ServerIdentity != "미확인" && ServerIdentity != identity)
            {
                IsServerIdentityConfirmed = false;
                Changed(nameof(IsServerIdentityConfirmed));
                throw new InvalidOperationException("서버 UUID가 달라졌습니다. 장비를 다시 확인한 뒤 새로 연결하세요.");
            }

            ServerIdentity = identity;
            _status = status;
            var config = CameraServerJson.Object(CameraServerJson.Get(status, "config"));
            _configurationFingerprint = Fingerprint(config);
            _writeUncertain = false;
            string previousCamera = SelectedCamera?.Device;
            Cameras.Clear();

            foreach (object item in cameras)
            {
                var camera = CameraServerJson.Object(item);
                string node = CameraServerJson.Text(camera, "device");

                if (!System.Text.RegularExpressions.Regex.IsMatch(node, @"^/dev/video[0-9]+$"))
                {
                    continue;
                }

                Cameras.Add(new CameraServerCamera
                {
                    Name = CameraServerJson.Text(camera, "name"),
                    Device = node,
                    StableId = CameraServerJson.Text(camera, "id")
                });
            }

            string currentDevice = CameraServerJson.Text(config, "device");
            SelectedCamera = Cameras.FirstOrDefault(x => x.Device == previousCamera) ??
                Cameras.FirstOrDefault(x => x.Device == currentDevice || x.StableDevice == currentDevice) ?? Cameras.FirstOrDefault();
            Profiles.Clear();
            var profiles = CameraServerJson.Object(CameraServerJson.Get(config, "profiles"));

            foreach (string name in new[] { "primary", "secondary" })
            {
                var profile = CameraServerJson.Object(CameraServerJson.Get(profiles, name));
                Profiles.Add(new CameraServerProfile
                {
                    Name = name,
                    Width = CameraServerValidation.Integral(CameraServerJson.Get(profile, "width")),
                    Height = CameraServerValidation.Integral(CameraServerJson.Get(profile, "height")),
                    Bitrate = CameraServerValidation.Integral(CameraServerJson.Get(profile, "bitrate")),
                    Mode = profile.ContainsKey("mode") ? CameraServerJson.Text(profile, "mode") : "auto",
                    Enabled = !profile.ContainsKey("enabled") || CameraServerJson.Get(profile, "enabled") is bool && (bool)profile["enabled"]
                });
            }

            var lifecycle = CameraServerJson.Get(status, "lifecycle") as Dictionary<string, object>;
            StateText = "HTTP 조회 정상 / 서버 영상 상태: " + CameraServerJson.Text(lifecycle, "state") +
                " / Viewer 실제 프레임·PTZF 연결 상태는 메인 화면에서 확인하세요.";
        }

        /// <summary>선택 카메라의 포맷 존재를 확인하고 현재 V4L2 메타데이터를 표시한다.</summary>
        public Task ReadControlsAsync()
        {
            return RunAsync("V4L2 조회", async (token, generation) =>
            {
                if (SelectedCamera == null)
                {
                    throw new InvalidOperationException("카메라를 선택하세요.");
                }

                string node = SelectedCamera.Device.Substring("/dev/".Length);
                await _client.GetAsync("/api/cameras/" + node + "/formats", token);
                string path = ControlPath(SelectedCamera);
                var result = CameraServerJson.Object(await _client.GetAsync(path, token));
                var rows = CameraServerJson.Get(result, "controls") as object[];

                if (rows == null)
                {
                    throw new FormatException("V4L2 controls 배열을 확인하세요.");
                }

                CheckGeneration(generation, token);
                Controls.Clear();

                foreach (object item in rows)
                {
                    var metadata = CameraServerJson.Object(item);
                    Controls.Add(new CameraServerControl(metadata, SelectedCamera.Device));
                }

                StateText = "V4L2 조회 완료. 메뉴는 실제 값, 논리 값은 0/1을 사용합니다. 자동 모드 변경 후 다시 조회하세요.";
            });
        }

        /// <summary>출력 프로필만 수정해 전체 설정을 적용한다. 입력 카메라·입력 포맷은 그대로 유지한다.</summary>
        public Task ApplyProfilesAsync()
        {
            return RunAsync("출력 프로필 적용", async (token, generation) =>
            {
                RequireIdentity();
                var original = CameraServerJson.Object(CameraServerJson.Get(_status, "config"));
                var updated = CameraServerJson.Object(CameraServerJson.Read(CameraServerJson.Write(original)));
                var profiles = CameraServerJson.Object(updated["profiles"]);

                foreach (CameraServerProfile row in Profiles)
                {
                    var profile = CameraServerJson.Object(profiles[row.Name]);
                    profile["width"] = row.Width;
                    profile["height"] = row.Height;
                    profile["bitrate"] = row.Bitrate;
                    profile["mode"] = row.Mode;
                    profile["enabled"] = row.Enabled;
                }

                CameraServerValidation.Configuration(updated);
                await _prepareVideoChange();
                CheckGeneration(generation, token);
                await VerifyTargetAsync(token);
                var latest = CameraServerJson.Object(await _client.GetAsync("/api/status", token));

                if (Fingerprint(CameraServerJson.Get(latest, "config")) != _configurationFingerprint)
                {
                    throw new InvalidOperationException("다른 관리자가 설정을 변경했습니다. 다시 조회하고 비교하세요.");
                }

                _postSent = true;
                var result = CameraServerJson.Object(await _client.PostAsync("/api/config", updated, token));

                if (!(CameraServerJson.Get(result, "ok") is bool) || !(bool)result["ok"])
                {
                    throw new InvalidOperationException("설정 적용 접수를 확인하지 못했습니다. 상태를 다시 조회하세요.");
                }

                await RefreshCoreAsync(token, generation);
                StateText = "프로필 적용 접수·재조회 완료. 메인 화면에서 영상 연결 후 AI 주소·매핑·원본 크기를 확인하세요. 자동 추적은 수동으로 다시 시작합니다.";
            });
        }

        /// <summary>선택한 V4L2 항목 하나를 최신 메타데이터로 재검사하고 한 번 적용한다.</summary>
        public Task ApplyControlAsync(CameraServerControl row)
        {
            return RunAsync("V4L2 속성 적용", async (token, generation) =>
            {
                RequireIdentity();

                if (row == null || SelectedCamera == null || row.Device != SelectedCamera.Device)
                {
                    throw new InvalidOperationException("적용할 카메라 속성을 다시 선택하세요.");
                }

                var latest = CameraServerJson.Object(await _client.GetAsync(ControlPath(SelectedCamera), token));
                var items = CameraServerJson.Get(latest, "controls") as object[];
                var metadata = items?.Select(CameraServerJson.Object).FirstOrDefault(x => CameraServerJson.Text(x, "name") == row.Name);

                if (metadata == null)
                {
                    throw new FormatException("선택 속성이 현재 장치에 없습니다.");
                }

                long value = CameraServerValidation.Control(metadata, row.ValueText);
                await _prepareVideoChange();
                CheckGeneration(generation, token);
                await VerifyTargetAsync(token);
                var body = new Dictionary<string, object>
                {
                    { "device", SelectedCamera.StableDevice },
                    { "controls", new Dictionary<string, object> { { row.Name, value } } }
                };
                _postSent = true;
                var result = CameraServerJson.Object(await _client.PostAsync("/api/v4l2/controls", body, token));
                var applied = CameraServerJson.Get(result, "applied") as Dictionary<string, object>;

                if (!(CameraServerJson.Get(result, "saved") is bool) || !(bool)result["saved"] ||
                    applied == null || CameraServerValidation.Integral(CameraServerJson.Get(applied, row.Name)) != value)
                {
                    throw new InvalidOperationException("저장·하드웨어 적용 결과가 일치하지 않습니다. 속성을 다시 조회하세요.");
                }

                StateText = "속성 적용 응답 확인. 다시 조회하여 현재 값과 자동/수동 종속성을 확인하세요. 영상·AI 재연결은 별도로 확인합니다.";
            });
        }

        /// <summary>조회한 서버의 프로필 주소를 선택 채널에 반영하며 실제 연결은 메인 화면에서 시작한다.</summary>
        public Task UseRtspAsync(string password)
        {
            return RunAsync("영상·AI 주소 반영", async (token, generation) =>
            {
                RequireIdentity();

                if (_credentialFingerprint != CredentialFingerprint(password))
                {
                    throw new InvalidOperationException("비밀번호가 변경됐습니다. 새 계정으로 다시 연결·조회하세요.");
                }

                if ((Channel != "EO" && Channel != "IR") || (Profile != "primary" && Profile != "secondary"))
                {
                    throw new InvalidOperationException("채널과 프로필을 선택하세요.");
                }

                var input = CameraServerJson.Object(_status["config"]);
                string currentDevice = CameraServerJson.Text(input, "device");

                if (SelectedCamera == null || SelectedCamera.Device != currentDevice && SelectedCamera.StableDevice != currentDevice ||
                    !(CameraServerJson.Get(input, "enabled") is bool) || !(bool)input["enabled"])
                {
                    throw new InvalidOperationException("현재 활성 송출 입력과 일치하는 카메라를 선택하세요. 이 화면은 입력 장치를 변경하지 않습니다.");
                }

                var profile = CameraServerJson.Object(CameraServerJson.Object(CameraServerJson.Object(_status["config"])["profiles"])[Profile]);

                if (CameraServerJson.Get(profile, "enabled") is bool && !(bool)profile["enabled"])
                {
                    throw new InvalidOperationException("외부 제공이 꺼진 프로필입니다.");
                }

                var paths = CameraServerJson.Object(CameraServerJson.Get(_status, "profiles"));
                string path = CameraServerJson.Text(paths, Profile);

                if (path != (Profile == "primary" ? "/0" : "/1"))
                {
                    throw new FormatException("서버 RTSP 프로필 경로가 문서와 다릅니다.");
                }

                long port = CameraServerValidation.Integral(CameraServerJson.Get(_status, "rtsp_port"));

                if (port < 1 || port > 65535)
                {
                    throw new FormatException("서버 RTSP 포트를 확인하세요.");
                }

                await _prepareVideoChange();
                CheckGeneration(generation, token);
                await VerifyTargetAsync(token);
                var origin = CameraServerClient.ValidateOrigin(BaseAddress);
                var rtsp = new UriBuilder("rtsp", origin.Host, (int)port, path);
                string address = Services.Configuration.DeviceCatalog.Address(rtsp.Uri.AbsoluteUri, UserName, password);
                _useRtsp(Channel, address);
                StateText = Channel + " 영상과 AI 입력 주소에 " + Profile + " 프로필을 반영했습니다. 메인 화면에서 연결·AI 매핑을 확인하세요.";
            });
        }

        /// <summary>현재 상태 조회·UUID 확인·지원 버전 확인을 통과한 세션만 변경에 사용한다.</summary>
        private void RequireIdentity()
        {
            if (_status == null || !IsServerIdentityConfirmed || !CameraServerJson.Text(_status, "version").StartsWith("1.", StringComparison.Ordinal) ||
                BaseAddress != _connectedAddress || UserName != _connectedUser || _writeUncertain)
            {
                throw new InvalidOperationException("상태 조회 후 서버 UUID와 지원 버전(1.x)을 확인하세요.");
            }
        }

        /// <summary>하나의 비동기 UI 작업만 실행하고 장비·계정 변경 이전의 결과를 버린다.</summary>
        private async Task RunAsync(string operationName, Func<CancellationToken, int, Task> operation)
        {
            if (IsBusy)
            {
                return;
            }

            if (_client == null || _cancellation == null)
            {
                StateText = "서버에 먼저 연결·조회하세요.";
                ConfigurationOperationLog.State(operationName, "중단 / 연결·조회 필요");
                return;
            }

            int generation = _generation;
            _postSent = false;

            if (_cancellation.IsCancellationRequested)
            {
                _cancellation.Dispose();
                _cancellation = new CancellationTokenSource();
            }
            IsBusy = true;

            try
            {
                StateText = "처리 중…";
                ConfigurationOperationLog.State(operationName, "시작");
                await operation(_cancellation.Token, generation);
                ConfigurationOperationLog.State(operationName, "완료");
            }
            catch (OperationCanceledException)
            {
                _writeUncertain |= _postSent;
                ConfigurationOperationLog.State(operationName, _postSent ? "취소 / 서버 적용 여부 재조회 필요" : "취소");
                StateText = "취소했습니다. 변경 요청이 진행 중이었다면 상태를 다시 조회하세요.";
            }
            catch (Exception exception)
            {
                _writeUncertain |= _postSent;
                if (_postSent) ConfigurationOperationLog.State(operationName, "서버 적용 여부 재조회 필요");
                Report(exception, operationName);
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>변경 직전 다시 조회한 UUID가 확인한 운용 대상과 같은지 검사한다.</summary>
        private async Task VerifyTargetAsync(CancellationToken token)
        {
            var device = CameraServerJson.Object(await _client.GetAsync("/api/device", token));

            if (CameraServerJson.Text(device, "uuid") != ServerIdentity)
            {
                throw new InvalidOperationException("변경 직전 서버 UUID가 달라져 작업을 중단했습니다.");
            }
        }

        /// <summary>현재 장비·채널의 보호 연결 정보를 UI 입력으로 읽고 암호는 호출자의 PasswordBox로만 전달한다.</summary>
        public string LoadSavedConnection()
        {
            var values = ConfigurationOperationLog.Run("서버 연결정보 불러오기", () =>
                Services.Configuration.CameraServerConnectionStore.Read(DeviceId, Channel));
            string address = CameraServerJson.Text(values, "address");

            if (address.Length != 0)
            {
                CameraServerClient.ValidateOrigin(address);
                BaseAddress = address;
                UserName = CameraServerJson.Text(values, "user");
                _expectedUuid = CameraServerJson.Text(values, "uuid");
                Changed(nameof(BaseAddress));
                Changed(nameof(UserName));
            }

            return CameraServerJson.Text(values, "password");
        }

        /// <summary>서버 식별을 확인한 사용자가 현재 연결을 장비·채널별로 보호 저장한다.</summary>
        public void SaveConnection(string password)
        {
            try
            {
                ConfigurationOperationLog.State("서버 연결정보 보호 저장", "시작");
                RequireIdentity();

                if (_credentialFingerprint != CredentialFingerprint(password))
                {
                    throw new InvalidOperationException("변경한 비밀번호로 다시 연결한 뒤 저장하세요.");
                }

                Services.Configuration.CameraServerConnectionStore.Write(DeviceId, Channel, BaseAddress, UserName, password, ServerIdentity);
                _expectedUuid = ServerIdentity;
                StateText = "장비 ID·채널별 서버 연결정보를 보호 저장했습니다.";
                ConfigurationOperationLog.State("서버 연결정보 보호 저장", "완료");
            }
            catch (Exception exception)
            {
                Report(exception, "서버 연결정보 보호 저장");
            }
        }

        /// <summary>연결 후 비밀번호 입력이 바뀌었는지 확인하는 메모리 전용 지문을 만든다.</summary>
        private static string CredentialFingerprint(string password)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(password ?? string.Empty)));
            }
        }

        /// <summary>취소 토큰과 화면 세대가 현재 요청과 일치하는지 확인한다.</summary>
        private void CheckGeneration(int generation, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            if (generation != _generation)
            {
                throw new OperationCanceledException();
            }
        }

        /// <summary>인증정보·원시 응답·주소를 제외한 오류 안내만 화면에 표시한다.</summary>
        private void Report(Exception exception, string operationName = "카메라 서버 연결 준비")
        {
            ConfigurationOperationLog.Failure(operationName, exception);
            StateText = exception is CameraServerException || exception is FormatException || exception is ArgumentException || exception is InvalidOperationException || exception is TimeoutException
                ? exception.Message : "서버 요청을 완료하지 못했습니다. 연결·인증·응답 형식을 확인하세요.";
            OperationFailed?.Invoke(ConfigurationOperationLog.FileError(exception));
        }

        /// <summary>카메라 안정 경로를 인코딩한 V4L2 조회 경로를 반환한다.</summary>
        private static string ControlPath(CameraServerCamera camera)
        {
            CameraServerValidation.Device(camera.StableDevice);
            return "/api/v4l2/controls?device=" + Uri.EscapeDataString(camera.StableDevice);
        }

        /// <summary>사전 키 순서를 정렬한 전체 설정을 비교 문자열로 만든다. 이 값은 디스크나 로그에 기록하지 않는다.</summary>
        private static string Fingerprint(object value)
        {
            var map = value as Dictionary<string, object>;

            return map == null ? CameraServerJson.Write(value) : "{" + string.Join(",", map.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => CameraServerJson.Write(x.Key) + ":" + Fingerprint(x.Value))) + "}";
        }

        /// <summary>변경된 화면 속성 이름을 바인딩에 알린다.</summary>
        private void Changed([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>진행 요청을 취소하고 이전 응답의 화면 반영을 차단한다.</summary>
        public void Cancel()
        {
            if (IsBusy) ConfigurationOperationLog.State("카메라 서버 요청", "취소 요청");
            _generation++;
            _cancellation?.Cancel();
        }

        /// <summary>창을 닫을 때 요청을 취소하고 서버 연결을 정리한다.</summary>
        public void Dispose()
        {
            Cancel();
            _client?.Dispose();
            _cancellation?.Dispose();
        }
    }

    public sealed class CameraServerCamera
    {
        public string Name { get; set; }

        public string Device { get; set; }

        public string StableId { get; set; }

        public string StableDevice => string.IsNullOrEmpty(StableId) ? Device : StableId;

        public string DisplayName => Name + " / " + Device;
    }

    public sealed class CameraServerProfile
    {
        public string Name { get; set; }

        public long Width { get; set; }

        public long Height { get; set; }

        public long Bitrate { get; set; }

        public string Mode { get; set; }

        public bool Enabled { get; set; }
    }

    public sealed class CameraServerControl
    {
        public Dictionary<string, object> Metadata { get; }

        public string Device { get; }

        public string Name => CameraServerJson.Text(Metadata, "name");

        public string Type => CameraServerJson.Text(Metadata, "type");

        public string ValueText { get; set; }

        public string Constraints { get; }

        public bool Writable => CameraServerJson.Get(Metadata, "writable") is bool && (bool)Metadata["writable"];

        public bool CanEdit => Writable && (Type == "bool" ||
            ((Type == "menu" || Type == "intmenu") && CameraServerJson.Get(Metadata, "menu") is object[]) ||
            ((Type == "int" || Type == "int64" || Type == "integer" || Type == "integer64") &&
                Metadata.ContainsKey("min") && Metadata.ContainsKey("max") && Metadata.ContainsKey("step")));

        /// <summary>서버 속성 원본과 장치 식별자를 연결하고 누락 값을 0으로 대체하지 않는다.</summary>
        public CameraServerControl(Dictionary<string, object> metadata, string device)
        {
            Metadata = metadata;
            Device = device;
            ValueText = Convert.ToString(CameraServerJson.Get(metadata, "value"), CultureInfo.InvariantCulture);
            var menu = CameraServerJson.Get(metadata, "menu") as object[];
            Constraints = menu != null
                ? string.Join(" / ", menu.Select(CameraServerJson.Object).Select(x => Convert.ToString(CameraServerJson.Get(x, "value"), CultureInfo.InvariantCulture) + "=" + CameraServerJson.Text(x, "label")))
                : "min=" + CameraServerJson.Get(metadata, "min") + " / max=" + CameraServerJson.Get(metadata, "max") + " / step=" + CameraServerJson.Get(metadata, "step");

            if (!CanEdit)
            {
                Constraints += " / 읽기 전용: 범위·유형·자동 모드 확인";
            }
        }
    }
}
