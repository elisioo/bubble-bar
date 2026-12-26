using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BubbleBar
{
    /// <summary>Mic, camera, network, volume, battery, date and time.</summary>
    class StatusBubble
    {
        public readonly Grid Root;
        readonly Theme t; readonly Config cfg; readonly Audio audio;
        readonly TextBlock mic, cam, net, vol, bat, batText, date, time;
        readonly StackPanel batBox;

        public StatusBubble(Theme theme, Config config, Audio a, Action<FrameworkElement> openTray)
        {
            t = theme; cfg = config; audio = a;
            mic = t.Glyph("\uE720", 14, t.Dim); cam = t.Glyph("\uE722", 14, t.Dim);
            net = t.Glyph("\uE701", 14, t.Text); vol = t.Glyph("\uE995", 14, t.Text);
            bat = t.Glyph("\uE83F", 16, t.Text); batText = t.Label(12, t.Muted);
            date = t.Label(12.5, t.Muted); time = t.Label(13.5, t.Text, true);

            var icons = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in new[] { mic, cam, net, vol }) { i.Margin = new Thickness(0, 0, 11, 0); icons.Children.Add(i); }
            vol.Width = 16;
            batBox = new StackPanel { Orientation = Orientation.Horizontal };
            bat.Margin = new Thickness(0, 0, 5, 0);
            batBox.Children.Add(bat); batBox.Children.Add(batText);
            icons.Children.Add(batBox);

            var left = new Border { Background = Brushes.Transparent, Child = icons, Padding = new Thickness(0, 0, 9, 0) };
            left.MouseLeftButtonUp += (s, e) => Native.WinKey('A');      // quick settings
            left.MouseWheel += (s, e) => { audio.Volume = audio.Volume + (e.Delta > 0 ? 0.02f : -0.02f); audio.Muted = false; UpdateVolume(); };
            left.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { audio.Muted = !audio.Muted; UpdateVolume(); } };

            var clock = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            date.Margin = new Thickness(9, 0, 8, 0);
            clock.Children.Add(date); clock.Children.Add(time);
            clock.MouseLeftButtonUp += (s, e) => Native.WinKey('N');     // calendar and notifications

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (cfg.showTray)
            {
                var arrow = t.Glyph("\uE70E", 11, t.Text);
                arrow.HorizontalAlignment = HorizontalAlignment.Center;
                var box = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Child = arrow,
                                       Margin = new Thickness(0, 0, 7, 0), ToolTip = "Show hidden icons" };
                box.MouseEnter += (s, e) => box.Background = t.Hover;
                box.MouseLeave += (s, e) => box.Background = Brushes.Transparent;
                box.MouseLeftButtonUp += (s, e) => openTray(box);
                row.Children.Add(box);
            }
            row.Children.Add(left); row.Children.Add(clock);
            Root = t.Pill(40, new Thickness(cfg.showTray ? 7 : 17, 0, 18, 0), row);
            UpdateClock(); UpdateVolume();
        }

        public void UpdateClock()
        {
            var n = DateTime.Now;
            date.Text = n.ToString("ddd d");
            time.Text = n.ToString(cfg.clock24h ? "HH:mm" : "h:mm");
            time.ToolTip = date.ToolTip = n.ToString("dddd, d MMMM yyyy");
        }

        public void UpdateVolume()
        {
            var v = audio.Volume;
            bool off = v == null || audio.Muted;
            vol.Text = off ? "\uE74F" : v < 0.01 ? "\uE992" : v < 0.34 ? "\uE993" : v < 0.67 ? "\uE994" : "\uE995";
            vol.Foreground = off ? t.Dim : t.Text;
            vol.ToolTip = v == null ? "No speaker" : audio.Muted ? "Muted" : "Volume " + Math.Round(v.Value * 100) + "%  (scroll to change)";
        }

        public void Update(StatsSample s)
        {
            mic.Foreground = s.MicInUse ? t.Warm : t.Dim;
            mic.ToolTip = s.MicInUse ? "Microphone is in use" : "Microphone is not in use";
            cam.Foreground = s.CameraInUse ? t.Accent : t.Dim;
            cam.ToolTip = s.CameraInUse ? "Camera is in use" : "Camera is not in use";
            net.Text = s.Link == Link.Wifi ? "\uE701" : s.Link == Link.Wired ? "\uE839" : "\uEB55";
            net.Foreground = s.Link == Link.None ? t.Dim : t.Text;
            net.ToolTip = s.Link == Link.Wifi ? "Wi-Fi connected" : s.Link == Link.Wired ? "Wired network connected" : "Not connected";

            batBox.Visibility = s.Battery < 0 ? Visibility.Collapsed : Visibility.Visible;
            int step = Math.Min(10, (int)Math.Round(s.Battery / 10.0));
            bat.Text = s.Charging ? (step == 10 ? "\uEA93" : step == 9 ? "\uE83E" : ((char)(0xE85A + step)).ToString())
                                  : (step == 10 ? "\uE83F" : ((char)(0xE850 + step)).ToString());
            bat.Foreground = s.Charging ? t.Accent : s.Battery <= 20 ? t.Warm : t.Text;
            batText.Text = s.Battery + "%";
            batBox.ToolTip = "Battery " + s.Battery + "%" + (s.Charging ? ", plugged in" : "");
        }
    }

    /// <summary>Cover, title, artist and an equalizer that follows the real sound level.</summary>
    class MediaBubble
    {
        public readonly Grid Root;
        readonly Theme t; readonly Media media; readonly Audio audio;
        readonly TextBlock title, artist, playGlyph;
        readonly Border cover;
        readonly TextBlock noCover;
        readonly StackPanel text, controls;
        readonly Rectangle[] bars = new Rectangle[5];
        readonly double[] level = new double[5];
        double loudest;
        readonly Random rnd = new Random();
        readonly DispatcherTimer eq;
        readonly bool alone;       // nothing else is moving with the music, so the bars need their own timer
        bool calm;
        static readonly double[] shape = { 0.6, 0.9, 1.0, 0.8, 0.55 };

        public MediaBubble(Theme theme, Media m, Audio a, Action openPlayer, bool ownTimer)
        {
            t = theme; media = m; audio = a; alone = ownTimer;
            noCover = t.Glyph("\uE8D6", 14, t.Muted);
            noCover.HorizontalAlignment = HorizontalAlignment.Center;
            cover = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Child = noCover, Background = t.Hover, Margin = new Thickness(0, 0, 10, 0) };
            cover.MouseLeftButtonUp += (s, e) => openPlayer();

            title = t.Label(12.5, t.Text, true); artist = t.Label(11, t.Muted);
            foreach (var x in new[] { title, artist }) { x.TextTrimming = TextTrimming.CharacterEllipsis; x.MaxWidth = 150; }
            text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(title); text.Children.Add(artist);

            playGlyph = t.Glyph("\uE768", 14, t.Text);
            controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0, IsHitTestVisible = false };
            controls.Children.Add(Button(t.Glyph("\uE892", 12, t.Text), media.Previous));
            controls.Children.Add(Button(playGlyph, media.PlayPause));
            controls.Children.Add(Button(t.Glyph("\uE893", 12, t.Text), media.Next));

            var middle = new Grid { MinWidth = 92, Background = Brushes.Transparent };
            middle.Children.Add(text); middle.Children.Add(controls);

            var eqBox = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(13, 0, 0, 0), Height = 18, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < bars.Length; i++)
                eqBox.Children.Add(bars[i] = new Rectangle
                {
                    Width = 3, Height = 18, RadiusX = 1.5, RadiusY = 1.5, Fill = t.Accent, Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                    RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 0.2)
                });

            var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            row.Children.Add(cover); row.Children.Add(middle); row.Children.Add(eqBox);
            Root = t.Pill(44, new Thickness(6, 0, 16, 0), row);
            Root.MouseEnter += (s, e) => ShowControls(true);
            Root.MouseLeave += (s, e) => ShowControls(false);

            eq = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(66) };
            eq.Tick += (s, e) => Animate();
            media.Changed += Update;
            Update();
        }

        /// <summary>Stops timers and events when the bar is rebuilt.</summary>
        public void Dispose() { eq.Stop(); media.Changed -= Update; }

        Border Button(TextBlock glyph, Action act)
        {
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Brushes.Transparent, Child = glyph };
            b.MouseEnter += (s, e) => b.Background = t.Hover;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (s, e) => act();
            return b;
        }

        void ShowControls(bool on)
        {
            controls.IsHitTestVisible = on;
            Theme.To(controls, UIElement.OpacityProperty, on ? 1 : 0);
            Theme.To(text, UIElement.OpacityProperty, on ? 0 : 1);
        }

        void Update()
        {
            Root.Visibility = media.Available ? Visibility.Visible : Visibility.Collapsed;
            title.Text = media.Title ?? "";
            artist.Text = media.Artist ?? "";
            artist.Visibility = string.IsNullOrEmpty(media.Artist) ? Visibility.Collapsed : Visibility.Visible;
            playGlyph.Text = media.Playing ? "\uE769" : "\uE768";
            if (media.Art == null) { cover.Background = t.Hover; noCover.Visibility = Visibility.Visible; }
            else { cover.Background = new ImageBrush(media.Art) { Stretch = Stretch.UniformToFill }; noCover.Visibility = Visibility.Hidden; }
            Pace();
        }

        /// <summary>Keeps the small music bars still, to save power.</summary>
        public bool Calm { set { if (calm == value) return; calm = value; Pace(); } }

        /// <summary>One step of the music bars, called by the water while it moves.</summary>
        public void Beat() { if (!alone && !calm) Animate(); }

        void Pace()
        {
            if (calm)
            {
                eq.Stop();
                for (int i = 0; i < bars.Length; i++) { level[i] = 0; ((ScaleTransform)bars[i].RenderTransform).ScaleY = media.Playing ? shape[i] * 0.7 : 0.2; }
            }
            else if (alone && media.Playing || !media.Playing && level.Max() > 0.02) eq.Start();   // when paused it lets the bars sink, then stops
            else if (!alone) eq.Stop();
        }

        void Animate()
        {
            // Measured against the recent loudest moment, so quiet music still moves the bars.
            double raw = media.Playing ? audio.Peak : 0, most = 0;
            loudest = Math.Max(0.01, Math.Max(raw, loudest * 0.995));
            double peak = Math.Pow(raw / loudest, 0.8);
            for (int i = 0; i < bars.Length; i++)
            {
                double goal = peak * shape[i] * (0.55 + 0.6 * rnd.NextDouble());
                level[i] += (goal - level[i]) * (goal > level[i] ? 0.6 : 0.28);   // quick rise, soft fall
                most = Math.Max(most, level[i]);
                ((ScaleTransform)bars[i].RenderTransform).ScaleY = Math.Max(0.2, Math.Min(1, level[i]));
            }
            if (!media.Playing && most < 0.02) eq.Stop();   // idle costs nothing
        }
    }

    class NetworkBubble
    {
        public readonly Grid Root;
        readonly TextBlock down, up;

        public NetworkBubble(Theme t)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, ToolTip = "Download and upload speed" };
            down = Add(t, row, "\u2193", t.Accent, 0);
            up = Add(t, row, "\u2191", t.Warm, 8);
            Root = t.Pill(40, new Thickness(17, 0, 10, 0), row);
            Root.MouseLeftButtonUp += (s, e) => Process.Start("ms-settings:network-status");
        }

        static TextBlock Add(Theme t, StackPanel row, string arrow, Brush c, double gap)
        {
            var a = t.Label(13, c, true); a.Text = arrow; a.Margin = new Thickness(gap, 0, 6, 0);
            var v = t.Label(12.5, t.Text); v.Text = "0 KB/s"; v.MinWidth = 60;   // fixed width, so the bar doesn't jitter
            row.Children.Add(a); row.Children.Add(v);
            return v;
        }

        public void Update(StatsSample s) { down.Text = Stats.Speed(s.Down); up.Text = Stats.Speed(s.Up); }
    }

    class MemoryBubble
    {
        public readonly Grid Root;
        readonly Theme t;
        readonly Path ring;
        readonly TextBlock percent, used;
        readonly StackPanel row;

        public MemoryBubble(Theme theme)
        {
            t = theme;
            const double D = 24;
            var dial = new Grid { Width = D, Height = D, Margin = new Thickness(0, 0, 9, 0) };
            dial.Children.Add(new Ellipse { Stroke = t.Hover, StrokeThickness = 3 });
            dial.Children.Add(ring = new Path { Stroke = t.Accent, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < 3; i++) lines.Children.Add(new Rectangle { Width = 9, Height = 1.5, Fill = t.Muted, Margin = new Thickness(0, i == 0 ? 0 : 1.5, 0, 0) });
            dial.Children.Add(lines);

            percent = t.Label(13, t.Text, true); used = t.Label(12.5, t.Muted);
            percent.MinWidth = 32; used.Margin = new Thickness(6, 0, 0, 0);
            row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            row.Children.Add(dial); row.Children.Add(percent); row.Children.Add(used);
            Root = t.Pill(40, new Thickness(9, 0, 17, 0), row);
            Root.MouseLeftButtonUp += (s, e) => Bar.OpenTaskManager();
        }

        public void Update(StatsSample s)
        {
            percent.Text = Math.Round(s.MemoryPercent) + "%";
            used.Text = s.MemoryUsedGb.ToString("0.0") + " GB";
            row.ToolTip = string.Format("Memory: {0:0.0} of {1:0.0} GB in use. Click for Task Manager", s.MemoryUsedGb, s.MemoryTotalGb);
            ring.Stroke = s.MemoryPercent >= 90 ? t.Warm : t.Accent;

            const double C = 12, R = 10.5;
            double a = Math.Max(0.01, Math.Min(0.999, s.MemoryPercent / 100)) * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(C, C - R), false, false);
                x.ArcTo(new Point(C + R * Math.Sin(a), C - R * Math.Cos(a)), new Size(R, R), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            ring.Data = g;
        }
    }
}
