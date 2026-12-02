using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using OpenCvWpfTracking.Common;
using OpenCvWpfTracking.Services.Configuration;
using OpenCvWpfTracking.Services.Configuration.Models;
using OpenCvWpfTracking.Services.Contracts;

namespace OpenCvWpfTracking.ViewModels.Main
{
    /// <summary>설정 가져오기·백업·복원의 상태·순서·취소를 관리하고 화면 선택과 보호 처리는 계약에 위임한다.</summary>
    public sealed class ProtectedSettingsViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly IProtectedSettingsService _service;

        private readonly IProtectedSettingsInteraction _interaction;

        private CancellationTokenSource _cancellation;

        private bool _isBusy;

        private bool _canCancel;

        private bool _cancelRequested;

        private string _statusText;

        private int _operationVersion;

        private bool _showProgress;

        private int _progressPercent;

        public event PropertyChangedEventHandler PropertyChanged;

        public bool IsBusy => _isBusy;

        public bool CanOperate => !IsBusy;

        public bool ShowProgress => _showProgress;

        public int ProgressPercent => _progressPercent;

        public bool CanClose => !IsBusy;

        public bool CanCancel => IsBusy && _canCancel && !_cancelRequested;

        public bool ChangedSettings { get; private set; }

        public string StatusText
        {
            get { return _statusText; }
            private set { _statusText = value; Changed(); }
        }

        public AsyncRelayCommand ImportDevicesCommand { get; }

        public AsyncRelayCommand ExportCommand { get; }

        public AsyncRelayCommand RestoreCommand { get; }

        public RelayCommand CancelCommand { get; }

        /// <summary>설정 서비스와 화면 계약을 주입하고 초기 상태 및 기존 Command 형식을 구성한다.</summary>
        public ProtectedSettingsViewModel(IProtectedSettingsService service, IProtectedSettingsInteraction interaction)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _interaction = interaction ?? throw new ArgumentNullException(nameof(interaction));
            _statusText = service.IsReady() ? "현재 PC의 보호 설정을 읽을 수 있습니다." : "장비 설정을 가져오거나 암호화 백업을 복원하세요.";
            ImportDevicesCommand = new AsyncRelayCommand(() => GuardAsync(ImportDevicesAsync), () => CanOperate);
            ExportCommand = new AsyncRelayCommand(() => GuardAsync(ExportAsync), () => CanOperate);
            RestoreCommand = new AsyncRelayCommand(() => GuardAsync(RestoreAsync), () => CanOperate);
            CancelCommand = new RelayCommand(Cancel, () => CanCancel);
        }

        /// <summary>선택 CSV와 변경 승인을 받은 뒤 서비스의 검증·보호 저장 결과를 표시한다.</summary>
        private async Task ImportDevicesAsync()
        {
            string path = _interaction.ChooseDeviceCsv();
            if (path == null || !_interaction.Confirm(ConfigurationNoticeText.Build("장비 설정을 가져옵니다.",
                "선택한 CSV를 현재 PC의 보호 설정으로 저장합니다.\n원본 파일은 유지하며, 적용 후 프로그램을 다시 실행해야 합니다.", "가져오시겠습니까?"))) return;

            await RunAsync((token, progress, reportPercent) =>
            {
                int count = _service.ImportDeviceCsv(path);
                return "장비 " + count + "개 보호 저장 완료. 원본 CSV·XLSX·과거 배포본은 자동 삭제하지 않았습니다.";
            }, true);
        }

        /// <summary>보호 입력·저장 경로·덮어쓰기 승인을 확인한 뒤 백업 서비스에 요청한다.</summary>
        private async Task ExportAsync()
        {
            using (BackupProtectionOptions options = _interaction.ChooseProtection(true, false, null))
            {
                if (options == null) return;
                string path = _interaction.ChooseExportPath();
                if (path == null) return;

                if (!string.Equals(Path.GetExtension(path), ".rei-backup", StringComparison.OrdinalIgnoreCase))
                {
                    ShowError(new InvalidOperationException(), "백업 파일명은 .rei-backup 확장자로 저장하세요. 다른 종류의 파일은 교체하지 않습니다.");
                    return;
                }

                if (!string.IsNullOrEmpty(options.KeyFilePath) && string.Equals(Path.GetFullPath(path), Path.GetFullPath(options.KeyFilePath), StringComparison.OrdinalIgnoreCase))
                {
                    ShowError(new InvalidOperationException(), "백업 파일과 복구키는 서로 다른 파일이어야 합니다.");
                    return;
                }

                bool overwrite = _service.DestinationExists(path);
                if (overwrite && !_interaction.Confirm(ConfigurationNoticeText.Build("같은 이름의 백업 파일이 있습니다.",
                    "새 백업의 검증이 끝나면 기존 파일을 교체합니다.\n실패하거나 취소하면 기존 백업은 유지됩니다.", "덮어쓰시겠습니까?")))
                {
                    ConfigurationOperationLog.State("백업 내보내기", "덮어쓰기 확인 취소");
                    return;
                }

                await RunAsync((token, progress, reportPercent) =>
                {
                    _service.Export(path, options, progress, token, overwrite, reportPercent);
                    return "암호화 백업 저장·복호화 대조 완료. 장비 연결 성공을 의미하지는 않습니다.";
                }, false, true);
            }
        }

        /// <summary>백업 파일을 먼저 선택하고 보호 방식·미리보기 승인을 거쳐 복원한다.</summary>
        private async Task RestoreAsync()
        {
            string path = _interaction.ChooseBackupPath();
            if (path == null) return;
            bool passwordProtected = _service.RequiresPassword(path);

            using (BackupProtectionOptions options = _interaction.ChooseProtection(false, passwordProtected, Path.GetFileName(path)))
            {
                if (options == null) return;

                await RunAsync((token, progress, reportPercent) =>
                {
                    using (SettingsRestorePreview preview = _service.Preview(path, options, progress, token, percent => reportPercent(percent / 2)))
                    {
                        bool accepted = _interaction.Confirm(ConfigurationNoticeText.Build("선택한 백업의 검증을 완료했습니다.",
                            "장비 " + preview.DeviceIds.Length + "개 / 자료 " + preview.FileCount + "개 / " + (preview.TotalBytes / 1048576.0).ToString("F1") + " MB\n장비 ID: " +
                            string.Join(", ", preview.DeviceIds) + "\n\n현재 설정은 보호된 복구 기록으로 보존합니다.\n기존 파일과 겹치는 운용 자료는 교체합니다.\n복원 후 프로그램을 다시 실행해야 합니다.\n서버 설정은 변경하지 않습니다.", "이 백업을 복원하시겠습니까?"));

                        if (!accepted)
                        {
                            ConfigurationOperationLog.State("백업 복원", "미리보기 확인 취소 / 설정 교체 안 함");
                            return "복원을 취소했습니다. 현재 설정을 유지합니다.";
                        }

                        token.ThrowIfCancellationRequested();
                        _service.Restore(preview, progress, token, percent => reportPercent(50 + percent / 2));
                        return "설정·자료 복원 및 대조 완료. 다시 실행한 뒤 네트워크·모델·영상·AI 매핑을 확인하세요.";
                    }
                }, true, true);
            }
        }

        /// <summary>중복 실행을 막고 입력·대화상자 오류도 안내로 처리한다.</summary>
        private async Task GuardAsync(Func<Task> action)
        {
            if (IsBusy) return;
            try { await action(); }
            catch (Exception error) { ShowError(error); }
        }

        /// <summary>작업 스레드 내부에서 예외를 결과로 바꾸고 완료·원복 후에만 조작 상태를 복구한다.</summary>
        private async Task RunAsync(Func<CancellationToken, Action<string>, Action<int>, string> action, bool changesSettings, bool canCancel = false)
        {
            if (IsBusy) return;
            _cancellation = new CancellationTokenSource();
            CancellationToken token = _cancellation.Token;
            int version = ++_operationVersion;
            DateTime lastProgress = DateTime.MinValue;
            var uiProgress = new Progress<string>(message =>
            {
                if (IsBusy && version == _operationVersion && !_cancelRequested) StatusText = message;
            });
            Action<string> report = message =>
            {
                token.ThrowIfCancellationRequested();
                if ((DateTime.UtcNow - lastProgress).TotalMilliseconds < 200) return;
                lastProgress = DateTime.UtcNow;
                ((IProgress<string>)uiProgress).Report(message);
            };
            int lastPercent = -1;
            var uiPercent = new Progress<int>(percent =>
            {
                if (IsBusy && version == _operationVersion && !_cancelRequested)
                {
                    _progressPercent = percent;
                    Changed(nameof(ProgressPercent));
                }
            });
            Action<int> reportPercent = percent =>
            {
                if (percent <= lastPercent || token.IsCancellationRequested) return;
                lastPercent = percent;
                ((IProgress<int>)uiPercent).Report(percent);
            };

            _canCancel = canCancel;
            _cancelRequested = false;
            _progressPercent = 0;
            _showProgress = canCancel;
            Changed(nameof(ProgressPercent));
            Changed(nameof(ShowProgress));
            SetBusy(true);
            StatusText = "검증·보호 처리를 진행 중입니다…";

            try
            {
                Outcome outcome = await Task.Run(() =>
                {
                    try { return new Outcome { Message = action(token, report, reportPercent) }; }
                    catch (OperationCanceledException) { return new Outcome { Canceled = true }; }
                    catch (Exception error) { return new Outcome { Error = error }; }
                });

                if (outcome.Canceled)
                {
                    StatusText = "작업을 취소했습니다. 백업 저장·복원의 정리와 원복을 완료했습니다.";
                    ConfigurationOperationLog.State("설정 작업", "취소 처리 완료");
                }
                else if (outcome.Error != null) ShowError(outcome.Error);
                else
                {
                    StatusText = outcome.Message;
                    ChangedSettings |= changesSettings && _service.RestartRequired;
                }
            }
            finally
            {
                _showProgress = canCancel && lastPercent == 100 && !_cancelRequested;
                if (_showProgress)
                {
                    _progressPercent = 100;
                    Changed(nameof(ProgressPercent));
                }
                Changed(nameof(ShowProgress));
                _cancellation.Dispose();
                _cancellation = null;
                SetBusy(false);
            }
        }

        /// <summary>한 번만 취소를 요청하고 정리·원복이 끝날 때까지 조작을 계속 잠근다.</summary>
        public void Cancel()
        {
            if (!CanCancel) return;
            _cancelRequested = true;
            _cancellation.Cancel();
            RefreshCommands();
            ConfigurationOperationLog.State("설정 작업", "취소 요청");
            StatusText = "취소 요청 중입니다. 자료 정리·원복이 끝날 때까지 기다려 주세요.";
        }

        /// <summary>현재 입력 단계의 오류를 안전한 문구로 변환해 상태·안내창에 전달한다.</summary>
        private void ShowError(Exception error, string instruction = null)
        {
            ConfigurationOperationLog.Failure("설정 보호·백업", error);
            StatusText = instruction ?? ConfigurationOperationLog.FileError(error);
            _interaction.ShowError(ConfigurationNoticeText.Build("설정 작업을 완료하지 못했습니다.", StatusText));
        }

        /// <summary>작업 상태와 연동 속성·명령의 실행 가능 여부를 함께 갱신한다.</summary>
        private void SetBusy(bool value)
        {
            _isBusy = value;
            Changed(nameof(IsBusy));
            Changed(nameof(CanOperate));
            Changed(nameof(CanClose));
            RefreshCommands();
        }

        /// <summary>상태 변경 뒤 버튼과 Command가 같은 실행 가능 상태를 사용하도록 알린다.</summary>
        private void RefreshCommands()
        {
            Changed(nameof(CanCancel));
            ImportDevicesCommand.RaiseCanExecuteChanged();
            ExportCommand.RaiseCanExecuteChanged();
            RestoreCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
        }

        /// <summary>변경된 속성 이름을 화면 바인딩에 알린다.</summary>
        private void Changed([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        /// <summary>작업 종료 후 토큰을 해제한다. 실행 중에는 창에서 종료를 허용하지 않는다.</summary>
        public void Dispose()
        {
            if (IsBusy) Cancel();
            else { _cancellation?.Dispose(); _cancellation = null; }
        }

        /// <summary>작업 스레드에서 처리한 결과를 UI 문맥으로 돌려준다.</summary>
        private sealed class Outcome
        {
            public string Message { get; set; }

            public Exception Error { get; set; }

            public bool Canceled { get; set; }
        }
    }
}
