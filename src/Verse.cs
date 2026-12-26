using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace BubbleBar
{
    class Verse
    {
        public string Reference, Text;

        static List<Verse> all;

        /// <summary>A different verse each day. The list is longer than a year, so none repeats within one.</summary>
        public static Verse For(DateTime day)
        {
            if (all == null)
            {
                all = new List<Verse>();
                using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("verses.txt")))
                    for (string line; (line = r.ReadLine()) != null;)
                    {
                        int i = line.IndexOf('|');
                        if (i > 0) all.Add(new Verse { Reference = line.Substring(0, i), Text = line.Substring(i + 1) });
                    }
            }
            int n = (int)(day.Date - new DateTime(2026, 12, 26)).TotalDays % all.Count;
            return all[n < 0 ? n + all.Count : n];
        }
    }

    /// <summary>
    /// The verse of the day as large text floating in the middle of the screen, with nothing behind it.
    /// The words let every click through to whatever is underneath; only the word Amen, which closes it, takes the mouse.
    /// </summary>
    class FloatingVerse : Window
    {
        public DateTime Day;
        const double Faint = 0.65, Room = 52;      // Room is the space around the words for the glow
        readonly Window x;
        readonly Border button = new Border { Width = 170, Height = 64 };
        bool closing;

        public FloatingVerse(Window bar, Action closed)
        {
            Clear(this); Owner = bar; Title = "Verse of the day";
            x = new Window { Title = "Close the verse", Content = button };
            Clear(x);
            // Softer than the verse, and full white when the mouse is on it.
            // Almost fully clear, but enough for Windows to notice the mouse around the letters too.
            button.Background = Theme.Solid(Color.FromArgb(8, 0, 0, 0));
            button.Opacity = Faint;
            button.MouseEnter += (s, e) => Theme.To(button, OpacityProperty, 1, 180);
            button.MouseLeave += (s, e) => Theme.To(button, OpacityProperty, Faint, 350);
            button.MouseLeftButtonUp += (s, e) => closed();
            button.ToolTip = "Close for today";
            Loaded += (s, e) => { x.Owner = this; Center(); x.Show(); Center(); Theme.To(this, OpacityProperty, 1, 900); Theme.To(x, OpacityProperty, 1, 900); };
            // A window that is closing must not be shown or hidden any more.
            Closing += (s, e) => closing = true;
            x.Closing += (s, e) => closing = true;
            IsVisibleChanged += (s, e) => { if (!closing && x.IsLoaded) x.Visibility = Visibility; };
        }

        static void Clear(Window w)
        {
            w.WindowStyle = WindowStyle.None; w.AllowsTransparency = true; w.Background = Brushes.Transparent; w.ResizeMode = ResizeMode.NoResize;
            w.ShowInTaskbar = false; w.ShowActivated = false; w.Topmost = true; w.Opacity = 0; w.UseLayoutRounding = true;
            w.SizeToContent = SizeToContent.WidthAndHeight;
            w.SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(w).Handle;
                long style = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                if (w is FloatingVerse) style |= 0x20;      // WS_EX_TRANSPARENT: clicks pass through
                Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(style));
            };
        }

        static Effect Glow(double blur, double strength) { return new DropShadowEffect { BlurRadius = blur, ShadowDepth = 0, Color = Colors.Black, Opacity = strength }; }

        public void Fill(Theme t, Verse v, DateTime day)
        {
            Day = day;
            x.Resources = t.MenuStyles();
            var white = Theme.Solid(Colors.White);
            var amen = t.Label(34, white, true); amen.Text = "Amen"; amen.HorizontalAlignment = HorizontalAlignment.Center;
            amen.FontFamily = new FontFamily("Sitka Display, Georgia"); amen.Effect = Glow(12, 1);
            button.Child = amen;

            // Short verses are set larger, long ones smaller, so each fills about the same space.
            double size = v.Text.Length < 90 ? 60 : v.Text.Length < 170 ? 50 : 42;
            var text = t.Label(size, white, true);
            text.Text = v.Text; text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = TextAlignment.Center;
            text.FontFamily = new FontFamily("Sitka Display, Georgia"); text.LineHeight = size * 1.35;
            text.MaxWidth = Math.Min(1240, SystemParameters.PrimaryScreenWidth * 0.68);

            // The words are always light on a dark glow, so a dark accent color is swapped for a light one.
            var c = t.AccentColor;
            var from = t.Label(28, 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 120 ? white : t.Accent, true);
            from.Text = v.Reference; from.HorizontalAlignment = HorizontalAlignment.Center; from.Margin = new Thickness(0, 22, 0, 0);
            var version = t.Label(15, white); version.Text = "Berean Standard Bible"; version.HorizontalAlignment = HorizontalAlignment.Center; version.Margin = new Thickness(0, 4, 0, 0);

            var words = new StackPanel(); words.Children.Add(text); words.Children.Add(from); words.Children.Add(version);
            // Layered glows: a tight one outlines the letters, the wider ones calm whatever is behind them.
            var tight = new Border { Child = words, Effect = Glow(7, 1) };
            var middle = new Border { Child = tight, Effect = Glow(22, 1) };
            var wide = new Border { Child = middle, Effect = Glow(48, 1), Padding = new Thickness(Room) };
            Content = wide;
        }

        /// <summary>Puts the words in the middle of the screen and Amen centered just below them.</summary>
        public void Center()
        {
            UpdateLayout();
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
            Top = (SystemParameters.PrimaryScreenHeight - ActualHeight) / 2 - 20;
            x.Left = (SystemParameters.PrimaryScreenWidth - button.Width) / 2;
            x.Top = Top + ActualHeight - Room + 14;
        }
    }
}
