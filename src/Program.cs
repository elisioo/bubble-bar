using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace BubbleBar
{
    /// <summary>Hides and restores the real Windows taskbar.</summary>
    static class WindowsTaskbar
    {
        static IEnumerable<IntPtr> Bars()
        {
            var main = Native.FindWindow("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) yield return main;
            var h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return h;
        }

        static Native.APPBARDATA Data()
        {
            return new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = Native.FindWindow("Shell_TrayWnd", null) };
        }

        public static int GetState() { var d = Data(); return Native.SHAppBarMessage(Native.ABM_GETSTATE, ref d).ToInt32(); }
        static void SetState(int s) { var d = Data(); d.lParam = new IntPtr(s); Native.SHAppBarMessage(Native.ABM_SETSTATE, ref d); }

        public static void Hide()
        {
            // Auto-hide first: that is what releases the strip of screen the taskbar reserves.
            if ((GetState() & Native.ABS_AUTOHIDE) == 0) SetState(GetState() | Native.ABS_AUTOHIDE);
            foreach (var h in Bars()) if (Native.IsWindowVisible(h)) Native.ShowWindow(h, Native.SW_HIDE);
        }

        /// <summary>At sign-in the bar can be faster than Windows. Waits until the desktop and its taskbar exist.</summary>
        public static void WaitUntilReady()
        {
            for (int i = 0; i < 1200 && (Native.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero || Native.GetShellWindow() == IntPtr.Zero); i++) Thread.Sleep(50);
        }

        // Remembers the user's own auto-hide choice on disk. If the PC loses power while the bar is running,
        // the next start still knows it, instead of mistaking the bar's auto-hide for the user's.
        static readonly string stateFile = System.IO.Path.Combine(Config.Folder, "original-taskbar-state.txt");
        public static int RememberOriginal()
        {
            int s;
            if (System.IO.File.Exists(stateFile) && int.TryParse(System.IO.File.ReadAllText(stateFile), out s)) return s;
            s = GetState();
            System.IO.File.WriteAllText(stateFile, s.ToString());
            return s;
        }
        public static void ForgetOriginal() { try { System.IO.File.Delete(stateFile); } catch (System.IO.IOException) { } }

        public static void Restore(int originalState)
        {
            foreach (var h in Bars()) Native.ShowWindow(h, Native.SW_SHOWNA);
            if (GetState() != originalState) SetState(originalState);
        }
    }

    static class Program
    {
        const string QuitEvent = "BubbleBar.Quit";

        [STAThread]
        static int Main(string[] a)
        {
            if (a.Length == 3 && a[0] == "--guard") return Guard(int.Parse(a[1]), int.Parse(a[2]));
            if (a.Length == 1 && a[0] == "--quit") return Quit();

            bool first;
            using (new Mutex(true, "BubbleBar.Instance", out first))
            {
                if (!first) return 0;
                RunBar();
            }
            return 0;
        }

        /// <summary>
        /// Second, tiny copy of this program. It waits for the bar to end for any reason
        /// (quit, crash, Task Manager) and then puts the Windows taskbar back.
        /// </summary>
        static int Guard(int pid, int originalState)
        {
            try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(); }
            catch (ArgumentException) { } // already gone
            WindowsTaskbar.Restore(originalState);
            WindowsTaskbar.ForgetOriginal();
            return 0;
        }

        static int Quit()
        {
            EventWaitHandle e;
            if (!EventWaitHandle.TryOpenExisting(QuitEvent, out e)) return 0;
            using (e) e.Set();
            for (int i = 0; i < 50; i++)
            {
                Thread.Sleep(100);
                Mutex m;
                if (!Mutex.TryOpenExisting("BubbleBar.Instance", out m)) return 0;
                m.Dispose();
            }
            return 1;
        }

        // Kept apart from Main so the guard process never loads the UI libraries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void RunBar()
        {
            var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
            WindowsTaskbar.WaitUntilReady();
            int original = WindowsTaskbar.RememberOriginal();
            Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                "--guard " + Process.GetCurrentProcess().Id + " " + original) { UseShellExecute = false, CreateNoWindow = true });
            // Hidden before the bar is drawn, so the Windows taskbar is not seen first.
            var cfg = Config.Load();
            if (cfg == null || cfg.hideWindowsTaskbar) WindowsTaskbar.Hide();

            var bar = new Bar(original);
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEvent))
            {
                ThreadPool.RegisterWaitForSingleObject(quit, (s, t) => app.Dispatcher.BeginInvoke(new Action(bar.Close)), null, -1, true);
                // Signing out or shutting down must not leave auto-hide switched on.
                app.SessionEnding += (s, e) => bar.RestoreTaskbar();
                app.Run(bar);
            }
        }
    }
}
