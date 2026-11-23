using System;
using System.IO;
using Serilog;
using Serilog.Events;

namespace OpenCvWpfTracking.Common
{
    /// <summary>
    /// 프로그램 운용 이력을 날짜별 파일로 저장하는 Serilog 공통 Logger.
    ///
    /// 장비 연결, RTSP, AI, PTZF, 열상 제어 및 영상처리 상태를
    /// 프로그램 실행 폴더의 Logs 디렉터리에 최대 30일간 보관한다.
    /// </summary>
    internal static class AppLogger
    {
        private static bool _isInitialized;

        /// <summary>
        /// 운용·오류·기술 진단 로그의 저장 경로와 Serilog 출력 구성을 초기화한다.
        /// </summary>
        internal static void Initialize()
        {
            if (_isInitialized)
            {
                return;
            }

            string logDirectoryPath = ResolveLogDirectory();

            string logFilePath = Path.Combine(logDirectoryPath, "rei-viewer-.log");

            string errorLogFilePath = Path.Combine(logDirectoryPath, "rei-viewer-errors-.log");

            string diagnosticLogFilePath = Path.Combine(logDirectoryPath, "rei-viewer-diagnostics-.log");

            var operationalFormatter = new OperationalLogFormatter();

            var technicalFormatter = new ReadableTechnicalLogFormatter();

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .WriteTo.Logger(operational => operational
                    .Filter.ByExcluding(IsDiagnosticOnly)
                    .WriteTo.Debug(formatter: operationalFormatter)
                    .WriteTo.File(
                        operationalFormatter,
                        logFilePath,
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: 30,
                        shared: true))

                // 기술 파일은 요약 여부와 무관하게 원문 이벤트를 발생 순서대로 보존한다.
                .WriteTo.File(
                    technicalFormatter,
                    diagnosticLogFilePath,
                    rollingInterval: RollingInterval.Day,
                    fileSizeLimitBytes: 10 * 1024 * 1024,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: 10,
                    shared: true)

                .WriteTo.Logger(error => error
                    .MinimumLevel.Error()
                    .WriteTo.File(
                        technicalFormatter,
                        errorLogFilePath,
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: 30,
                        shared: true))
                .CreateLogger();

            _isInitialized = true;

            Log.Information("[SYSTEM] 로그 시작 | 프로그램=TORUSS | 일반로그={NormalFile} | 오류로그={ErrorFile} | 진단로그={DiagnosticFile}\n\n일반·Debug: 짧은 운용 이력 / 오류: 코드·원인·조치 / 진단: 전체 기술 상세·반복 성능 샘플", logFilePath, errorLogFilePath, diagnosticLogFilePath);
        }

        /// <summary>속성으로 분리하여 메시지 문자열 검색·중복 렌더링 비용을 피한다.</summary>
        private static bool IsDiagnosticOnly(LogEvent logEvent)
        {
            LogEventPropertyValue value;

            return logEvent.Level < LogEventLevel.Warning && logEvent.Properties.TryGetValue("ViewerDiagnosticOnly", out value) && value is ScalarValue && Equals(((ScalarValue)value).Value, true);
        }

        /// <summary>실행 폴더의 로그 쓰기가 불가능하면 현재 계정의 로컬 로그 폴더를 사용한다.</summary>
        private static string ResolveLogDirectory(string preferred = null, string fallback = null)
        {
            preferred = preferred ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");

            try
            {
                CheckLogDirectory(preferred);
                return preferred;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            fallback = fallback ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TORUSS", "REI", "V35_RTSP_Config", "Logs");
            CheckLogDirectory(fallback);
            return fallback;
        }

        /// <summary>폴더 생성과 작은 임시 파일 쓰기로 로그 저장 권한을 실제 확인한다.</summary>
        private static void CheckLogDirectory(string path)
        {
            Directory.CreateDirectory(path);
            string probe = Path.Combine(path, Guid.NewGuid().ToString("N") + ".tmp");
            using (var output = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            File.Delete(probe);
        }

        /// <summary>
        /// 남은 로그를 기록하고 로깅 출력 자원을 종료한다.
        /// </summary>
        internal static void Shutdown()
        {
            if (!_isInitialized)
            {
                return;
            }

            Log.Information("[SYSTEM] Logger Shutdown");

            Log.CloseAndFlush();

            _isInitialized = false;
        }
    }
}
