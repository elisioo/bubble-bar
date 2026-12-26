using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace BubbleBar
{
    /// <summary>One thing on the bar that the water or the droplets react to.</summary>
    class Blob
    {
        public FrameworkElement El;
        public bool Round;           // an app or the start button; otherwise a wide bubble
        public bool Open, Active;
    }

    /// <summary>
    /// Draws the moving background behind the bar. It only runs while something moves:
    /// once everything has settled the timer stops, so an idle bar costs nothing.
    /// </summary>
    abstract class Backdrop : FrameworkElement
    {
        protected new class Drop
        {
            public FrameworkElement El;
            public bool Round, Open, Active;
            public double X0, X1, Cy, Half;     // resting place in window units
            public double Y, Vy, R, Vr;         // vertical offset and radius, both on springs
            public double Mix;                  // 0 closed .. 1 open
            public readonly TranslateTransform Move = new TranslateTransform();
            public readonly RotateTransform Tilt = new RotateTransform();
            public double Mid { get { return (X0 + X1) / 2; } }
            public bool Hover { get { return El.IsMouseOver; } }
        }

        protected readonly Theme t;
        protected readonly DrawingVisual back = new DrawingVisual();
        protected List<Drop> drops = new List<Drop>();
        protected double S = 1, music, time;
        /// <summary>Drawn above the icons. Null when the design has nothing there.</summary>
        public FrameworkElement Front { get; protected set; }

        readonly Func<IEnumerable<Blob>> source;
        readonly Func<double> sound;            // 0..1, or 0 when nothing plays
        readonly DispatcherTimer timer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly bool popIn;
        double last;
        bool dead;

        protected Backdrop(Theme theme, Func<IEnumerable<Blob>> blobs, Func<double> soundLevel, bool animateIn)
        {
            t = theme; source = blobs; sound = soundLevel; popIn = animateIn;
            AddVisualChild(back);
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
            timer.Tick += (s, e) => Frame();
            LayoutUpdated += OnLayout;
            IsVisibleChanged += (s, e) => { if (IsVisible) Wake(); else timer.Stop(); };
        }

        public void Dispose() { dead = true; timer.Stop(); LayoutUpdated -= OnLayout; }
        void OnLayout(object s, EventArgs e) { Sync(); }

        protected override int VisualChildrenCount { get { return 1; } }
        protected override Visual GetVisualChild(int index) { return back; }

        /// <summary>Compares the bar with what is drawn, and starts moving if anything changed.</summary>
        public void Sync()
        {
            if (dead || !IsLoaded || ActualWidth < 1) return;
            bool changed = false, first = drops.Count == 0;
            var next = new List<Drop>();
            foreach (var b in source())
            {
                var parent = VisualTreeHelper.GetParent(b.El) as Visual;
                if (parent == null || !b.El.IsVisible || b.El.ActualWidth < 1) continue;
                // Measured through the parent, so the drop's own bobbing isn't counted as a move.
                var o = VisualTreeHelper.GetOffset(b.El);
                GeneralTransform m;
                try { m = parent.TransformToVisual(this); } catch (InvalidOperationException) { continue; }
                var a = m.Transform(new Point(o.X, o.Y));
                var z = m.Transform(new Point(o.X + b.El.ActualWidth, o.Y + b.El.ActualHeight));
                S = (z.X - a.X) / b.El.ActualWidth;

                var d = drops.FirstOrDefault(x => x.El == b.El);
                bool isNew = d == null;
                if (isNew)
                {
                    d = new Drop { El = b.El, Round = b.Round, Mix = b.Open ? 1 : 0 };
                    var both = new TransformGroup(); both.Children.Add(d.Tilt); both.Children.Add(d.Move);
                    b.El.RenderTransformOrigin = new Point(0.5, 0.5);
                    b.El.RenderTransform = both;
                    var me = d;
                    b.El.MouseEnter += (s, e) => { if (me.Round) Kick(me, 0.5); Wake(); };
                    b.El.MouseLeave += (s, e) => Wake();
                }
                double half = (z.Y - a.Y) / 2, r = b.Round ? (z.X - a.X) / 2 : half;
                double x0 = b.Round ? (a.X + z.X) / 2 : a.X + r, x1 = b.Round ? x0 : z.X - r, cy = (a.Y + z.Y) / 2;
                if (isNew || Math.Abs(x0 - d.X0) > 0.05 || Math.Abs(x1 - d.X1) > 0.05 || Math.Abs(cy - d.Cy) > 0.05 || d.Open != b.Open || d.Active != b.Active) changed = true;
                bool poke = !isNew && (d.Open != b.Open || (b.Active && !d.Active));
                d.X0 = x0; d.X1 = x1; d.Cy = cy; d.Half = r; d.Open = b.Open; d.Active = b.Active;
                if (isNew) Place(d, first && !popIn);
                if (poke || (isNew && !first)) Kick(d, 1);
                next.Add(d);
            }
            if (next.Count != drops.Count) changed = true;
            drops = next.OrderBy(d => d.X0).ToList();
            if (changed) Wake();
        }

        public void Wake()
        {
            if (dead || timer.IsEnabled || !IsVisible) return;
            last = clock.Elapsed.TotalSeconds;
            timer.Start();
        }

        void Frame()
        {
            double now = clock.Elapsed.TotalSeconds, dt = Math.Min(0.06, now - last);
            last = now; time += dt;
            // Music can go on for hours, so its gentle motion is drawn a little less often.
            timer.Interval = TimeSpan.FromMilliseconds(music > 0.05 ? 55 : 40);
            double level = sound();
            music += (level - music) * (1 - Math.Exp(-dt * (level > music ? 9 : 3)));
            bool moving = Step(dt) | music > 0.01 | level > 0;
            Draw();
            if (!moving) timer.Stop();
        }

        /// <summary>Moves a value towards its goal like a spring. Returns true while it is still moving.</summary>
        protected static bool Spring(ref double x, ref double v, double goal, double stiff, double damp, double dt)
        {
            v += ((goal - x) * stiff - v * damp) * dt;
            x += v * dt;
            if (Math.Abs(goal - x) < 0.05 && Math.Abs(v) < 0.8) { x = goal; v = 0; return false; }
            return true;
        }
        protected static bool Blend(Drop d, double dt)
        {
            double goal = d.Open ? 1 : 0;
            d.Mix += (goal - d.Mix) * (1 - Math.Exp(-dt * 8));
            if (Math.Abs(goal - d.Mix) < 0.01) { d.Mix = goal; return false; }
            return true;
        }

        protected abstract void Place(Drop d, bool settled);
        protected abstract void Kick(Drop d, double force);
        protected abstract bool Step(double dt);
        protected abstract void Draw();

        protected static Pen Line(Color c, double width) { var p = new Pen(Theme.Solid(c), width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
        protected static Color Alpha(Color c, double a) { return Color.FromArgb((byte)(255 * Math.Max(0, Math.Min(1, a))), c.R, c.G, c.B); }
        protected static Color Blend(Color a, Color b, double k)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        }
    }

    /// <summary>Every bubble is a drop. Open apps that sit side by side run together into one pool.</summary>
    class Droplets : Backdrop
    {
        readonly Pen edge;
        readonly Brush shine, shadow;

        public Droplets(Theme theme, Func<IEnumerable<Blob>> blobs, Func<double> sound, bool popIn) : base(theme, blobs, sound, popIn)
        {
            edge = new Pen(theme.PillEdge, 1); edge.Freeze();
            shadow = Theme.Solid(Color.FromArgb(0x26, 0, 0, 0));
            shine = Theme.Solid(Color.FromArgb((byte)(theme.Light ? 0xB0 : 0x30), 255, 255, 255));
        }

        double Goal(Drop d)
        {
            if (!d.Round) return d.Half;
            double r = d.Half - 4.5 * S + 5.5 * S * d.Mix + (d.Active ? 1.5 * S : 0) + (d.Hover ? 1 * S : 0);
            return Math.Min(r, 28 * S);
        }

        protected override void Place(Drop d, bool settled) { d.R = settled ? Goal(d) : 0; }
        protected override void Kick(Drop d, double force) { d.Vy -= 85 * force * S; d.Vr += 40 * force * S; }

        protected override bool Step(double dt)
        {
            bool moving = false;
            for (int i = 0; i < drops.Count; i++)
            {
                var d = drops[i];
                moving |= Blend(d, dt);
                moving |= Spring(ref d.R, ref d.Vr, Goal(d), 230, 15, dt);
                double goal = d.Round ? Math.Sin(time * 5.2 + i * 0.95) * 4 * music * S : Math.Sin(time * 2.6 + i) * 1.4 * music * S;
                // Joined drops pull each other along, so a tap travels through the pool.
                double pull = 0;
                if (i > 0) pull += (drops[i - 1].Y - d.Y) * Joined(i);
                if (i < drops.Count - 1) pull += (drops[i + 1].Y - d.Y) * Joined(i + 1);
                d.Vy += pull * 110 * dt;
                moving |= Spring(ref d.Y, ref d.Vy, goal, 190, 8.5, dt);
                d.Move.Y = d.Y / S;
            }
            return moving;
        }

        /// <summary>How far the drop has run together with the one on its left, 0..1.</summary>
        double Joined(int i) { return drops[i].Round && drops[i - 1].Round ? Math.Min(drops[i].Mix, drops[i - 1].Mix) : 0; }

        static double Distance(Drop d, double x, double y)
        {
            double dx = x < d.X0 ? d.X0 - x : x > d.X1 ? x - d.X1 : 0, dy = y - d.Cy - d.Y;
            return Math.Sqrt(dx * dx + dy * dy) - d.R;
        }

        /// <summary>Distance to the liquid's surface; negative inside. Joined drops blend smoothly.</summary>
        double Field(double x, double y, int from, int to)
        {
            double f = Distance(drops[from], x, y);
            for (int i = from + 1; i <= to; i++)
            {
                double g = Distance(drops[i], x, y), k = 20 * S * Joined(i);
                double h = k < 0.5 ? 0 : Math.Max(k - Math.Abs(f - g), 0) / k;
                f = Math.Min(f, g) - h * h * k * 0.25;
            }
            return f;
        }

        protected override void Draw()
        {
            using (var c = back.RenderOpen())
            {
                if (drops.Count == 0) return;
                var shape = Outline();
                for (int i = 1; i <= 3; i++)     // three faint copies below make a soft shadow without a costly blur
                {
                    c.PushTransform(new TranslateTransform(0, i * 1.2 * S));
                    c.DrawGeometry(shadow, null, shape);
                    c.Pop();
                }
                c.DrawGeometry(t.PillFill, edge, shape);
                foreach (var d in drops)
                {
                    if (d.R < 8 * S) continue;
                    // A small glint near the top left makes it read as liquid.
                    c.PushTransform(new RotateTransform(d.Round ? -38 : -30, d.X0 - d.R * 0.62, d.Cy + d.Y - d.R * 0.62));
                    c.DrawEllipse(shine, null, new Point(d.X0 - d.R * 0.62, d.Cy + d.Y - d.R * 0.62), 3.4 * S, 1.1 * S);
                    c.Pop();
                }
            }
        }

        Geometry Outline()
        {
            var geo = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var g = geo.Open())
                for (int i = 0; i < drops.Count;)
                {
                    int last = i;
                    while (last < drops.Count - 1 && Joined(last + 1) > 0.02) last++;
                    if (last == i) Single(g, drops[i]); else Pool(g, i, last);
                    i = last + 1;
                }
            geo.Freeze();
            return geo;
        }

        /// <summary>A drop on its own is a plain circle or capsule.</summary>
        static void Single(StreamGeometryContext g, Drop d)
        {
            if (d.R < 0.5) return;
            double y = d.Cy + d.Y; var r = new Size(d.R, d.R);
            g.BeginFigure(new Point(d.X0, y - d.R), true, true);
            if (d.X1 > d.X0) g.LineTo(new Point(d.X1, y - d.R), true, true);
            g.ArcTo(new Point(d.X1, y + d.R), r, 0, false, SweepDirection.Clockwise, true, true);
            if (d.X1 > d.X0) g.LineTo(new Point(d.X0, y + d.R), true, true);
            g.ArcTo(new Point(d.X0, y - d.R), r, 0, false, SweepDirection.Clockwise, true, true);
        }

        /// <summary>Traces the outline of drops that have run together. It can still come apart in the middle while they merge.</summary>
        void Pool(StreamGeometryContext g, int first, int final)
        {
            var top = new List<Point>(); var bottom = new List<Point>();
            double step = 2.5, reach = 24 * S, start = double.MaxValue, end = 0;
            for (int i = first; i <= final; i++) { start = Math.Min(start, drops[i].X0 - drops[i].R - 1); end = Math.Max(end, drops[i].X1 + drops[i].R + 1 + step); }
            int from = first, to = first;
            Action<double> near = x =>
            {
                from = first; while (from < final && drops[from].X1 + drops[from].R + reach < x) from++;
                to = from; while (to < final && drops[to + 1].X0 - drops[to + 1].R - reach < x) to++;
            };
            Func<double, double> axis = x =>
            {
                int best = from; double bd = double.MaxValue;
                for (int i = from; i <= to; i++) { double v = Distance(drops[i], x, drops[i].Cy + drops[i].Y); if (v < bd) { bd = v; best = i; } }
                return drops[best].Cy + drops[best].Y;
            };
            Func<double, bool> inside = x => { near(x); return Field(x, axis(x), from, to) < 0; };
            Action<double> add = x =>
            {
                near(x);
                double mid = axis(x);
                for (int side = -1; side <= 1; side += 2)
                {
                    double a = 0, b = 36 * S;
                    for (int i = 0; i < 10; i++) { double m = (a + b) / 2; if (Field(x, mid + side * m, from, to) < 0) a = m; else b = m; }
                    (side < 0 ? top : bottom).Add(new Point(x, mid + side * a));
                }
            };
            bool on = false; double prev = start;
            for (double x = start; x <= end; x += step)
            {
                bool now = inside(x);
                if (now != on)
                {
                    double a = prev, b = x;      // find the exact tip between the two samples
                    for (int i = 0; i < 12; i++) { double m = (a + b) / 2; if (inside(m) == on) a = m; else b = m; }
                    if (now) { foreach (var o in tips) if (b + o < x) add(b + o); }
                    else
                    {
                        for (int i = tips.Length - 1; i >= 0; i--) if (a - tips[i] > prev) add(a - tips[i]);
                        Close(g, top, bottom);
                    }
                    on = now;
                }
                if (on) add(x);
                prev = x;
            }
            if (on) Close(g, top, bottom);
        }
        static readonly double[] tips = { 0.02, 0.2, 0.6, 1.3 };

        static void Close(StreamGeometryContext g, List<Point> top, List<Point> bottom)
        {
            if (top.Count > 1)
            {
                bottom.Reverse();
                g.BeginFigure(top[0], true, true);
                g.PolyLineTo(top, true, true);
                g.PolyLineTo(bottom, true, true);
            }
            top.Clear(); bottom.Clear();
        }
    }

    /// <summary>A strip of water across the screen. Open apps float on it, closed ones rest below the surface.</summary>
    class Waterline : Backdrop
    {
        class Layer : FrameworkElement
        {
            public readonly DrawingVisual Visual = new DrawingVisual();
            public Layer() { IsHitTestVisible = false; AddVisualChild(Visual); }
            protected override int VisualChildrenCount { get { return 1; } }
            protected override Visual GetVisualChild(int index) { return Visual; }
        }

        const double Dx = 6;
        readonly Layer front = new Layer();
        readonly Brush deep, tint;
        readonly Pen line, pole;
        readonly double iconSize;
        double[] h = new double[0], v = new double[0];
        double phase, speed;

        public Waterline(Theme theme, Func<IEnumerable<Blob>> blobs, Func<double> sound, bool popIn, double icon) : base(theme, blobs, sound, popIn)
        {
            Front = front; iconSize = icon;
            deep = Theme.Solid(Alpha(Blend(theme.PillColor, theme.AccentColor, 0.38), theme.Opacity * 0.9));
            tint = Theme.Solid(Alpha(theme.PillColor, 0.5));
            line = Line(theme.AccentColor, 1.6);
            pole = Line(theme.Light ? Color.FromRgb(0x14, 0x1C, 0x1A) : Color.FromRgb(0xF1, 0xF6, 0xF4), 1.6);
        }

        double Rest { get { return drops.Count == 0 ? ActualHeight - 40 * S : drops[0].Cy - 10 * S; } }

        double Surface(double x)
        {
            double a = (1.7 + music * 3) * S, i = Math.Max(0, Math.Min(h.Length - 1.001, x / Dx));
            int k = (int)i;
            double own = h.Length < 2 ? 0 : h[k] + (h[k + 1] - h[k]) * (i - k);
            return Rest + own + Math.Sin(x * 0.022 / S + phase * 1.6) * a + Math.Sin(x * 0.051 / S - phase * 2.3) * a * 0.6;
        }

        protected override void Place(Drop d, bool settled) { }

        protected override void Kick(Drop d, double force)
        {
            int c = (int)(d.Mid / Dx);
            for (int i = Math.Max(1, c - 4); i <= Math.Min(v.Length - 2, c + 4); i++) v[i] += 95 * S * force * Math.Exp(-(i - c) * (i - c) / 5.0);
        }

        protected override bool Step(double dt)
        {
            int n = (int)(ActualWidth / Dx) + 2;
            if (h.Length != n) { h = new double[n]; v = new double[n]; }
            bool moving = false;
            const int parts = 5;             // small steps keep fast ripples stable
            double q = dt / parts;
            for (int p = 0; p < parts; p++)
            {
                for (int i = 1; i < n - 1; i++) v[i] += ((h[i - 1] + h[i + 1] - 2 * h[i]) * 1100 - h[i] * 14 - v[i] * 2.4) * q;
                for (int i = 1; i < n - 1; i++) h[i] += v[i] * q;
            }
            for (int i = 0; i < n; i++) if (Math.Abs(h[i]) > 0.12 || Math.Abs(v[i]) > 1.5) { moving = true; break; }
            if (!moving) { Array.Clear(h, 0, n); Array.Clear(v, 0, n); }

            double want = music > 0.02 ? 0.6 + music : moving ? 0.5 : 0;
            speed += (want - speed) * (1 - Math.Exp(-dt * 2.5));
            if (want == 0 && speed < 0.02) speed = 0; else moving = true;
            phase += speed * dt;

            foreach (var d in drops)
            {
                moving |= Blend(d, dt);
                double sunk = 10 * S;
                if (!d.Round) { d.Move.Y = sunk / S; continue; }
                double x = d.Mid, afloat = Surface(x) - 4 * S - d.Cy;
                d.Y = sunk + (afloat - sunk) * d.Mix;
                d.Move.Y = d.Y / S;
                ((System.Windows.Controls.Border)d.El).Child.Opacity = d.Hover ? 1 : 0.62 + 0.38 * d.Mix;   // sunken icons are dimmer
                d.Tilt.Angle = Math.Atan((Surface(x + 12 * S) - Surface(x - 12 * S)) / (24 * S)) * 180 / Math.PI * d.Mix;
            }
            return moving;
        }

        Geometry Water(double from, double to, double lift, bool body) { return Water(from, to, lift, body, ActualHeight); }
        Geometry Water(double from, double to, double lift, bool body, double floor)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                Func<double, Point> at = x => new Point(x, Surface(x + lift * 28) - lift * S);
                if (body) { c.BeginFigure(new Point(from, floor), true, true); c.LineTo(at(from), false, true); }
                else c.BeginFigure(at(from), false, false);
                for (double x = from + Dx; x < to; x += Dx) c.LineTo(at(x), !body, true);
                c.LineTo(at(to), !body, true);
                if (body) c.LineTo(new Point(to, floor), false, false);
            }
            g.Freeze();
            return g;
        }

        protected override void Draw()
        {
            double w = ActualWidth;
            using (var c = back.RenderOpen())
            {
                c.DrawGeometry(deep, null, Water(0, w, 5, true));
                c.DrawGeometry(t.PillFill, null, Water(0, w, 0, true));
            }
            using (var c = front.Visual.RenderOpen())
            {
                // The part of a floating icon below the surface is seen through water.
                double half = iconSize / 2 * S - 1;
                foreach (var d in drops)
                    if (d.Round && d.Mix > 0.5 && !d.Hover) c.DrawGeometry(tint, null, Water(d.Mid - half, d.Mid + half, 0, true, d.Cy + d.Y + half));
                c.DrawGeometry(null, line, Water(0, w, 0, false));

                foreach (var d in drops)
                {
                    if (!d.Active || !d.Round) continue;
                    double y = d.Cy + d.Y;
                    c.PushTransform(new RotateTransform(d.Tilt.Angle, d.Mid, y));
                    double foot = y - iconSize / 2 * S + 1, tip = Math.Max(foot - 14 * S, 2);
                    c.DrawLine(pole, new Point(d.Mid, foot), new Point(d.Mid, tip));
                    var flag = new StreamGeometry();
                    using (var f = flag.Open())
                    {
                        f.BeginFigure(new Point(d.Mid + 0.8, tip), true, true);
                        f.LineTo(new Point(d.Mid + 12 * S, tip + 4 * S), false, false);
                        f.LineTo(new Point(d.Mid + 0.8, tip + 8 * S), false, false);
                    }
                    flag.Freeze();
                    c.DrawGeometry(t.Warm, null, flag);
                    c.Pop();
                }
            }
        }
    }
}
