using System;
using OpenCvWpfTracking.Common;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCvWpfTracking.Services.Configuration;

namespace OpenCvWpfTracking.Views.Main
{
    /// <summary>사용자 파일 선택·암호 입력·복원 확인을 전달하고 보호 처리는 서비스에 맡긴다.</summary>
    public partial class ProtectedSettingsWindow : Window
    {
        private readonly SettingsBackupService _service;

        private readonly bool _startup;

        private bool _busy;

        private CancellationTokenSource _operationCancellation;

        private DateTime _lastProgress;

        public bool ChangedSettings { get; private set; }

        /// <summary>시작 시 필수 설정 복원 또는 운용 중 백업 창을 구성한다.</summary>
        public ProtectedSettingsWindow(bool startup)
        {
            InitializeComponent();
            _startup = startup;
            _service = new SettingsBackupService(ProtectedSettingsStore.Current, AppDomain.CurrentDomain.BaseDirectory);
            StatusText.Text = _service.IsReady() ? "현재 PC의 보호 설정을 읽을 수 있습니다." : "장비 설정을 가져오거나 암호화 백업을 복원하세요.";
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
            MinWidth = Math.Min(MinWidth, Width);
            MinHeight = Math.Min(MinHeight, Height);
            Closing += Window_Closing;
        }

        /// <summary>기존 장비 CSV를 선택하고 원본 유지·보호 저장 전에 사용자가 확인한다.</summary>
        private async void ImportDevices_Click(object sender, RoutedEventArgs e)
        {
            await GuardInputAsync(async () =>
            {
                var dialog = new OpenFileDialog { Filter = "장비 CSV|Devices.csv|CSV 파일|*.csv", CheckFileExists = true };

                if (dialog.ShowDialog(this) == true && Confirm(ConfigurationNoticeText.Build("장비 설정을 가져옵니다.", "선택한 CSV를 현재 PC의 보호 설정으로 저장합니다.\n원본 파일은 유지하며, 적용 후 프로그램을 다시 실행해야 합니다.", "가져오시겠습니까?")))
                {
                    await RunAsync(() =>
                    {
                        int count = _service.ImportDeviceCsv(dialog.FileName);
                        return "장비 " + count + "개 보호 저장 완료. 원본 CSV·XLSX·과거 배포본은 별도 보관 중이며 자동 삭제하지 않았습니다.";
                    }, true);
                }
            });
        }

        /// <summary>선택한 기존 사용자 설정을 보호된 복원 대기값으로 가져온다.</summary>
        private async void ImportUserSettings_Click(object sender, RoutedEventArgs e)
        {
            await GuardInputAsync(async () =>
            {
                var dialog = new OpenFileDialog { Filter = "사용자 설정|user.config|설정 파일|*.config", CheckFileExists = true };

                if (dialog.ShowDialog(this) == true && Confirm(ConfigurationNoticeText.Build("사용자 설정을 가져옵니다.", "선택한 user.config의 영상 주소와 선택값을 보호 저장합니다.\n원본은 유지하며 다음 실행부터 적용합니다.", "가져오시겠습니까?")))
                {
                    await RunAsync(() =>
                    {
                        _service.ImportUserSettings(dialog.FileName);
                        return "사용자 영상 주소와 선택값을 보호 저장했습니다.";
                    }, true);
                }
            });
        }

        /// <summary>보호 방식·입력을 먼저 확인한 뒤 저장 경로를 받아 백업한다.</summary>
        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            await GuardInputAsync(async () =>
            {
                if (_busy) return;

                var protection = new BackupProtectionWindow(true) { Owner = this };

                if (protection.ShowDialog() != true) return;

                using (BackupProtectionSelection selection = protection.Selection)
                {
                    var dialog = new SaveFileDialog { Filter = "TORUSS 암호화 백업|*.rei-backup", FileName = "V35_설정백업_" + DateTime.Now.ToString("yyMMdd") + ".rei-backup", OverwritePrompt = false, AddExtension = true, DefaultExt = ".rei-backup" };

                    if (dialog.ShowDialog(this) != true) return;

                    if (!string.Equals(Path.GetExtension(dialog.FileName), ".rei-backup", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowError(new InvalidOperationException(), "백업 파일명은 .rei-backup 확장자로 저장하세요. 다른 종류의 파일은 교체하지 않습니다.");
                        return;
                    }

                    if (string.Equals(Path.GetFullPath(dialog.FileName),
                        string.IsNullOrEmpty(selection.KeyFilePath) ? null : Path.GetFullPath(selection.KeyFilePath), StringComparison.OrdinalIgnoreCase))
                    {
                        ShowError(new InvalidOperationException(), "백업 파일과 복구키는 서로 다른 파일이어야 합니다.");
                        return;
                    }

                    bool overwrite = File.Exists(dialog.FileName);
                    if (overwrite && !Confirm(ConfigurationNoticeText.Build("같은 이름의 백업 파일이 있습니다.", "새 백업의 검증이 끝나면 기존 파일을 교체합니다.\n실패하거나 취소하면 기존 백업은 유지됩니다.", "덮어쓰시겠습니까?")))
                    {
                        ConfigurationOperationLog.State("백업 내보내기", "덮어쓰기 확인 취소");
                        return;
                    }

                    await RunAsync(() => WithKey(!selection.UsePassword, selection.KeyFilePath, key =>
                    {
                        _service.Export(dialog.FileName, key, selection.Password, selection.IncludePanoramas, ReportProgress, _operationCancellation.Token, overwrite);
                        return "암호화 백업 저장·복호화 대조 완료. 장비 연결 성공을 의미하지는 않습니다.";
                    }), false, true);
                }
            });
        }

        /// <summary>파일 선택 후 보호 방식을 판별하고 해당 입력만 받은 뒤 검증·미리보기·복원을 진행한다.</summary>
        private async void Restore_Click(object sender, RoutedEventArgs e)
        {
            await GuardInputAsync(async () =>
            {
                if (_busy) return;

                var dialog = new OpenFileDialog { Filter = "TORUSS 암호화 백업|*.rei-backup", CheckFileExists = true };

                if (dialog.ShowDialog(this) != true) return;

                bool passwordProtected;

                try
                {
                    passwordProtected = PortableSettingsProtection.RequiresPassword(dialog.FileName);
                }
                catch (Exception error)
                {
                    ShowError(error);
                    return;
                }

                var protection = new BackupProtectionWindow(false, passwordProtected, Path.GetFileName(dialog.FileName)) { Owner = this };

                if (protection.ShowDialog() != true) return;

                using (BackupProtectionSelection selection = protection.Selection)
                {
                    await RunAsync(() => WithKey(!selection.UsePassword, selection.KeyFilePath, key =>
                    {
                        using (SettingsRestorePreview preview = _service.Preview(dialog.FileName, key, selection.Password, ReportProgress, _operationCancellation.Token))
                        {
                            bool accepted = Dispatcher.Invoke(() => Confirm(ConfigurationNoticeText.Build(
                                "선택한 백업의 검증을 완료했습니다.",
                                "장비 " + preview.DeviceIds.Length + "개 / 자료 " + preview.FileCount + "개 / " + (preview.TotalBytes / 1048576.0).ToString("F1") + " MB\n" +
                                "장비 ID: " + string.Join(", ", preview.DeviceIds) + "\n\n" +
                                "현재 설정은 보호된 복구 기록으로 보존합니다.\n기존 파일과 겹치는 운용 자료는 교체합니다.\n복원 후 프로그램을 다시 실행해야 합니다.\n서버 설정은 변경하지 않습니다.",
                                "이 백업을 복원하시겠습니까?")));

                            if (!accepted)
                            {
                                ConfigurationOperationLog.State("백업 복원", "미리보기 확인 취소 / 설정 교체 안 함");
                                return "복원을 취소했습니다. 현재 설정을 유지합니다.";
                            }

                            _service.Restore(preview, ReportProgress, _operationCancellation.Token);
                            return "설정·자료 복원 및 대조 완료. 다시 실행한 뒤 네트워크·모델·영상·AI 매핑을 확인하세요.";
                        }
                    }), true, true);
                }
            });
        }

        /// <summary>키 파일을 필요한 작업 동안만 메모리에 읽고 작업 후 작업용 키를 지운다.</summary>
        private static string WithKey(bool useKey, string path, Func<byte[], string> operation)
        {
            byte[] key = null;

            try
            {
                if (useKey)
                {
                    if (string.IsNullOrEmpty(path))
                    {
                        throw new InvalidOperationException("복구키 파일을 선택하거나 새로 만드세요.");
                    }

                    key = PortableSettingsProtection.ReadKeyFile(path);
                }

                return operation(key);
            }
            finally
            {
                if (key != null)
                {
                    Array.Clear(key, 0, key.Length);
                }
            }
        }

        /// <summary>긴 암호화·파일 처리를 UI 스레드 밖에서 실행하고 본문이나 비밀정보 없는 결과를 표시한다.</summary>
        private async Task RunAsync(Func<string> operation, bool changesSettings, bool canCancel = false)
        {
            if (_busy)
            {
                return;
            }

            _busy = true;
            _operationCancellation = new CancellationTokenSource();
            _lastProgress = DateTime.MinValue;
            CancelOperationButton.IsEnabled = canCancel;
            Operations.IsEnabled = false;
            CloseSettingsButton.IsEnabled = false;
            StatusText.Text = "검증·보호 처리를 진행 중입니다…";

            try
            {
                // 작업 스레드 안에서 예외를 처리하여 Task 경계를 넘어 미처리 예외로 전달하지 않는다.
                OperationOutcome outcome = await Task.Run(() =>
                {
                    try { return new OperationOutcome { Message = operation() }; }
                    catch (OperationCanceledException) { return new OperationOutcome { Canceled = true }; }
                    catch (Exception error) { return new OperationOutcome { Error = error }; }
                });

                if (outcome.Canceled)
                {
                    StatusText.Text = "작업을 취소했습니다. 백업 저장·복원의 정리와 원복을 완료했습니다.";
                    ConfigurationOperationLog.State("설정 작업", "취소 처리 완료");
                }
                else if (outcome.Error != null)
                {
                    ShowError(outcome.Error);
                }
                else
                {
                    StatusText.Text = outcome.Message;
                    ChangedSettings |= changesSettings && SettingsBackupService.RestartRequired;
                }
            }
            catch (Exception error)
            {
                ShowError(error);
            }
            finally
            {
                Operations.IsEnabled = true;
                _busy = false;
                CancelOperationButton.IsEnabled = false;
                _operationCancellation.Dispose();
                _operationCancellation = null;
                CloseSettingsButton.IsEnabled = true;
            }
        }

        /// <summary>작업 결과와 처리된 오류를 UI 스레드에 전달한다. 원시 예외를 Task 밖으로 던지지 않는다.</summary>
        private sealed class OperationOutcome
        {
            public string Message { get; set; }

            public Exception Error { get; set; }

            public bool Canceled { get; set; }
        }

        /// <summary>파일 선택·대화상자 단계의 실패도 안내로 처리해 async 이벤트 밖으로 전파하지 않는다.</summary>
        private async Task GuardInputAsync(Func<Task> action)
        {
            try { await action(); }
            catch (Exception error) { ShowError(error); }
        }

        /// <summary>안전한 오류 안내를 화면과 메시지창에 표시하고 비민감 오류 코드만 로그에 남긴다.</summary>
        private void ShowError(Exception error, string instruction = null)
        {
            ConfigurationOperationLog.Failure("설정 보호·백업", error);
            StatusText.Text = instruction ?? ConfigurationOperationLog.FileError(error);
            if (IsLoaded)
                MessageBox.Show(this, ConfigurationNoticeText.Build("설정 작업을 완료하지 못했습니다.", StatusText.Text), "설정 보호·백업 안내", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>백그라운드 작업의 취소를 확인하고 0.2초 간격으로 용량·단계만 표시한다.</summary>
        private void ReportProgress(string message)
        {
            _operationCancellation?.Token.ThrowIfCancellationRequested();

            if ((DateTime.UtcNow - _lastProgress).TotalMilliseconds < 200)
            {
                return;
            }

            _lastProgress = DateTime.UtcNow;
            Dispatcher.Invoke(() => StatusText.Text = message);
        }

        /// <summary>진행 중인 백업·검증·복원에 취소를 요청하며 복원 중 변경은 서비스에서 원복한다.</summary>
        private void CancelOperation_Click(object sender, RoutedEventArgs e)
        {
            _operationCancellation?.Cancel();
            ConfigurationOperationLog.State("설정 작업", "취소 요청");
            CancelOperationButton.IsEnabled = false;
            StatusText.Text = "취소 요청 중입니다. 자료 정리·원복이 끝날 때까지 기다려 주세요.";
        }

        /// <summary>대상과 변경 영향을 확인한 경우에만 파일 가져오기·복원을 진행한다.</summary>
        private bool Confirm(string message)
        {
            return MessageBox.Show(this, message, "설정 작업 확인", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK;
        }

        /// <summary>시작 단계는 유효한 장비 설정을 준비한 경우에만 실행을 계속한다.</summary>
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (!_busy)
            {
                DialogResult = !_startup || _service.IsReady();
            }
        }

        /// <summary>파일 작업 중에는 창 종료를 막아 검증·원복이 끝날 때까지 기다린다.</summary>
        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }

        }
    }
}
