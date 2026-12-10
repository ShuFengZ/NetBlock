using System;
using System.Runtime.InteropServices;

namespace NetBlock.Services
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint message, uint action, IntPtr pChangeFilterStruct);

        /// <summary>
        /// 提权进程的 UIPI 会阻断来自资源管理器的拖拽消息，这里尽力放行。
        /// 对 WPF OLE 拖放不保证生效，因此拖拽只是增强，主路径是浏览对话框/手动输入。
        /// </summary>
        public static void AllowDragDrop(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            const uint WM_DROPFILES = 0x0233;
            const uint WM_COPYDATA = 0x004A;
            const uint WM_COPYGLOBALDATA = 0x0049;
            const uint MSGFLT_ALLOW = 1;
            ChangeWindowMessageFilterEx(hwnd, WM_DROPFILES, MSGFLT_ALLOW, IntPtr.Zero);
            ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
            ChangeWindowMessageFilterEx(hwnd, WM_COPYGLOBALDATA, MSGFLT_ALLOW, IntPtr.Zero);
        }
    }
}
