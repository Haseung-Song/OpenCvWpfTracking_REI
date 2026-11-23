using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenCvWpfTracking.Services.Communication.CameraServer
{
    /// <summary>서버 설정과 V4L2 값을 기존 PTZF 규격과 분리해 검증한다.</summary>
    public static class CameraServerValidation
    {
        /// <summary>서버가 조회한 전체 설정의 필드·범위·두 출력 프로필을 확인한다.</summary>
        public static void Configuration(Dictionary<string, object> config)
        {
            Keys(config, "device,input_format,width,height,fps,enabled,profiles,acceleration,h264_source");
            Device(CameraServerJson.Text(config, "device"));
            Choice(config, "input_format", "auto", "raw", "mjpeg", "h264");
            Integer(config, "width", 16, 7680);
            Integer(config, "height", 16, 4320);
            Integer(config, "fps", 1, 120);
            Boolean(config, "enabled");

            if (config.ContainsKey("acceleration"))
            {
                Choice(config, "acceleration", "auto", "hardware", "software");
            }

            if (config.ContainsKey("h264_source"))
            {
                Choice(config, "h264_source", "v4l2", "uvc");
            }

            var profiles = CameraServerJson.Object(CameraServerJson.Get(config, "profiles"));
            Keys(profiles, "primary,secondary");

            foreach (string name in new[] { "primary", "secondary" })
            {
                var profile = CameraServerJson.Object(CameraServerJson.Get(profiles, name));
                Keys(profile, "width,height,bitrate,mode,enabled");

                if (Integer(profile, "width", 16, 7680) % 2 != 0 || Integer(profile, "height", 16, 4320) % 2 != 0)
                {
                    throw new FormatException("출력 프로필 너비·높이는 짝수여야 합니다.");
                }

                Integer(profile, "bitrate", 128, 50000);

                if (profile.ContainsKey("mode"))
                {
                    Choice(profile, "mode", "auto", "passthrough", "transcode");
                }

                if (profile.ContainsKey("enabled"))
                {
                    Boolean(profile, "enabled");
                }

                if (CameraServerJson.Text(profile, "mode") == "passthrough" &&
                    (CameraServerJson.Text(config, "input_format") != "auto" && CameraServerJson.Text(config, "input_format") != "h264" ||
                     Convert.ToInt64(profile["width"]) != Convert.ToInt64(config["width"]) ||
                     Convert.ToInt64(profile["height"]) != Convert.ToInt64(config["height"])))
                {
                    throw new FormatException("원본 전달은 auto/h264 입력과 입력 크기에 맞는 출력 프로필이 필요합니다.");
                }
            }
        }

        /// <summary>서버가 보고한 쓰기 가능 여부·정수 범위·step·실제 메뉴 값으로 변경 값을 검사한다.</summary>
        public static long Control(Dictionary<string, object> metadata, string text)
        {
            if (!(CameraServerJson.Get(metadata, "writable") is bool) || !(bool)metadata["writable"])
            {
                throw new FormatException("현재 읽기 전용인 속성입니다. 자동 모드와 장치 상태를 확인하세요.");
            }

            long value;

            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                throw new FormatException("속성 값은 64비트 정수로 입력하세요.");
            }

            string type = CameraServerJson.Text(metadata, "type");

            if (type == "bool")
            {
                if (value != 0 && value != 1)
                {
                    throw new FormatException("논리 값은 0 또는 1이어야 합니다.");
                }

                return value;
            }

            if (type == "menu" || type == "intmenu")
            {
                var menu = CameraServerJson.Get(metadata, "menu") as object[];

                if (menu == null || !menu.Any(item => Integral(CameraServerJson.Get(CameraServerJson.Object(item), "value")) == value))
                {
                    throw new FormatException("서버 메뉴에 있는 실제 value만 입력할 수 있습니다.");
                }

                return value;
            }

            if (type != "int" && type != "int64" && type != "integer" && type != "integer64")
            {
                throw new FormatException("이 속성 유형은 읽기 전용으로 표시합니다.");
            }

            long min = Integral(CameraServerJson.Get(metadata, "min"));
            long max = Integral(CameraServerJson.Get(metadata, "max"));
            long step = Integral(CameraServerJson.Get(metadata, "step"));

            if (min > max || step <= 0 || value < min || value > max || ((decimal)value - min) % step != 0)
            {
                throw new FormatException("서버가 제공한 min·max·step 조건에 맞지 않습니다.");
            }

            return value;
        }

        /// <summary>안정 카메라 경로나 videoN만 허용하고 상위 폴더 이동을 거부한다.</summary>
        public static void Device(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Contains("..") ||
                !Regex.IsMatch(value, @"^/dev/(video[0-9]+|v4l/by-(id|path)/[A-Za-z0-9_:.,+@=-]+)$"))
            {
                throw new FormatException("카메라 장치 경로를 확인하세요.");
            }
        }

        /// <summary>서버가 제공한 JSON 정수를 손실 없이 Int64로 변환한다. 실수·문자열·누락은 거부한다.</summary>
        public static long Integral(object value)
        {
            if (!(value is int) && !(value is long))
            {
                throw new FormatException("서버 정수 항목이 없거나 지원하지 않는 숫자 형식입니다.");
            }

            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        /// <summary>JSON 객체에서 지정 정수 필드의 허용 범위를 확인한다.</summary>
        private static long Integer(Dictionary<string, object> data, string key, long min, long max)
        {
            long value = Integral(CameraServerJson.Get(data, key));

            if (value < min || value > max)
            {
                throw new FormatException(key + " 값이 허용 범위를 벗어났습니다.");
            }

            return value;
        }

        /// <summary>필드가 실제 JSON 논리 값인지 확인한다.</summary>
        private static void Boolean(Dictionary<string, object> data, string key)
        {
            if (!(CameraServerJson.Get(data, key) is bool))
            {
                throw new FormatException(key + " 논리 값을 확인하세요.");
            }
        }

        /// <summary>서버 열거 문자열이 문서의 선택지 중 하나인지 확인한다.</summary>
        private static void Choice(Dictionary<string, object> data, string key, params string[] choices)
        {
            if (!choices.Contains(CameraServerJson.Text(data, key)))
            {
                throw new FormatException(key + " 선택값을 확인하세요.");
            }
        }

        /// <summary>전체 교체 요청에서 알 수 없는 필드를 임의로 삭제하지 않고 거부한다.</summary>
        private static void Keys(Dictionary<string, object> data, string allowed)
        {
            string[] names = allowed.Split(',');

            if (data.Keys.Any(key => !names.Contains(key)))
            {
                throw new FormatException("알 수 없는 설정 필드가 있어 쓰기를 보류합니다. 서버 규격을 확인하세요.");
            }
        }
    }
}
