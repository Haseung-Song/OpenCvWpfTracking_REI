using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OpenCvWpfTracking.Services.Contracts
{
    /// <summary>카메라 서버 모델이 사용하는 HTTP 조회·변경 계약이다.</summary>
    public interface ICameraServerClient : IDisposable
    {
        /// <summary>허용한 경로를 조회해 해석한 JSON을 반환한다.</summary>
        Task<object> GetAsync(string path, CancellationToken cancellation);

        /// <summary>검증한 설정을 한 번 전송하고 응답 JSON을 반환한다.</summary>
        Task<object> PostAsync(string path, Dictionary<string, object> body, CancellationToken cancellation);
    }
}
