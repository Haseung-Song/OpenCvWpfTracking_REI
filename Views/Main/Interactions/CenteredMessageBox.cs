using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using OpenCvWpfTracking.Common;

namespace OpenCvWpfTracking.Views.Main.Interactions
{
    /// <summary>Windows 기본 알림을 지정한 창의 중앙에 표시한다.</summary>
    internal static class CenteredMessageBox
    {
        private const int WhCbt = 5;
        private const int HcbtActivate = 5;
        private const uint GwOwner = 4;
        private const uint MonitorDefaultToNearest = 2;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        private delegate IntPtr HookProc(int code, IntPtr window, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;

            /// <summary>Windows 좌표 사각형을 위치 계산에 사용하는 사각형으로 변환한다.</summary>
            internal Int32Rect ToRectangle() => new Int32Rect(Left, Top, Right - Left, Bottom - Top);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size;
            internal NativeRect Bounds;
            internal NativeRect WorkArea;
            internal uint Flags;
        }

        /// <summary>알림을 표시하는 UI 스레드에만 훅을 걸어 위치를 한 번 조정하고 선택 결과를 반환한다.</summary>
        internal static MessageBoxResult Show(Window owner, string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
        {
            IntPtr ownerHandle = new WindowInteropHelper(owner).Handle;

            if (ownerHandle == IntPtr.Zero)
            {
                return MessageBox.Show(message, title, buttons, icon);
            }

            bool positionAttempted = false;
            Exception positionError = null;

            // 같은 UI 스레드에서도 다른 창은 건드리지 않도록 소유자와 대화상자 클래스를 확인한다.
            HookProc callback = (code, window, data) =>
            {
                try
                {
                    if (code == HcbtActivate && !positionAttempted && GetWindow(window, GwOwner) == ownerHandle)
                    {
                        var className = new StringBuilder(32);

                        if (GetClassName(window, className, className.Capacity) > 0 && className.ToString() == "#32770")
                        {
                            positionAttempted = true;
                            CenterDialog(ownerHandle, window);
                        }
                    }
                }
                catch (Exception error)
                {
                    positionError = error;
                }

                return CallNextHookEx(IntPtr.Zero, code, window, data);
            };

            IntPtr hook = SetWindowsHookEx(WhCbt, callback, IntPtr.Zero, GetCurrentThreadId());

            if (hook == IntPtr.Zero)
            {
                ConfigurationOperationLog.Failure("알림 중앙 배치 초기화", new Win32Exception());
                return MessageBox.Show(owner, message, title, buttons, icon);
            }

            try
            {
                return MessageBox.Show(owner, message, title, buttons, icon);
            }
            finally
            {
                bool unhooked = UnhookWindowsHookEx(hook);
                int unhookError = unhooked ? 0 : Marshal.GetLastWin32Error();
                GC.KeepAlive(callback);

                if (!unhooked)
                {
                    ConfigurationOperationLog.Failure("알림 중앙 배치 후 정리", new Win32Exception(unhookError));
                }

                if (positionError != null)
                {
                    ConfigurationOperationLog.Failure("알림 중앙 배치", positionError);
                }
            }
        }

        /// <summary>알림과 소유 창의 화면 좌표로 표시 위치를 계산하여 크기와 활성 상태를 유지한 채 이동한다.</summary>
        private static void CenterDialog(IntPtr owner, IntPtr dialog)
        {
            IntPtr monitor = MonitorFromWindow(owner, MonitorDefaultToNearest);
            var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };

            if (!GetWindowRect(owner, out NativeRect ownerRect) ||
                !GetWindowRect(dialog, out NativeRect dialogRect) ||
                monitor == IntPtr.Zero ||
                !GetMonitorInfo(monitor, ref monitorInfo))
            {
                throw new Win32Exception();
            }

            (int x, int y) = CalculatePosition(ownerRect.ToRectangle(), dialogRect.ToRectangle(), monitorInfo.WorkArea.ToRectangle());

            if (!SetWindowPos(dialog, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate))
            {
                throw new Win32Exception();
            }
        }

        /// <summary>소유 창 중심을 기준으로 알림의 좌상단을 계산하고 모니터 작업영역에 맞춘다.</summary>
        internal static (int X, int Y) CalculatePosition(Int32Rect owner, Int32Rect dialog, Int32Rect workArea)
        {
            int left = owner.X + (owner.Width - dialog.Width) / 2;
            int top = owner.Y + (owner.Height - dialog.Height) / 2;

            return (
                Math.Max(workArea.X, Math.Min(left, workArea.X + workArea.Width - dialog.Width)),
                Math.Max(workArea.Y, Math.Min(top, workArea.Y + workArea.Height - dialog.Height)));
        }

        /// <summary>현재 Windows UI 스레드의 식별자를 반환한다.</summary>
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        /// <summary>지정한 스레드에 창 활성화 알림을 받는 훅을 등록한다.</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int type, HookProc callback, IntPtr module, uint threadId);

        /// <summary>등록한 훅을 해제한다.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        /// <summary>창 이벤트를 다음 Windows 훅으로 전달한다.</summary>
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr window, IntPtr data);

        /// <summary>지정한 창의 소유 창 핸들을 조회한다.</summary>
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint relation);

        /// <summary>창 핸들에 대응하는 Windows 클래스 이름을 버퍼에 읽는다.</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

        /// <summary>창 외곽의 화면 좌표를 읽는다.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

        /// <summary>소유 창이 위치한 모니터의 핸들을 조회한다.</summary>
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        /// <summary>모니터의 전체 영역과 작업영역을 화면 좌표로 읽는다.</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        /// <summary>지정한 옵션에 따라 Windows 창을 이동한다.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
