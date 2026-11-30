namespace OpenCvWpfTracking.Services.Communication
{
    internal static class WebAgentFovSyncProtocol
    {
        internal const byte QueryCommand = 0xD1;

        internal const byte SetModeCommand = 0xD3;

        internal const byte PreserveSelectedMask = 0xFF;

        internal const byte SettingsFunction = 0x38;

        internal const int SettingsPayloadLength = 65;

        internal const byte CameraSettingsFunction = 0x39;

        internal const int CameraSettingsPayloadLength = 36;

        /// <summary>조회 또는 모드 저장 응답에서 결과, 동기화 모드, 사용 가능 및 선택 채널을 읽는다.</summary>
        internal static bool TryReadSettings(byte[] payload, byte requestCommand, out byte result,
            out bool enabled, out byte availableMask, out byte selectedMask)
        {
            result = 0;
            enabled = false;
            availableMask = 0;
            selectedMask = 0;

            if (payload == null || payload.Length != SettingsPayloadLength || payload[0] != 0x01 || payload[1] != requestCommand)
            {
                return false;
            }

            result = payload[2];
            if (result != 0)
            {
                return result == 0x01 || result == 0x02 || result == 0x04;
            }

            availableMask = payload[3];
            byte enabledValue = payload[4];
            selectedMask = payload[5];
            enabled = enabledValue == 1;

            return (availableMask & ~0x07) == 0 &&
                   (selectedMask & ~availableMask) == 0 &&
                   enabledValue <= 1 &&
                   (availableMask != 0 || !enabled);
        }
    }
}
