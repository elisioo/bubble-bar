using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BubbleBar
{
    /// <summary>Start button plus pinned and running apps.</summary>
    class Dock
    {
        class Item
        {
            public string Id;
            public PinnedApp Pin;                 // null when the app is only running
            public List<AppWindow> Windows = new List<AppWindow>();
            public Border Root;
            public Rectangle Dot;
            public Grid Missing;                  // holds the stand-in while the real icon is not available
            public int Tries;
            public int DotState = -1;             // last drawn state, so an unchanged dot is never re-animated
            public string Name { get { return Pin != null ? Pin.name : Bar.AppName(Windows[0]); } }
        }

        public readonly Grid Root;
        readonly Theme t; readonly Config cfg; readonly Bar bar;
        readonly StackPanel apps = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Dictionary<string, Item> items = new Dictionary<string, Item>();
        readonly List<string> runningOrder = new List<string>();
        IntPtr active;
        bool filled;
        Border start;

        readonly bool fadeIn;

        public Dock(Theme theme, Config config, Bar owner, bool fade)
        {
            fadeIn = fade;
            t = theme; cfg = config; bar = owner;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(StartButton());
            row.Children.Add(apps);
            Root = t.Pill(46, new Thickness(cfg.design == "classic" ? 9 : 5, 0, cfg.design == "classic" ? 9 : 5, 0), row);
        }

        /// <summary>The start button and every app, for designs that draw their own background.</summary>
        public IEnumerable<Blob> Blobs()
        {
            yield return new Blob { El = start, Round = true };
            foreach (var it in items.Values)
                if (it.Root != null) yield return new Blob { El = it.Root, Round = true, Open = it.Windows.Count > 0, Active = it.Windows.Any(w => w.Hwnd == active) };
        }

        Border StartButton()
        {
            var g = new Grid { Width = 18, Height = 18 };
            for (int i = 0; i < 4; i++)
                g.Children.Add(new Rectangle
                {
                    Width = 7.5, Height = 7.5, RadiusX = 2.6, RadiusY = 2.6, Fill = i == 3 ? t.Warm : t.Accent,
                    HorizontalAlignment = i % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    VerticalAlignment = i < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom
                });
            var b = start = Cell(g);
            b.ToolTip = "Start";
            b.MouseLeftButtonUp += (s, e) => Native.WinKey();
            return b;
        }

        /// <summary>A dock slot whose content grows and lifts on hover.</summary>
        Border Cell(FrameworkElement content)
        {
            var scale = new ScaleTransform(1, 1);
            var lift = new TranslateTransform();
            content.RenderTransformOrigin = new Point(0.5, 0.5);
            content.RenderTransform = new TransformGroup { Children = { scale, lift } };
            content.HorizontalAlignment = HorizontalAlignment.Center;
            content.VerticalAlignment = VerticalAlignment.Center;
            var g = new Grid { Background = Brushes.Transparent };
            g.Children.Add(content);
            var b = new Border { Width = cfg.iconSize + (cfg.design == "droplets" ? 20 : 16), Height = 44, Child = g, Background = Brushes.Transparent };
            Action<double, double> go = (sc, y) =>
            {
                Theme.To(scale, ScaleTransform.ScaleXProperty, sc, 180, true);
                Theme.To(scale, ScaleTransform.ScaleYProperty, sc, 180, true);
                Theme.To(lift, TranslateTransform.YProperty, y, 180, true);
            };
            b.MouseEnter += (s, e) => go(1.22, -4);
            b.MouseLeave += (s, e) => go(1, 0);
            b.MouseLeftButtonDown += (s, e) => go(0.9, 0);
            b.MouseLeftButtonUp += (s, e) => go(1.22, -4);
            return b;
        }

        static bool Matches(PinnedApp p, AppWindow w)
        {
            if (!string.IsNullOrEmpty(p.appId) && (Same(p.appId, w.PackageId) || Same(p.appId, w.WindowId))) return true;
            return w.PackageId == null && !string.IsNullOrEmpty(p.exe) && Same(p.exe, w.Exe);
        }
        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        public void Refresh(List<AppWindow> windows, IntPtr foreground)
        {
            active = foreground;
            var want = new List<Item>();
            foreach (var p in cfg.pinned)
            {
                var it = Reuse("pin:" + (p.appId ?? p.exe) + "|" + p.args, p);
                it.Windows = windows.Where(w => Matches(p, w)).ToList();
                if (!want.Contains(it)) want.Add(it);
            }
            var rest = windows.Where(w => !cfg.pinned.Any(p => Matches(p, w))).GroupBy(w => w.Key).ToDictionary(g => g.Key, g => g.ToList());
            runningOrder.RemoveAll(k => !rest.ContainsKey(k));
            foreach (var k in rest.Keys) if (!runningOrder.Contains(k)) runningOrder.Add(k);
            foreach (var k in runningOrder)
            {
                var it = Reuse("run:" + k, null);
                it.Windows = rest[k];
                want.Add(it);
            }

            foreach (var gone in items.Values.Except(want).ToList()) { apps.Children.Remove(gone.Root); items.Remove(gone.Id); }
            for (int i = 0; i < want.Count; i++)
            {
                var it = want[i];
                if (it.Root == null) Build(it);
                if (i < apps.Children.Count && apps.Children[i] == it.Root) { UpdateItem(it); continue; }
                apps.Children.Remove(it.Root);
                apps.Children.Insert(i, it.Root);
                UpdateItem(it);
            }
            filled = true;
        }

        Item Reuse(string id, PinnedApp p)
        {
            Item it;
            if (!items.TryGetValue(id, out it)) items[id] = it = new Item { Id = id };
            it.Pin = p;
            return it;
        }

        void Build(Item it)
        {
            var src = Source(it);
            FrameworkElement icon;
            if (src != null)
            {
                icon = new Image { Source = src, Width = cfg.iconSize, Height = cfg.iconSize };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            }
            else
            {
                var stand = new Grid { Width = cfg.iconSize, Height = cfg.iconSize };
                stand.Children.Add(t.Glyph("\uECAA", cfg.iconSize - 6, t.Muted));
                it.Missing = stand;
                icon = stand;
            }

            it.Root = Cell(icon);
            it.Dot = new Rectangle
            {
                Height = 3, Width = 4, RadiusX = 1.5, RadiusY = 1.5, Fill = t.Muted, Opacity = 0, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2)
            };
            ((Grid)it.Root.Child).Children.Add(it.Dot);
            it.Root.MouseLeftButtonUp += (s, e) => Click(it);
            it.Root.MouseUp += (s, e) => { if (e.ChangedButton == MouseButton.Middle) Launch(it); };
            it.Root.MouseRightButtonUp += (s, e) => { e.Handled = true; bar.OpenMenu(Menu(it), it.Root); };
            if (!fadeIn && !filled) return;   // no blinking while settings are being adjusted
            it.Root.Opacity = 0;
            Theme.To(it.Root, UIElement.OpacityProperty, 1, 260);
        }

        /// <summary>Right after sign-in Windows may not hand out every icon yet, so a missing one is asked for again.</summary>
        void RetryIcon(Item it)
        {
            if (it.Missing == null || ++it.Tries > 100) return;
            var src = Source(it);
            if (src == null) return;
            var img = new Image { Source = src, Width = cfg.iconSize, Height = cfg.iconSize };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            it.Missing.Children.Clear();
            it.Missing.Children.Add(img);
            it.Missing = null;
        }

        static ImageSource Source(Item it)
        {
            var exe = it.Pin != null ? it.Pin.exe : it.Windows[0].PackageId == null ? it.Windows[0].Exe : null;
            return Icons.Get(exe, it.Pin != null ? it.Pin.appId : it.Windows[0].PackageId);
        }

        void UpdateItem(Item it)
        {
            RetryIcon(it);
            bool isActive = it.Windows.Any(w => w.Hwnd == active);
            int state = isActive ? 3 : Math.Min(2, it.Windows.Count);
            if (state != it.DotState)
            {
                it.DotState = state;
                Theme.To(it.Dot, UIElement.OpacityProperty, state > 0 ? 1 : 0);
                Theme.To(it.Dot, FrameworkElement.WidthProperty, state == 3 ? 15 : state == 2 ? 8 : 4);
                it.Dot.Fill = isActive ? t.Accent : t.Muted;
            }
            it.Root.ToolTip = it.Windows.Count == 0 ? it.Name
                : it.Windows.Count == 1 ? Short(it.Windows[0].Title) : it.Name + "  (" + it.Windows.Count + " windows)";
        }

        static string Short(string s) { return s.Length > 60 ? s.Substring(0, 59) + "\u2026" : s; }

        void Click(Item it)
        {
            if (it.Windows.Count == 0) { Launch(it); return; }
            int i = it.Windows.FindIndex(w => w.Hwnd == active);
            if (i < 0) WindowList.Activate(it.Windows[0].Hwnd);                                         // bring forward
            else if (it.Windows.Count == 1) Native.ShowWindowAsync(it.Windows[0].Hwnd, Native.SW_MINIMIZE);
            else WindowList.Activate(it.Windows[it.Windows.Count - 1].Hwnd);                            // cycle: least recent next
            bar.RefreshSoon();
        }

        void Launch(Item it)
        {
            var p = it.Pin ?? PinFor(it);
            try
            {
                // Going through Explorer starts the app exactly as the Start menu would.
                if (!string.IsNullOrEmpty(p.appId)) Process.Start("explorer.exe", @"shell:AppsFolder\" + p.appId);
                else Process.Start(new ProcessStartInfo(p.exe, p.args ?? "") { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(p.exe) });
            }
            catch (Win32Exception) { MessageBox.Show("Couldn't open " + it.Name + ". It may have been moved or uninstalled.", "Bubble bar"); }
        }

        PinnedApp PinFor(Item it)
        {
            var w = it.Windows[0];
            return new PinnedApp { name = it.Name, appId = w.PackageId, exe = w.PackageId == null ? w.Exe : null };
        }

        ContextMenu Menu(Item it)
        {
            var m = new ContextMenu();
            foreach (var w in it.Windows.Take(10))
            {
                var h = w.Hwnd;
                Bar.Add(m, Short(w.Title), () => WindowList.Activate(h));
            }
            if (it.Windows.Count > 0) m.Items.Add(new Separator());
            Bar.Add(m, it.Windows.Count > 0 ? "Open new window" : "Open " + it.Name, () => Launch(it));
            if (it.Pin == null) Bar.Add(m, "Pin to bar", () => { cfg.pinned.Add(PinFor(it)); Save(); });
            else
            {
                int i = cfg.pinned.IndexOf(it.Pin);
                if (i > 0) Bar.Add(m, "Move left", () => Move(i, -1));
                if (i >= 0 && i < cfg.pinned.Count - 1) Bar.Add(m, "Move right", () => Move(i, 1));
                Bar.Add(m, "Unpin from bar", () => { cfg.pinned.Remove(it.Pin); Save(); });
            }
            if (it.Windows.Count > 0)
            {
                m.Items.Add(new Separator());
                Bar.Add(m, it.Windows.Count == 1 ? "Close window" : "Close all windows",
                    () => { foreach (var w in it.Windows) Native.PostMessage(w.Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); });
            }
            return m;
        }

        void Move(int i, int by) { var p = cfg.pinned[i]; cfg.pinned.RemoveAt(i); cfg.pinned.Insert(i + by, p); Save(); }
        void Save() { bar.SaveConfig(); bar.RefreshSoon(); }

        /// <summary>Brings the app that owns the current song forward.</summary>
        public void ActivateBySource(string source)
        {
            var w = items.Values.Where(i => i.Pin != null && Same(i.Pin.appId, source)).SelectMany(i => i.Windows).FirstOrDefault()
                 ?? items.Values.SelectMany(i => i.Windows).FirstOrDefault(x => Same(x.PackageId, source) || Same(x.WindowId, source)
                        || (source != null && x.Exe != null && Same(System.IO.Path.GetFileName(x.Exe), source)));
            if (w != null) { WindowList.Activate(w.Hwnd); return; }
            // Playing in the background with its window closed: ask the app to open again.
            var it = items.Values.FirstOrDefault(i => i.Pin != null && Same(i.Pin.appId, source));
            if (it != null) Launch(it);
        }
    }
}
