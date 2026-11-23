using System;
using System.Linq;

namespace OpenCvWpfTracking.Common
{
    /// <summary>설정 안내의 제목·설명·질문을 빈 줄과 들여쓰기로 구분한다.</summary>
    internal static class ConfigurationNoticeText
    {
        /// <summary>설명의 명시적 줄바꿈을 유지하며 문단 간격과 들여쓰기를 적용한다.</summary>
        internal static string Build(string introduction, string details, string question = null)
        {
            string body = string.Join(Environment.NewLine,
                (details ?? string.Empty).Replace("\r\n", "\n").Split('\n').Select(line => "    " + line));

            return introduction + Environment.NewLine + Environment.NewLine + body +
                (string.IsNullOrWhiteSpace(question) ? string.Empty : Environment.NewLine + Environment.NewLine + question);
        }
    }
}
