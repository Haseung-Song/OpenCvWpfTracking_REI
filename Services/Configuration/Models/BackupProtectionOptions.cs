using System;

namespace OpenCvWpfTracking.Services.Configuration.Models
{
    /// <summary>백업 작업 동안만 보호 방식과 입력값을 전달하고 사용 후 참조를 해제한다.</summary>
    public sealed class BackupProtectionOptions : IDisposable
    {
        public bool UsePassword { get; private set; }

        public string Password { get; private set; }

        public string KeyFilePath { get; private set; }

        public bool IncludePanoramas { get; private set; }

        /// <summary>검증된 입력을 현재 백업 작업에 전달한다. 설정 파일에는 저장하지 않는다.</summary>
        public BackupProtectionOptions(bool usePassword, string password, string keyFilePath, bool includePanoramas)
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

}
