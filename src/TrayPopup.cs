using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace BubbleBar
{
    /// <summary>
    /// Opens Windows' own "hidden icons" popup above the bubble bar.
    /// The popup only fills with icons when the taskbar's own arrow is pressed, and that arrow only exists
    /// while the taskbar is on screen. So the taskbar is woken fully see-through, its arrow is pressed,
    /// the popup is moved next to our arrow, and the taskbar is hidden again. It takes under a second.
    /// </summary>
    static class TrayPopup
    {
        /// <summary>While true, the bar must not re-hide the Windows taskbar.</summary>
        public static volatile bool Busy;

        static IntPtr Popup { get { return Native.FindWindow("TopLevelWindowForOverflowXamlIsland", null); } }
        public static bool IsOpen { get { var h = Popup; return h != IntPtr.Zero && Native.IsWindowVisible(h) && !Cloaked(h); } }

        /// <summary>A popup Windows is still building already counts as visible, but is kept off the screen ("cloaked").</summary>
        static bool Cloaked(IntPtr h) { int c; return Native.DwmGetWindowAttribute(h, 14, out c, 4) == 0 && c != 0; }
        static int turn;     // a newer popup ends the watch over an older one

        /// <summary>Position is in screen pixels: the popup is centered on x and sits just above y. The app gets the keyboard back afterwards.</summary>
        public static async Task Open(int x, int y, int screenWidth, bool hideTaskbarAfter, IntPtr app)
        {
            if (Busy) return;
            Busy = true;
            if (app != IntPtr.Zero && app != Popup && app != Native.FindWindow("Shell_TrayWnd", null)) back = app;
            try { await Task.Run(() => OpenNow(x, y, screenWidth, hideTaskbarAfter)); }
            finally { Busy = false; }
            int mine = ++turn;
            var _ = Task.Run(() => Watch(mine, x, y, screenWidth));
        }

        /// <summary>
        /// Keeps the popup in place, and closes it when the user clicks somewhere else. Windows does that itself,
        /// but only if the popup had the focus, and it doesn't always get it. Without this it could stay open for good.
        /// </summary>
        static void Watch(int mine, int x, int y, int screenWidth)
        {
            Native.MousePressed();                       // forget the click that opened it
            while (mine == turn && IsOpen)
            {
                Place(x, y, screenWidth);
                if (Native.MousePressed() && ClickedElsewhere())
                {
                    Thread.Sleep(300);                   // the usual way first
                    if (mine == turn && IsOpen) { Close(); return; }
                }
                Thread.Sleep(60);
            }
            if (mine == turn) GiveBack();
        }

        /// <summary>False for the popup itself, for the menus its icons open, and for the Windows taskbar, which looks after its own popup.</summary>
        static bool ClickedElsewhere()
        {
            Native.SCREENPOINT p;
            if (!Native.GetCursorPos(out p)) return false;
            var h = Native.GetAncestor(Native.WindowFromPoint(p), 2);
            if (h == IntPtr.Zero || h == Popup) return false;
            var name = new System.Text.StringBuilder(64);
            Native.GetClassName(h, name, name.Capacity);
            var cls = name.ToString();
            if (cls == "Progman" || cls == "WorkerW" || h == Bar) return true;
            if (cls == "#32768" || cls == "Shell_TrayWnd") return false;
            return (Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64() & 0x80) == 0;      // 0x80: a tool window, such as an icon's own menu
        }

        /// <summary>The bubble bar's own window.</summary>
        public static IntPtr Bar;
        static IntPtr back;          // the app the user was in
        static readonly object closing = new object();

        /// <summary>Closes the popup. Esc only works while it has the focus, so it gets that first.</summary>
        public static void Close()
        {
            lock (closing)
            {
                var before = Native.GetForegroundWindow();
                for (int i = 0; i < 3 && IsOpen; i++)
                {
                    var popup = Popup;
                    Native.Focus(popup);
                    if (WaitFor(() => Native.GetForegroundWindow() == popup, 300)) Native.Escape();
                    WaitFor(() => !IsOpen, 400);
                }
                bool own = before == IntPtr.Zero || before == Bar || !Native.IsWindowVisible(before) || before == Popup;
                if (!own) Native.Focus(before); else GiveBack();
            }
        }

        /// <summary>When the popup closes, Windows leaves the keyboard on its hidden taskbar. The app the user was in gets it back.</summary>
        static void GiveBack()
        {
            var app = back;
            var now = Native.GetForegroundWindow();
            bool lost = now == IntPtr.Zero || now == Bar || now == Native.FindWindow("Shell_TrayWnd", null) && !Native.IsWindowVisible(now) || now == Popup && !IsOpen;
            if (lost && app != IntPtr.Zero && Native.IsWindowVisible(app) && !Native.IsIconic(app)) Native.Focus(app);
        }

        /// <summary>Puts the popup above our arrow. Windows can move it back to its own corner, or resize it as icons arrive. True when it was already right.</summary>
        static bool Place(int x, int y, int screenWidth)
        {
            var popup = Popup;
            Native.RECT r;
            if (popup == IntPtr.Zero || !Native.GetWindowRect(popup, out r)) return false;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            int left = Math.Max(8, Math.Min(screenWidth - w - 8, x - w / 2));
            if (r.Left == left && r.Top == y - h) return true;
            Native.SetWindowPos(popup, Native.HWND_TOPMOST, left, y - h, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            return false;
        }

        static void OpenNow(int x, int y, int screenWidth, bool hideAfter)
        {
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return;
            var style = Native.GetWindowLongPtr(tray, Native.GWL_EXSTYLE);
            try
            {
                if (hideAfter)
                {
                    Native.SetWindowLongPtr(tray, Native.GWL_EXSTYLE, new IntPtr(style.ToInt64() | Native.WS_EX_LAYERED));
                    Native.SetLayeredWindowAttributes(tray, 0, 0, 2);
                    Native.ShowWindow(tray, Native.SW_SHOWNA);
                    Native.WinKey('B');   // "go to the notification area": slides an auto-hidden taskbar into place
                }
                var arrow = FindArrow(tray);
                if (arrow == null) return;
                object press;
                if (!arrow.TryGetCurrentPattern(InvokePattern.Pattern, out press)) return;
                if (!IsOpen) ((InvokePattern)press).Invoke();     // pressing it while open would close it

                // Right after sign-in Windows builds the popup from scratch, which can take a few seconds.
                if (!WaitFor(() => { Place(x, y, screenWidth); return IsOpen; }, 5000)) return;
                var still = Stopwatch.StartNew();                 // wait until it has stayed in place for a moment
                WaitFor(() => { if (!Place(x, y, screenWidth)) still.Restart(); return !IsOpen || still.ElapsedMilliseconds > 150; }, 1500);
                var shown = Popup;
                if (IsOpen && Native.GetForegroundWindow() != shown) { Native.Focus(shown); WaitFor(() => Native.GetForegroundWindow() == shown, 300); }
            }
            catch (ElementNotAvailableException) { }   // Explorer redrew the taskbar midway; the next click works
            finally
            {
                if (hideAfter)
                {
                    Native.ShowWindow(tray, Native.SW_HIDE);
                    Native.SetLayeredWindowAttributes(tray, 0, 255, 2);
                    Native.SetWindowLongPtr(tray, Native.GWL_EXSTYLE, style);
                }
            }
        }

        /// <summary>The arrow is the first plain button in the tray. Its name depends on the Windows language, so it isn't used.</summary>
        static AutomationElement FindArrow(IntPtr tray)
        {
            AutomationElement found = null;
            var isButton = new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.NormalButton");
            WaitFor(() =>
            {
                found = AutomationElement.FromHandle(tray).FindAll(TreeScope.Descendants, isButton).Cast<AutomationElement>()
                    .FirstOrDefault(e => e.Current.AutomationId != "NotifyItemIcon");
                return found != null;
            }, 2000);
            return found;
        }

        static bool WaitFor(Func<bool> done, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (!done()) { if (sw.ElapsedMilliseconds > ms) return false; Thread.Sleep(10); }
            return true;
        }
    }
}
