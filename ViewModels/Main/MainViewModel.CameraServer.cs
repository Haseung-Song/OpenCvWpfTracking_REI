using System;
using System.Linq;
using System.Threading.Tasks;

namespace OpenCvWpfTracking.ViewModels.Main
{
    public partial class MainViewModel
    {
        /// <summary>현재 운용 세션의 정리·주소 반영을 연결한 카메라 서버 설정 모델을 만든다.</summary>
        public CameraServerViewModel CreateCameraServerViewModel()
        {
            return new CameraServerViewModel(PrepareCameraServerChangeAsync, UseCameraServerRtsp, SelectedControlAgentProfile?.DeviceId);
        }

        /// <summary>추적·자동 작업·AI·영상 세션을 정리하고 네이티브 자원 종료까지 기다린다.</summary>
        public async Task PrepareCameraServerChangeAsync()
        {
            _autoTrackingFeature.Stop("카메라 서버 설정 변경");
            await _videoFeature.DisconnectAsync(true);
        }

        /// <summary>한 서버의 두 프로필을 서로 다른 센서로 지정하지 않고 Viewer·AI 주소를 함께 바꾼다.</summary>
        private void UseCameraServerRtsp(string channel, string address)
        {
            string otherAddress = channel == "EO" ? IrSourceAddress : EoSourceAddress;
            Uri target, other;

            if (!Uri.TryCreate(address, UriKind.Absolute, out target))
            {
                throw new ArgumentException("RTSP 주소 형식을 확인하세요.");
            }

            if (Uri.TryCreate(otherAddress, UriKind.Absolute, out other) &&
                string.Equals(target.Host, other.Host, StringComparison.OrdinalIgnoreCase) && target.Port == other.Port &&
                (other.AbsolutePath == "/0" || other.AbsolutePath == "/1" || other.AbsolutePath == "/camera"))
            {
                throw new InvalidOperationException("반대 채널이 같은 카메라 서버를 사용합니다. /0·/1은 서로 다른 EO·IR 센서가 아닙니다.");
            }

            if (channel == "EO")
            {
                SelectedEoRtspSource = EoRtspSourceOptions.FirstOrDefault(x => x.IsDirectInput);
                SelectedAiEoRtspSource = EoRtspSourceOptions.FirstOrDefault(x => x.IsDirectInput);
                EoSourceAddress = address;
                AiRtsp0Address = address;
            }
            else
            {
                SelectedIrRtspSource = IrRtspSourceOptions.FirstOrDefault(x => x.IsDirectInput);
                SelectedAiIrRtspSource = IrRtspSourceOptions.FirstOrDefault(x => x.IsDirectInput);
                IrSourceAddress = address;
                AiRtsp1Address = address;
            }

            _features.RtspSettingsFeature.SaveRtspCommunicationSettings();
        }
    }
}
