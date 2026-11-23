using System;
using System.Collections.Generic;
using OpenCvWpfTracking.Services.Communication.CameraServer;

namespace OpenCvWpfTracking.Services.Configuration
{
    /// <summary>고정 장비 ID·채널별 HTTP 서버와 인증·UUID를 하나의 보호 저장소에 보관한다.</summary>
    public static class CameraServerConnectionStore
    {
        /// <summary>장비 ID와 채널에 대응하는 저장 정보를 읽는다. 누락된 항목은 빈 객체를 반환한다.</summary>
        public static Dictionary<string, object> Read(string deviceId, string channel)
        {
            string key = Key(deviceId, channel);

            if (!ProtectedSettingsStore.Current.Exists("CameraServers"))
            {
                return new Dictionary<string, object>();
            }

            var profiles = CameraServerJson.Object(CameraServerJson.Read(ProtectedSettingsStore.Current.Read("CameraServers")));

            return CameraServerJson.Get(profiles, key) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        /// <summary>사용자가 확인한 서버 주소·계정·UUID를 장비 ID와 채널에 연결해 보호 저장한다.</summary>
        public static void Write(string deviceId, string channel, string address, string user, string password, string uuid)
        {
            string key = Key(deviceId, channel);
            CameraServerClient.ValidateOrigin(address);

            if (string.IsNullOrWhiteSpace(uuid) || uuid.Length > 256)
            {
                throw new ArgumentException("서버 UUID를 확인하세요.");
            }

            var profiles = ProtectedSettingsStore.Current.Exists("CameraServers")
                ? CameraServerJson.Object(CameraServerJson.Read(ProtectedSettingsStore.Current.Read("CameraServers")))
                : new Dictionary<string, object>();
            profiles[key] = new Dictionary<string, object>
            {
                { "address", address }, { "user", user }, { "password", password }, { "uuid", uuid }
            };
            ProtectedSettingsStore.Current.Write("CameraServers", CameraServerJson.Write(profiles));
        }

        /// <summary>안정 장비 ID와 EO/IR 채널로 저장 키를 만들고 직접 입력 대상의 모호한 공유 저장을 막는다.</summary>
        private static string Key(string deviceId, string channel)
        {
            if (string.IsNullOrWhiteSpace(deviceId) || deviceId.Length > 128 || deviceId.IndexOfAny(new[] { '|', '/', '\\', '\r', '\n' }) >= 0 ||
                channel != "EO" && channel != "IR")
            {
                throw new ArgumentException("저장할 고정 장비 ID와 EO/IR 채널을 확인하세요.");
            }

            return deviceId + "|" + channel;
        }
    }
}
