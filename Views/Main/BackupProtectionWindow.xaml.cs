using System;
using OpenCvWpfTracking.Common;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OpenCvWpfTracking.Services.Configuration;

namespace OpenCvWpfTracking.Views.Main
{
    /// <summary>백업 작업 동안만 보호 방식과 입력값을 전달하고 사용 후 참조를 해제한다.</summary>
    public sealed class BackupProtectionSelection : IDisposable
    {
        public bool UsePassword { get; private set; }

        public string Password { get; private set; }

        public string KeyFilePath { get; private set; }

        public bool IncludePanoramas { get; private set; }

        /// <summary>검증된 입력을 현재 백업 작업에 전달한다. 설정 파일에는 저장하지 않는다.</summary>
        public BackupProtectionSelection(bool usePassword, string password, string keyFilePath, bool includePanoramas)
        {
            UsePassword = usePassword;
            Password = password;
            KeyFilePath = keyFilePath;
            IncludePanoramas = includePanoramas;
        }

        /// <summary>작업이 끝난 입력 참조를 해제한다. 불변 문자열 메모리의 강제 삭제를 의미하지 않는다.</summary>
        public void Dispose()
        {
            Password = null;
            KeyFilePath = null;
        }
    }

    /// <summary>내보내기 보호 방식을 선택하거나 선택한 백업에 필요한 암호·복구키만 입력받는다.</summary>
    public partial class BackupProtectionWindow : Window
    {
        private readonly bool _exporting;

        private string _keyFile;

        private bool _synchronizingPasswords;

        public BackupProtectionSelection Selection { get; private set; }

        /// <summary>내보내기는 방식 선택을, 복원은 헤더가 지정한 방식의 입력 화면을 구성한다.</summary>
        public BackupProtectionWindow(bool exporting, bool passwordProtected = true, string backupName = null)
        {
            _exporting = exporting;
            InitializeComponent();
            HeadingText.Text = exporting ? "암호화 백업 만들기" : "백업 확인 · 복원";
            InstructionText.Text = exporting
                ? "보호 방식을 정한 뒤 저장할 파일을 선택하세요. 복구키는 백업과 따로 보관하세요."
                : "선택한 파일: " + backupName + "\n백업을 만들 때 사용한 " + (passwordProtected ? "암호를 입력하세요." : "복구키 파일을 선택하세요.");
            PasswordHintText.Text = exporting
                ? "암호는 8~1,024자입니다. 특수문자·한글도 사용할 수 있습니다."
                : "이 백업의 원래 암호를 입력하세요. 암호 확인 입력은 필요하지 않습니다.";
            KeyHintText.Text = exporting
                ? "새 복구키를 만들거나 보관 중인 복구키를 선택하세요."
                : "이 백업을 만들 때 사용한 복구키가 필요합니다. 새 키로는 복원할 수 없습니다.";
            ModePanel.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
            CreateKeyButton.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
            IncludePanoramas.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
            ConfirmationRow.Height = exporting ? new GridLength(34) : new GridLength(0);
            ConfirmationLabel.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
            UsePassword.IsChecked = !exporting && passwordProtected;
            UseRecoveryKey.IsChecked = exporting || !passwordProtected;
            UpdateMode();
            ShowPassword_Changed(this, null);
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
            MinWidth = Math.Min(MinWidth, Width);
            MinHeight = Math.Min(MinHeight, Height);
            Closed += (sender, e) => ClearPasswordInputs();
        }

        /// <summary>선택한 보호 방식에 필요한 입력 영역만 표시한다.</summary>
        private void ProtectionMode_Changed(object sender, RoutedEventArgs e)
        {
            UpdateMode();
        }

        /// <summary>화면 초기화 이후 암호·키 영역의 표시를 일관되게 갱신한다.</summary>
        private void UpdateMode()
        {
            if (PasswordPanel == null || KeyPanel == null) return;

            bool passwordMode = UsePassword.IsChecked == true;
            PasswordPanel.Visibility = passwordMode ? Visibility.Visible : Visibility.Collapsed;
            KeyPanel.Visibility = passwordMode ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>입력 길이·확인값·키 형식을 검사한 뒤 작업용 선택값을 반환한다.</summary>
        private void Continue_Click(object sender, RoutedEventArgs e)
        {
            bool passwordMode = UsePassword.IsChecked == true;

            if (passwordMode)
            {
                if (BackupPassword.Password.Length < 8 || BackupPassword.Password.Length > 1024)
                {
                    ShowInputWarning("백업 암호는 8~1,024자로 입력하세요.");
                    return;
                }

                if (_exporting && BackupPassword.Password != ConfirmPassword.Password)
                {
                    ShowInputWarning("백업 암호와 확인 입력이 일치하지 않습니다.");
                    return;
                }
            }
            else
            {
                byte[] key = null;

                try
                {
                    if (string.IsNullOrEmpty(_keyFile))
                    {
                        ShowInputWarning(_exporting ? "복구키 파일을 선택하거나 새로 만드세요." : "이 백업의 기존 복구키 파일을 선택하세요.");
                        return;
                    }

                    key = PortableSettingsProtection.ReadKeyFile(_keyFile);
                }
                catch (Exception error)
                {
                    ConfigurationOperationLog.Failure("복구키 확인", error);
                    ShowInputWarning(ConfigurationOperationLog.FileError(error));
                    return;
                }
                finally
                {
                    if (key != null) Array.Clear(key, 0, key.Length);
                }
            }

            Selection = new BackupProtectionSelection(passwordMode,
                passwordMode ? BackupPassword.Password : null, passwordMode ? null : _keyFile,
                _exporting && IncludePanoramas.IsChecked == true);
            DialogResult = true;
        }

        /// <summary>사용자가 지정한 새 파일에 복구키를 생성하고 백업 선택 방식으로 설정한다.</summary>
        private void CreateKey_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!_exporting) return;

                var dialog = new SaveFileDialog { Filter = "TORUSS 복구키|*.rei-key", FileName = "TORUSS_복구키_" + DateTime.Now.ToString("yyMMdd") + ".rei-key", OverwritePrompt = false };

                if (dialog.ShowDialog(this) == true)
                {
                    try
                    {
                        if (File.Exists(dialog.FileName))
                        {
                            if (MessageBox.Show(this, ConfigurationNoticeText.Build("이미 있는 복구키 파일입니다.", "새 키로 교체하면 이전 백업을 복원하지 못할 수 있습니다.\n선택한 기존 키를 다시 생성하지 않고 사용합니다.", "이 복구키를 그대로 사용하시겠습니까?"),
                                "기존 복구키 사용", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK)
                                SelectKey(dialog.FileName);
                            return;
                        }

                        ConfigurationOperationLog.Run("복구키 생성", () => PortableSettingsProtection.CreateKeyFile(dialog.FileName));
                        StatusText.Text = "복구키를 생성했습니다. 백업과 따로 보관하세요.";
                    }
                    catch (Exception error)
                    {
                        ConfigurationOperationLog.Failure("복구키 생성", error);
                        ShowInputWarning(ConfigurationOperationLog.FileError(error));
                        return;
                    }

                    if (File.Exists(dialog.FileName))
                    {
                        SelectKey(dialog.FileName);
                    }
                }
            }
            catch (Exception error)
            {
                ConfigurationOperationLog.Failure("복구키 파일 선택", error);
                ShowInputWarning(ConfigurationOperationLog.FileError(error));
            }
        }

        /// <summary>기존 복구키 파일을 선택하고 내용은 화면에 출력하지 않는다.</summary>
        private void ChooseKey_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new OpenFileDialog { Filter = "TORUSS 복구키|*.rei-key", CheckFileExists = true };

                if (dialog.ShowDialog(this) == true)
                {
                    SelectKey(dialog.FileName);
                }
            }
            catch (Exception error)
            {
                ConfigurationOperationLog.Failure("복구키 파일 선택", error);
                ShowInputWarning(ConfigurationOperationLog.FileError(error));
            }
        }

        /// <summary>키 파일의 형식을 확인하고 경로 대신 파일명만 화면에 표시한다.</summary>
        private void SelectKey(string path)
        {
            byte[] key = null;

            try
            {
                key = PortableSettingsProtection.ReadKeyFile(path);
                _keyFile = path;
                KeyFileText.Text = "선택한 키: " + Path.GetFileName(path);
                ConfigurationOperationLog.State("복구키 선택", "형식 확인 완료");
                UseRecoveryKey.IsChecked = true;
            }
            catch (Exception error)
            {
                _keyFile = null;
                KeyFileText.Text = "복구키 파일을 다시 선택하세요.";
                ConfigurationOperationLog.Failure("복구키 선택", error);
                ShowInputWarning(ConfigurationOperationLog.FileError(error));
            }
            finally
            {
                if (key != null)
                {
                    Array.Clear(key, 0, key.Length);
                }
            }
        }

        /// <summary>예상 가능한 입력 오류는 예외 대신 상태 문구와 안내창으로 알린다. 입력 내용은 로그에 남기지 않는다.</summary>
        private void ShowInputWarning(string message)
        {
            StatusText.Text = message;
            ConfigurationOperationLog.State("백업 보호 방식 입력", "확인 필요");
            if (IsLoaded)
                MessageBox.Show(this, ConfigurationNoticeText.Build("입력 내용을 확인하세요.", message), "백업 입력 안내", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>체크한 동안만 두 암호를 표시하며 해제 시 표시용 텍스트 사본을 지운다.</summary>
        private void ShowPassword_Changed(object sender, RoutedEventArgs e)
        {
            if (_synchronizingPasswords || VisibleBackupPassword == null || VisibleConfirmPassword == null)
            {
                return;
            }

            _synchronizingPasswords = true;

            try
            {
                bool visible = ShowPasswordCheckBox.IsChecked == true;
                VisibleBackupPassword.Text = visible ? BackupPassword.Password : string.Empty;
                VisibleConfirmPassword.Text = visible ? ConfirmPassword.Password : string.Empty;
                VisibleBackupPassword.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                VisibleConfirmPassword.Visibility = visible && _exporting ? Visibility.Visible : Visibility.Collapsed;
                BackupPassword.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
                ConfirmPassword.Visibility = !visible && _exporting ? Visibility.Visible : Visibility.Collapsed;
            }
            finally
            {
                _synchronizingPasswords = false;
            }
        }

        /// <summary>가림 입력을 편집할 때 표시 모드의 같은 항목에만 값을 동기화한다.</summary>
        private void PasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_synchronizingPasswords || ShowPasswordCheckBox?.IsChecked != true)
            {
                return;
            }

            _synchronizingPasswords = true;

            try
            {
                if (ReferenceEquals(sender, BackupPassword)) VisibleBackupPassword.Text = BackupPassword.Password;
                else if (ReferenceEquals(sender, ConfirmPassword)) VisibleConfirmPassword.Text = ConfirmPassword.Password;
            }
            finally
            {
                _synchronizingPasswords = false;
            }
        }

        /// <summary>보기 모드에서 편집한 암호를 해당 PasswordBox에만 반영하고 저장소에는 기록하지 않는다.</summary>
        private void VisiblePassword_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_synchronizingPasswords || ShowPasswordCheckBox?.IsChecked != true)
            {
                return;
            }

            _synchronizingPasswords = true;

            try
            {
                if (ReferenceEquals(sender, VisibleBackupPassword)) BackupPassword.Password = VisibleBackupPassword.Text;
                else if (ReferenceEquals(sender, VisibleConfirmPassword)) ConfirmPassword.Password = VisibleConfirmPassword.Text;
            }
            finally
            {
                _synchronizingPasswords = false;
            }
        }

        /// <summary>복구키 방식으로 바꾸면 암호 보기를 해제한다.</summary>
        private void PasswordMode_Unchecked(object sender, RoutedEventArgs e)
        {
            if (ShowPasswordCheckBox != null) ShowPasswordCheckBox.IsChecked = false;
        }

        /// <summary>작업 완료·취소·창 닫기 시 가림/표시 입력을 지우고 암호 보기 기본값으로 되돌린다.</summary>
        private void ClearPasswordInputs()
        {
            ShowPasswordCheckBox.IsChecked = false;
            _synchronizingPasswords = true;

            try
            {
                BackupPassword.Clear();
                ConfirmPassword.Clear();
                VisibleBackupPassword.Clear();
                VisibleConfirmPassword.Clear();
                BackupPassword.Visibility = Visibility.Visible;
                ConfirmPassword.Visibility = _exporting ? Visibility.Visible : Visibility.Collapsed;
                VisibleBackupPassword.Visibility = Visibility.Collapsed;
                VisibleConfirmPassword.Visibility = Visibility.Collapsed;
            }
            finally
            {
                _synchronizingPasswords = false;
            }
        }

    }
}
