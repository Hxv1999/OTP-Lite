using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace OtpTool
{
    /// <summary>
    /// 轻量剪贴板写入：直接走 Win32，不用 WPF Clipboard.SetText。
    /// 后者走 OLE，剪贴板被别的程序占用时会卡住约 1 秒再抛异常，点一下卡片界面就冻住。
    /// </summary>
    internal static class ClipUtil
    {
        private const uint CF_UNICODETEXT = 13;
        private const uint GMEM_MOVEABLE = 0x0002;
        private const uint GMEM_ZEROINIT = 0x0040;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();
        [DllImport("user32.dll")]
        private static extern bool EmptyClipboard();
        [DllImport("user32.dll")]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr hMem);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        public static bool SetText(string text)
        {
            if (text == null) text = "";
            // 剪贴板被占用时短暂重试，最多约 75ms，不会卡界面
            for (int i = 0; i < 5; i++)
            {
                if (!OpenClipboard(IntPtr.Zero)) { Thread.Sleep(15); continue; }
                try
                {
                    EmptyClipboard();
                    UIntPtr bytes = (UIntPtr)((uint)((text.Length + 1) * 2));
                    IntPtr h = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, bytes);
                    if (h == IntPtr.Zero) return false;
                    IntPtr p = GlobalLock(h);
                    if (p == IntPtr.Zero) { GlobalFree(h); return false; }
                    Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
                    GlobalUnlock(h);
                    if (SetClipboardData(CF_UNICODETEXT, h) == IntPtr.Zero)
                    {
                        GlobalFree(h);
                        return false;
                    }
                    // 成功时内存所有权归系统，不能再 Free
                    return true;
                }
                finally
                {
                    CloseClipboard();
                }
            }
            return false;
        }
    }
}
