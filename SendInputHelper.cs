using System;
using System.Runtime.InteropServices;

namespace CSharpAppLauncher
{
    /// <summary>
    /// Helper untuk mengganti mouse_event (deprecated) dengan SendInput.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    public static class SendInputHelper
    {
        private const uint INPUT_MOUSE = 0;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        /// <summary>
        /// Kirim mouse click kiri di koordinat (x, y) menggunakan SendInput.
        /// </summary>
        public static void Click(int x, int y)
        {
            SetCursorPos(x, y);
            INPUT[] inputs = new INPUT[2];

            inputs[0] = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dx = 0, dy = 0, mouseData = 0,
                    dwFlags = MOUSEEVENTF_LEFTDOWN,
                    time = 0, dwExtraInfo = IntPtr.Zero
                }
            };

            inputs[1] = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dx = 0, dy = 0, mouseData = 0,
                    dwFlags = MOUSEEVENTF_LEFTUP,
                    time = 0, dwExtraInfo = IntPtr.Zero
                }
            };

            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
        }
    }
}
