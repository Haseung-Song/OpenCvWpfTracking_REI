using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using OpenCvWpfTracking.Services.Communication.CameraServer;

namespace OpenCvWpfTracking.Common
{
    /// <summary>설정 작업의 고정된 이름·결과·오류 코드만 공통 로그로 전달한다. 입력값과 원시 예외는 기록하지 않는다.</summary>
    internal static class ConfigurationOperationLog
    {
        /// <summary>호출자가 정한 비민감 작업 이름과 단계를 기록한다.</summary>
        internal static void State(string operation, string stage)
        {
            ConsoleLogHelper.State("CONFIG OPERATION", operation + " / " + stage);
        }

        /// <summary>실패 예외의 종류·코드만 기록하고 경로·암호가 포함될 수 있는 본문과 스택은 제외한다.</summary>
        internal static void Failure(string operation, Exception error)
        {
            if (error is OperationCanceledException)
            {
                State(operation, "취소");
                return;
            }

            var http = error as CameraServerException;
            string code = http == null ? error.GetType().Name + " / HRESULT=0x" + error.HResult.ToString("X8")
                : "HTTP " + http.StatusCode;
            ConsoleLogHelper.Error("CONFIG OPERATION", operation + " / 실패 / " + code + " / " + FileError(error));
        }

        /// <summary>설정 서비스 호출의 시작·실제 완료·취소·실패를 기록하고 원래 결과를 전달한다.</summary>
        internal static T Run<T>(string operation, Func<T> action)
        {
            State(operation, "시작");

            try
            {
                T result = action();
                State(operation, "완료");
                return result;
            }
            catch (Exception error)
            {
                Failure(operation, error);
                throw;
            }
        }

        /// <summary>반환값 없는 서비스 작업을 같은 로그 경로로 실행한다.</summary>
        internal static void Run(string operation, Action action)
        {
            Run(operation, () => { action(); return true; });
        }

        /// <summary>허용한 HTTP 경로 등 비민감 작업 이름으로 비동기 요청 결과를 기록한다.</summary>
        internal static async Task<T> RunAsync<T>(string operation, Func<Task<T>> action)
        {
            State(operation, "시작");

            try
            {
                T result = await action().ConfigureAwait(false);
                State(operation, "완료");
                return result;
            }
            catch (Exception error)
            {
                Failure(operation, error);
                throw;
            }
        }

        /// <summary>파일·인증 오류를 사용자 조치가 가능한 고정 안내로 바꾼다. 원시 예외 본문은 노출하지 않는다.</summary>
        internal static string FileError(Exception error)
        {
            // 직접 정의한 비민감 안내만 허용한다. 외부 파일·서버에서 온 임의 본문은 반환하지 않는다.
            if (error.Message == "장비 보호 설정을 먼저 가져오거나 복원하세요.")
                return "장비 보호 설정을 먼저 가져오거나 복원한 뒤 백업을 만드세요.";
            if (error.Message == "백업 자료가 100,000개를 초과합니다. 자료를 나눠 보관하세요.")
                return "자료 개수가 100,000개를 초과했습니다. 파노라마를 제외하거나 자료를 나눠 백업하세요.";
            if (error.Message == "백업 생성 중 저장 대상이 변경됐습니다. 다시 확인하세요.")
                return "백업 생성 중 같은 파일이 변경됐습니다. 변경된 파일을 유지했으니 대상을 다시 확인하세요.";
            if (error.Message == "중단된 복원 기록을 먼저 복구해야 합니다.")
                return "중단된 복원 기록이 있습니다. 프로그램을 다시 실행해 원복을 마친 뒤 시도하세요.";
            var http = error as CameraServerException;
            if (http != null)
                return http.StatusCode == 404
                    ? "HTTP 404: 해당 API가 없습니다. RTSP 송출 서버의 HTTP 주소·포트·배포 버전을 확인하세요."
                    : http.StatusCode == 401
                        ? "HTTP 401: RTSP 송출 서버의 Digest 인증 지원과 계정을 확인하세요."
                        : "서버 요청 오류 HTTP " + http.StatusCode + ". 변경 요청이었다면 실제 상태를 다시 조회하세요.";
            if (error is TimeoutException)
                return "서버 응답 시간이 초과됐습니다. 변경을 요청했다면 적용 여부를 다시 조회하세요.";
            if (error is UnauthorizedAccessException || error is System.Security.SecurityException)
                return "파일 쓰기·읽기 권한이 없거나 읽기 전용입니다. 파일 속성과 저장 폴더 권한을 확인하세요.";
            if (error is FileNotFoundException || error is DirectoryNotFoundException)
                return "선택한 파일 또는 폴더를 찾을 수 없습니다. 파일 위치를 다시 선택하세요.";
            if (error is PathTooLongException)
                return "파일 경로가 너무 깁니다. 더 짧은 폴더나 파일명을 선택하세요.";
            if (error is EndOfStreamException || error is InvalidDataException)
                return "파일이 손상됐거나 지원하지 않는 형식입니다. 올바른 백업·설정 파일인지 확인하세요.";
            if (error is CryptographicException)
                return "암호 또는 복구키가 맞지 않거나 파일이 변조됐습니다. 백업을 만들 때의 입력을 확인하세요.";
            if (error is NotSupportedException)
                return "이 저장 위치에서 안전한 파일 교체를 지원하지 않습니다. 로컬 디스크의 다른 폴더를 선택하세요.";
            if (error is IOException)
            {
                int code = error.HResult & 0xFFFF;
                if (code == 112 || code == 39) return "저장 공간이 부족합니다. 여유 공간을 확보한 뒤 다시 시도하세요.";
                if (code == 32 || code == 33) return "다른 프로그램이 파일을 사용 중입니다. 파일을 닫은 뒤 다시 시도하세요.";
                return "파일을 저장·교체·읽지 못했습니다. 파일 사용 여부·저장 공간·폴더 권한을 확인하세요.";
            }
            if (error is ArgumentException || error is InvalidOperationException)
                return "입력값 또는 현재 설정 상태를 확인하세요. 파일과 보호 방식을 다시 선택한 뒤 시도하세요.";
            return "작업을 완료하지 못했습니다. 현재 상태를 확인한 뒤 다시 시도하세요. 자세한 오류 코드는 로그에 기록했습니다.";
        }
    }
}
