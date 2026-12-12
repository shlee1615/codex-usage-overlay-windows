using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodexUsageOverlay
{
    // WinForms Visible alone does not reflect minimization or shell cloaking.
    internal static class WindowRecovery
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
            public Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")]
        private static extern int GetWindowRgnBox(IntPtr window, out Rect rect);
        [DllImport("user32.dll", EntryPoint = "IsIconic")]
        internal static extern bool Minimized(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        private static IntPtr FindOverlay(out int pid, bool requireSamePath)
        {
            pid = 0;
            IntPtr window = FindWindow(null, OverlayForm.WindowTitle);
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out pid) == 0) return IntPtr.Zero;
            try
            {
                using (var other = Process.GetProcessById(pid))
                using (var current = Process.GetCurrentProcess())
                {
                    if (other.SessionId == current.SessionId &&
                        String.Equals(other.ProcessName, current.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                        (!requireSamePath || String.Equals(other.MainModule.FileName, current.MainModule.FileName,
                            StringComparison.OrdinalIgnoreCase)))
                        return window;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            return IntPtr.Zero;
        }

        internal static void AllowActivation()
        {
            int pid;
            if (FindOverlay(out pid, true) != IntPtr.Zero) AllowSetForegroundWindow(pid);
        }

        internal static void Raise(IntPtr window)
        {
            const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 16, SWP_SHOWWINDOW = 64;
            SetWindowPos(window, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0,
                SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        internal static bool IsRestored(IntPtr window, Rectangle area)
        {
            Rect rect;
            return IsWindowVisible(window) && !Minimized(window) && !IsCloaked(window) &&
                IsTopmost(window) && GetWindowRect(window, out rect) && area.Contains(rect.Bounds) &&
                RegionFits(window, rect.Bounds.Size);
        }

        internal static bool IsCloaked(IntPtr window)
        {
            int flags;
            const int DWMWA_CLOAKED = 14;
            return DwmGetWindowAttribute(window, DWMWA_CLOAKED, out flags, sizeof(int)) == 0 && flags != 0;
        }

        private static bool IsTopmost(IntPtr window)
        {
            const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 8;
            return (GetWindowLong(window, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        }

        // No region means a normal, unclipped rectangle. NULLREGION, on the
        // other hand, clips *every* pixel even though IsWindowVisible is true.
        internal static bool RegionFits(IntPtr window, Size size)
        {
            if (size.Width <= 0 || size.Height <= 0) return false;
            Rect box;
            int kind = GetWindowRgnBox(window, out box);
            return kind == 0 || (kind != 1 && box.Bounds == new Rectangle(Point.Empty, size));
        }

        // Only window state. No account details, CLI output or other window titles.
        internal static string Diagnostics()
        {
            int pid;
            IntPtr window = FindOverlay(out pid, false);
            Rect rect, region;
            if (window == IntPtr.Zero || !GetWindowRect(window, out rect)) return "Overlay window not found";
            Rectangle bounds = rect.Bounds;
            Point center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            bool exposed = GetAncestor(WindowFromPoint(center), 2 /* GA_ROOT */) == window;
            int kind = GetWindowRgnBox(window, out region);
            return String.Format("PID={0} Visible={1} Minimized={2} Cloaked={3} Topmost={4} CenterExposed={5} Bounds={6} Region={7} Primary={8} RegionType={9}",
                pid, IsWindowVisible(window), Minimized(window), IsCloaked(window), IsTopmost(window), exposed,
                bounds, kind == 0 ? "default" : region.Bounds.ToString(), Screen.PrimaryScreen.WorkingArea, kind);
        }
    }
}
