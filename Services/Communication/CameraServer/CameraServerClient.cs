using System;
using OpenCvWpfTracking.Common;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OpenCvWpfTracking.Services.Communication.CameraServer
{
    /// <summary>서버의 공개 JSON 자료를 제한된 크기와 깊이로 읽고 직렬화한다.</summary>
    public static class CameraServerJson
    {
        /// <summary>JSON 문자열을 객체 또는 배열로 읽으며 응답 크기와 중첩 깊이를 제한한다.</summary>
        public static object Read(string json)
        {
            try
            {
                return new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 32 }.DeserializeObject(json);
            }
            catch (ArgumentException)
            {
                throw new FormatException("서버 JSON 형식·크기·중첩 깊이를 확인하세요.");
            }
            catch (InvalidOperationException)
            {
                throw new FormatException("서버 JSON 형식·크기·중첩 깊이를 확인하세요.");
            }
        }

        /// <summary>전달할 설정 객체를 JSON 문자열로 변환한다.</summary>
        public static string Write(object value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 32 }.Serialize(value);
        }

        /// <summary>JSON 객체를 검사하고 다른 형식은 명세 불일치로 거부한다.</summary>
        public static Dictionary<string, object> Object(object value)
        {
            return value as Dictionary<string, object> ?? throw new FormatException("서버 JSON 객체 형식을 확인하세요.");
        }

        /// <summary>객체의 선택 항목을 읽고 누락되면 null을 반환한다.</summary>
        public static object Get(Dictionary<string, object> value, string key)
        {
            object item;

            return value != null && value.TryGetValue(key, out item) ? item : null;
        }

        /// <summary>서버 문자열 항목을 읽고 누락되면 빈 문자열로 표시한다.</summary>
        public static string Text(Dictionary<string, object> value, string key)
        {
            return Get(value, key) as string ?? string.Empty;
        }
    }

    /// <summary>단일 서버와 계정의 Digest 인증·취소·응답 제한을 관리한다. 변경 요청을 자동 반복하지 않는다.</summary>
    public sealed class CameraServerClient : OpenCvWpfTracking.Services.Contracts.ICameraServerClient
    {
        private readonly HttpClient _http;

        private readonly Uri _origin;

        private readonly string _user;

        private string _password;

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        private Dictionary<string, string> _challenge;

        private string _cnonce;

        private uint _nonceCount;

        /// <summary>서버 origin과 사용자가 입력한 계정으로 관리 연결을 만든다. 생성만으로 접속하지 않는다.</summary>
        public CameraServerClient(string address, string user, string password)
        {
            _origin = ValidateOrigin(address);
            _user = user ?? string.Empty;
            _password = password ?? string.Empty;

            if (_user.IndexOfAny(new[] { '\r', '\n', ':', '"' }) >= 0)
            {
                throw new ArgumentException("계정 이름의 문자를 확인하세요.");
            }

            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseDefaultCredentials = false,
                Credentials = null,
                UseProxy = false
            };

            _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        /// <summary>인증정보·쿼리·추가 경로가 없는 HTTP 또는 HTTPS 서버 주소만 허용한다.</summary>
        public static Uri ValidateOrigin(string address)
        {
            Uri uri;

            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
                uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
            {
                throw new ArgumentException("서버 주소는 http://장비주소:포트 형식으로 입력하세요.");
            }

            return uri;
        }

        /// <summary>문서에 정의한 읽기 경로를 조회하고 JSON 객체 또는 배열을 반환한다.</summary>
        public Task<object> GetAsync(string path, CancellationToken cancellation)
        {
            if (!Regex.IsMatch(path ?? string.Empty,
                @"^/(healthz|api/(status|device|cameras|cameras/video[0-9]+/(formats|controls)|v4l2/(status|controls)(\?device=[A-Za-z0-9%._~-]+)?|time(\?zones=1)?|network|management/backup))$"))
            {
                throw new ArgumentException("허용되지 않은 조회 경로입니다.");
            }

            return SendAsync(HttpMethod.Get, path, null, cancellation);
        }

        /// <summary>검증된 전체 영상 설정 또는 V4L2 변경만 한 번 전송한다. 시간 초과는 적용 여부 확인이 필요하다.</summary>
        public Task<object> PostAsync(string path, Dictionary<string, object> body, CancellationToken cancellation)
        {
            if (path != "/api/config" && path != "/api/v4l2/controls")
            {
                throw new ArgumentException("이 버전에서 제공하지 않는 변경 기능입니다.");
            }

            string json = CameraServerJson.Write(body ?? throw new ArgumentNullException(nameof(body)));

            if (Encoding.UTF8.GetByteCount(json) > 16384)
            {
                throw new ArgumentException("변경 요청이 서버의 16,384바이트 제한을 초과합니다.");
            }

            return SendAsync(HttpMethod.Post, path, json, cancellation);
        }

        /// <summary>요청을 직렬화하고 최초 401 또는 새 nonce에만 인증을 재협상한다. 오류 본문은 로그로 전달하지 않는다.</summary>
        private Task<object> SendAsync(HttpMethod method, string path, string json, CancellationToken cancellation)
        {
            string operation = "카메라 서버 HTTP " + method.Method + " " + path.Split('?')[0];
            return ConfigurationOperationLog.RunAsync(operation, () => SendCoreAsync(method, path, json, cancellation));
        }

        /// <summary>단일 요청의 Digest 협상·전송·응답 제한을 처리한다. 변경 POST는 자동 재시도하지 않는다.</summary>
        private async Task<object> SendCoreAsync(HttpMethod method, string path, string json, CancellationToken cancellation)
        {
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(12));

                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        using (var request = new HttpRequestMessage(method, new Uri(_origin, path)))
                        {
                            if (json != null)
                            {
                                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                            }

                            if (_challenge != null && path != "/healthz")
                            {
                                request.Headers.TryAddWithoutValidation("Authorization", Authorization(method.Method, request.RequestUri.PathAndQuery));
                            }

                            using (HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                            using (timeout.Token.Register(() => response.Dispose()))
                            {
                                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0 && path != "/healthz")
                                {
                                    string digest = null;

                                    foreach (var item in response.Headers.WwwAuthenticate)
                                    {
                                        if (string.Equals(item.Scheme, "Digest", StringComparison.OrdinalIgnoreCase))
                                        {
                                            digest = item.Parameter;
                                            break;
                                        }
                                    }

                                    if (string.IsNullOrEmpty(digest))
                                    {
                                        throw new CameraServerException(401, "서버가 문서의 Digest 인증을 제공하지 않습니다. RTSP 송출 서버 주소·포트를 확인하세요. 기존 WEB 제어 서버와는 별도 서비스입니다.");
                                    }

                                    SetChallenge(digest);
                                    continue;
                                }

                                if (!response.IsSuccessStatusCode)
                                {
                                    throw new CameraServerException((int)response.StatusCode,
                                        response.StatusCode == HttpStatusCode.Unauthorized
                                            ? "인증 실패: 계정과 서버 Digest 초기화 여부를 확인하세요."
                                            : response.StatusCode == HttpStatusCode.NotFound
                                                ? "HTTP 404: " + request.RequestUri.AbsolutePath + " API가 없습니다. RTSP 송출 서버 주소·포트·배포 버전을 확인하세요. 기존 WEB 제어 웹 주소와 다를 수 있습니다."
                                                : "서버 요청 오류 HTTP " + (int)response.StatusCode + ". 실제 상태를 다시 조회하세요.");
                                }

                                try
                                {
                                    using (Stream input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                    using (var output = new MemoryStream())
                                    {
                                        byte[] buffer = new byte[8192];
                                        int count;

                                        while ((count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) != 0)
                                        {
                                            if (output.Length + count > 1048576)
                                            {
                                                throw new FormatException("서버 응답이 클라이언트의 1MB 제한을 초과합니다.");
                                            }

                                            output.Write(buffer, 0, count);
                                        }

                                        return CameraServerJson.Read(Encoding.UTF8.GetString(output.ToArray()));
                                    }
                                }
                                catch (Exception) when (timeout.IsCancellationRequested)
                                {
                                    // .NET Framework의 본문 읽기는 토큰만으로 즉시 중단되지 않아 응답도 닫는다.
                                    throw new OperationCanceledException(timeout.Token);
                                }
                            }
                        }
                    }

                    throw new CameraServerException(401, "서버 인증을 완료하지 못했습니다.");
                }
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new TimeoutException(method == HttpMethod.Post
                    ? "응답 시간 초과: 변경됐을 수 있습니다. 다시 적용하지 말고 상태를 조회하세요."
                    : "상태 조회 시간 초과입니다. 연결을 확인하세요.");
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>서버 Digest 챌린지에서 명세의 realm·MD5·auth와 nonce를 확인하고 인증 세대를 바꾼다.</summary>
        private void SetChallenge(string header)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match match in Regex.Matches(header ?? string.Empty, "([A-Za-z][A-Za-z0-9_-]*)\\s*=\\s*(?:\"([^\"]*)\"|([^,\\s]+))"))
            {
                values[match.Groups[1].Value] = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
            }

            string realm, nonce, algorithm, qop;

            if (!values.TryGetValue("realm", out realm) || realm != "Global Systems Camera Server" ||
                !values.TryGetValue("nonce", out nonce) || string.IsNullOrEmpty(nonce) || nonce.IndexOfAny(new[] { '\r', '\n', '"' }) >= 0 ||
                (values.TryGetValue("algorithm", out algorithm) && !string.Equals(algorithm, "MD5", StringComparison.OrdinalIgnoreCase)) ||
                !values.TryGetValue("qop", out qop) || Array.Find(qop.Split(','), x => x.Trim() == "auth") == null)
            {
                throw new CameraServerException(401, "서버의 MD5/auth Digest 인증 규격을 확인하세요.");
            }

            _challenge = values;
            _nonceCount = 0;
            byte[] random = new byte[16];

            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(random);
            }

            _cnonce = BitConverter.ToString(random).Replace("-", string.Empty).ToLowerInvariant();
        }

        /// <summary>실제 HTTP 메서드와 최종 URI로 인증 값을 만들고 같은 세션의 nonce count를 증가시킨다.</summary>
        private string Authorization(string method, string path)
        {
            string nc = checked(++_nonceCount).ToString("x8", CultureInfo.InvariantCulture);
            string nonce = _challenge["nonce"];
            string realm = _challenge["realm"];
            string response = Md5(Md5(_user + ":" + realm + ":" + _password) + ":" + nonce + ":" + nc + ":" + _cnonce + ":auth:" + Md5(method + ":" + path));
            string result = "Digest username=\"" + Escape(_user) + "\", realm=\"" + Escape(realm) + "\", nonce=\"" + Escape(nonce) + "\", uri=\"" + Escape(path) + "\", algorithm=MD5, qop=auth, nc=" + nc + ", cnonce=\"" + _cnonce + "\", response=\"" + response + "\"";
            string opaque;

            if (_challenge.TryGetValue("opaque", out opaque))
            {
                result += ", opaque=\"" + Escape(opaque) + "\"";
            }

            return result;
        }

        /// <summary>Digest 인용 문자열의 역슬래시·따옴표를 이스케이프하고 줄바꿈을 거부한다.</summary>
        private static string Escape(string value)
        {
            if (value.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                throw new FormatException("Digest 문자열 형식 오류입니다.");
            }

            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        /// <summary>문서의 Digest MD5 계산용 UTF-8 문자열을 16진수 해시로 변환한다.</summary>
        private static string Md5(string value)
        {
            using (var md5 = MD5.Create())
            {
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>관리 연결과 인증 참조를 해제한다. 호출자는 진행 중인 요청을 먼저 취소한다.</summary>
        public void Dispose()
        {
            _password = null;
            _http.Dispose();
        }
    }

    /// <summary>본문이나 인증정보 없이 HTTP 상태와 운용 안내만 전달한다.</summary>
    public sealed class CameraServerException : Exception
    {
        public int StatusCode { get; }

        /// <summary>HTTP 상태 코드와 비민감 오류 설명을 보관한다.</summary>
        public CameraServerException(int statusCode, string message) : base(message)
        {
            StatusCode = statusCode;
        }
    }
}
