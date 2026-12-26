using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BubbleBar
{
    class AppWindow
    {
        public IntPtr Hwnd;
        public string Title, Exe, PackageId, WindowId;
        /// <summary>Windows of the same app share a key, so they share one dock icon.</summary>
        public string Key { get { return (PackageId ?? Exe ?? WindowId ?? "").ToLowerInvariant(); } }
    }

    /// <summary>Finds the windows a taskbar should show.</summary>
    static class WindowList
    {
        static readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;
        static readonly Dictionary<IntPtr, AppWindow> cache = new Dictionary<IntPtr, AppWindow>();
        static DateTime cacheReset = DateTime.UtcNow;

        public static string ClassOf(IntPtr h) { var s = new StringBuilder(256); Native.GetClassName(h, s, 256); return s.ToString(); }
        public static bool IsOwn(IntPtr h) { uint pid; Native.GetWindowThreadProcessId(h, out pid); return pid == ownPid; }

        /// <summary>Taskbar-worthy windows, most recently used first.</summary>
        public static List<AppWindow> Get()
        {
            if ((DateTime.UtcNow - cacheReset).TotalSeconds > 15) { cache.Clear(); cacheReset = DateTime.UtcNow; }
            var list = new List<AppWindow>();
            Native.EnumWindows((h, l) =>
            {
                if (!IsTaskWindow(h)) return true;
                var title = new StringBuilder(256);
                Native.GetWindowText(h, title, 256);
                if (title.Length == 0) return true;
                AppWindow w;
                if (!cache.TryGetValue(h, out w)) cache[h] = w = Identify(h);
                w.Title = title.ToString();
                if (w.Key != "") list.Add(w);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static bool IsTaskWindow(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) return false;
            long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
            bool forced = (ex & Native.WS_EX_APPWINDOW) != 0;
            if (!forced && ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0 || Native.GetWindow(h, 4) != IntPtr.Zero)) return false;
            int cloaked;
            if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return false;
            if (IsOwn(h)) return false;
            var cls = ClassOf(h);
            return cls != "Progman" && cls != "WorkerW" && cls != "Shell_TrayWnd";
        }

        static AppWindow Identify(IntPtr h)
        {
            var w = new AppWindow { Hwnd = h, WindowId = Native.GetWindowAppId(h) };
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            w.Exe = ExeOf(pid, out w.PackageId);
            // Store apps are drawn inside a shared host process; the real identity is on the window.
            if (w.Exe != null && w.Exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) { w.PackageId = w.WindowId; }
            return w;
        }

        public static string ExeOf(uint pid, out string packageId)
        {
            packageId = null;
            var p = Native.OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return null;
            try
            {
                int len = 512;
                var id = new StringBuilder(len);
                if (Native.GetApplicationUserModelId(p, ref len, id) == 0) packageId = id.ToString();
                len = 1024;
                var path = new StringBuilder(len);
                return Native.QueryFullProcessImageName(p, 0, path, ref len) ? path.ToString() : null;
            }
            finally { Native.CloseHandle(p); }
        }

        public static void Activate(IntPtr h)
        {
            if (Native.IsIconic(h)) Native.ShowWindowAsync(h, Native.SW_RESTORE);
            Native.SetForegroundWindow(h);
        }

        static readonly HashSet<string> shellHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "explorer.exe", "SearchHost.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "ShellHost.exe", "LockApp.exe", "TextInputHost.exe" };

        /// <summary>True for games and fullscreen video, where the bar should get out of the way.</summary>
        public static bool IsFullscreen(IntPtr h, int screenW, int screenH)
        {
            Native.RECT r;
            if (h == IntPtr.Zero || !Native.GetWindowRect(h, out r)) return false;
            if (r.Left > 0 || r.Top > 0 || r.Right < screenW || r.Bottom < screenH) return false;
            uint pid; string pkg;
            Native.GetWindowThreadProcessId(h, out pid);
            var exe = ExeOf(pid, out pkg);
            return exe == null || !shellHosts.Contains(Path.GetFileName(exe));
        }
    }

    static class Icons
    {
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Icon for a program path or a Start menu app id; null if neither works.</summary>
        public static ImageSource Get(string exe, string appId)
        {
            return (File.Exists(exe ?? "") ? Load(exe) : null)
                ?? (string.IsNullOrEmpty(appId) ? null : Load(@"shell:AppsFolder\" + appId));
        }

        static ImageSource Load(string path)
        {
            ImageSource img;
            if (cache.TryGetValue(path, out img)) return img;
            var iid = typeof(Native.IShellItemImageFactory).GUID;
            Native.IShellItemImageFactory f;
            if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f) != 0 || f == null) return null;
            IntPtr hbm;
            // 4 = icon only, never a thumbnail
            if (f.GetImage(new Native.SIZE { cx = 64, cy = 64 }, 4, out hbm) != 0) return null;
            try { return cache[path] = Convert(hbm); }
            finally { Native.DeleteObject(hbm); }
        }

        static BitmapSource Convert(IntPtr hbm)
        {
            Native.BITMAP b;
            Native.GetObject(hbm, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.BITMAP)), out b);
            var bi = new Native.BITMAPINFOHEADER { size = 40, width = b.width, height = -b.height, planes = 1, bpp = 32 };
            var px = new byte[b.width * b.height * 4];
            var dc = Native.GetDC(IntPtr.Zero);
            Native.GetDIBits(dc, hbm, 0, (uint)b.height, px, ref bi, 0);
            Native.ReleaseDC(IntPtr.Zero, dc);
            var img = BitmapSource.Create(b.width, b.height, 96, 96, PixelFormats.Pbgra32, null, px, b.width * 4);
            img.Freeze();
            return img;
        }
    }
}
