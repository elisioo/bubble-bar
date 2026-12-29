using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace BubbleBar
{
    /// <summary>The "Customize bubble bar" window. Every change shows on the bar right away and is saved.</summary>
    class SettingsWindow : Window
    {
        class Look { public string Name, Accent, Warm, Pill; }
        static readonly Look[] looks =
        {
            new Look { Name = "Lake",     Accent = "#5FE3C6", Warm = "#F5A15F", Pill = "#101917" },
            new Look { Name = "Midnight", Accent = "#7AA8FF", Warm = "#FFB86B", Pill = "#0E1424" },
            new Look { Name = "Graphite", Accent = "#E8EAED", Warm = "#FF8A65", Pill = "#17181A" },
            new Look { Name = "Rose",     Accent = "#FF8FB1", Warm = "#FFD08A", Pill = "#1C1218" },
            new Look { Name = "Forest",   Accent = "#A4D65E", Warm = "#F2C14E", Pill = "#111A10" },
            new Look { Name = "Light",    Accent = "#0A7F6B", Warm = "#C85A17", Pill = "#F4F7F6" },
        };
        static readonly string[] brights = { "#5FE3C6", "#7AA8FF", "#B79CFF", "#FF8FB1", "#FF6B6B", "#F5A15F", "#F2C14E", "#A4D65E" };
        static readonly string[] grounds = { "#101917", "#0E1424", "#17181A", "#1C1218", "#111A10", "#1D1830", "#000000", "#F4F7F6" };

        static readonly Brush text = Theme.Solid(Color.FromRgb(0xF1, 0xF6, 0xF4)), muted = Theme.Solid(Color.FromRgb(0xA9, 0xB8, 0xB3)),
                              card = Theme.Solid(Color.FromArgb(0x0F, 255, 255, 255));

        readonly Bar bar;
        readonly DispatcherTimer apply;
        readonly Grid pages = new Grid();
        readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        StackPanel appList;
        string page = "Look";
        bool loading;

        Config C { get { return bar.Config; } }

        public SettingsWindow(Bar owner)
        {
            bar = owner;
            Title = "Customize bubble bar";
            Width = 560; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13; Foreground = text;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Resources = (ResourceDictionary)XamlReader.Parse(Styles);

            // Dragging a slider fires constantly; the bar is redrawn at most every 80 ms.
            apply = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            apply.Tick += (s, e) => { apply.Stop(); UpdateAccent(); bar.ApplySettings(); };
            Closing += (s, e) => { if (apply.IsEnabled || aiAboutChanged) { apply.Stop(); bar.ApplySettings(); } };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            // Pins and switches can also change from the bar's right-click menu.
            Activated += (s, e) => ShowPage(page);

            UpdateAccent();
            Content = Frame();
        }

        void UpdateAccent()
        {
            // On this dark window a dark accent (as in the Light look) would vanish.
            var a = Theme.Parse(C.accent, "#5FE3C6");
            Resources["Accent"] = 0.299 * a.R + 0.587 * a.G + 0.114 * a.B < 110 ? Theme.Solid(Theme.Parse("#5FE3C6", null)) : Theme.Solid(a);
        }

        void Changed() { if (loading) return; if (!apply.IsEnabled) apply.Start(); }

        // ---- frame -----------------------------------------------------------------

        UIElement Frame()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            var head = new Grid { Background = Brushes.Transparent, Margin = new Thickness(24, 18, 14, 12) };
            head.Children.Add(Label("Customize bubble bar", 17, text, true));
            var close = Btn("\uE8BB", Close, "Icon"); close.HorizontalAlignment = HorizontalAlignment.Right; close.ToolTip = "Close";
            head.Children.Add(close);
            head.MouseLeftButtonDown += (s, e) => DragMove();
            g.Children.Add(head);

            foreach (var name in new[] { "Look", "Bubbles", "Apps", "AI" })
            {
                var n = name;
                var t = new RadioButton { Content = n, IsChecked = n == page, GroupName = "tabs", Tag = n };
                t.Checked += (s, e) => ShowPage(n);
                tabs.Children.Add(t);
            }
            var strip = new Border { Child = tabs, Background = card, CornerRadius = new CornerRadius(18), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetRow(strip, 1); g.Children.Add(strip);

            pages.Margin = new Thickness(24, 18, 24, 22);
            Grid.SetRow(pages, 2); g.Children.Add(pages);
            ShowPage(page);

            return new Border
            {
                Background = Theme.Solid(Color.FromRgb(0x12, 0x19, 0x18)), BorderBrush = Theme.Solid(Color.FromArgb(0x30, 255, 255, 255)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Child = g
            };
        }

        /// <summary>Goes to a page, as if its tab was clicked.</summary>
        public void Open(string name) { foreach (var t in tabs.Children.OfType<RadioButton>()) if ((string)t.Tag == name) t.IsChecked = true; }

        void ShowPage(string name)
        {
            page = name;
            if (aiAboutChanged) { aiAboutChanged = false; Changed(); }
            loading = true; aiShow = () => { };
            pages.Children.Clear();
            pages.Children.Add(name == "Look" ? LookPage() : name == "Bubbles" ? BubblesPage() : name == "AI" ? AiPage() : AppsPage());
            loading = false;
        }

        // ---- Look --------------------------------------------------------------------

        UIElement LookPage()
        {
            var p = new StackPanel();
            var designs = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 12) };
            foreach (var x in new[] { "Droplets", "Waterline", "Classic" })
            {
                var id = x.ToLowerInvariant();
                var s = new StackPanel();
                s.Children.Add(DesignPicture(id));
                var n = Label(x, 12, text); n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new Thickness(0, 6, 0, 0);
                s.Children.Add(n);
                designs.Children.Add(Btn(s, () => { C.design = id; Changed(); ShowPage("Look"); }, C.design == id ? "CardOn" : "Card"));
            }
            p.Children.Add(designs);
            var row = new UniformGrid { Columns = 6, Margin = new Thickness(-4, 0, -4, 14) };
            foreach (var l in looks)
            {
                var k = l;
                var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                foreach (var c in new[] { k.Accent, k.Accent, k.Warm }) dots.Children.Add(new Ellipse { Width = 9, Height = 9, Margin = new Thickness(2, 0, 2, 0), Fill = Paint(c) });
                var s = new StackPanel();
                s.Children.Add(new Border { Height = 28, CornerRadius = new CornerRadius(14), Background = Paint(k.Pill), BorderBrush = Theme.Solid(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1), Child = dots });
                var n = Label(k.Name, 11.5, muted); n.HorizontalAlignment = HorizontalAlignment.Center; n.Margin = new Thickness(0, 6, 0, 0);
                s.Children.Add(n);
                bool on = Same(C.accent, k.Accent) && Same(C.accentWarm, k.Warm) && Same(C.pillColor, k.Pill);
                var b = Btn(s, () => { C.accent = k.Accent; C.accentWarm = k.Warm; C.pillColor = k.Pill; Changed(); ShowPage("Look"); }, on ? "CardOn" : "Card");
                row.Children.Add(b);
            }
            p.Children.Add(row);

            p.Children.Add(ColorRow("Main color", brights, () => C.accent, v => C.accent = v));
            p.Children.Add(ColorRow("Second color", brights, () => C.accentWarm, v => C.accentWarm = v));
            p.Children.Add(ColorRow("Bubble color", grounds, () => C.pillColor, v => C.pillColor = v));

            p.Children.Add(SliderRow("See-through", 0, 70, Math.Round((1 - C.pillOpacity) * 100), 5, "%", v => C.pillOpacity = Math.Round(1 - v / 100, 2)));
            p.Children.Add(SliderRow("Bar size", 70, 130, Math.Round(C.scale * 100), 5, "%", v => C.scale = Math.Round(v / 100, 2)));
            p.Children.Add(SliderRow("Icon size", 18, 32, C.iconSize, 1, " px", v => C.iconSize = (int)v));

            var reset = Btn("Reset look", () =>
            {
                var d = new Config();
                C.accent = d.accent; C.accentWarm = d.accentWarm; C.pillColor = d.pillColor;
                C.pillOpacity = d.pillOpacity; C.scale = d.scale; C.iconSize = d.iconSize;
                Changed(); ShowPage("Look");
            }, "Soft");
            reset.HorizontalAlignment = HorizontalAlignment.Left; reset.Margin = new Thickness(0, 14, 0, 0);
            p.Children.Add(reset);
            return p;
        }

        /// <summary>A small drawing of a design in the colors in use.</summary>
        UIElement DesignPicture(string id)
        {
            var c = new Canvas { Width = 140, Height = 34, ClipToBounds = true };
            Brush pill = Paint(C.pillColor), accent = Paint(C.accent), warm = Paint(C.accentWarm), edge = Theme.Solid(Color.FromArgb(0x50, 255, 255, 255));
            Action<double, double, double, double, Brush, Brush> oval = (x, y, w, h, f, s) =>
            {
                var r = new Rectangle { Width = w, Height = h, RadiusX = h / 2, RadiusY = h / 2, Fill = f, Stroke = s };
                Canvas.SetLeft(r, x); Canvas.SetTop(r, y); c.Children.Add(r);
            };
            if (id == "waterline")
            {
                oval(38, 6, 12, 12, accent, null); oval(66, 4, 12, 12, warm, null); oval(92, 19, 10, 10, accent, null);
                c.Children.Add(new Path { Data = Geometry.Parse("M0,34 L0,16 C18,9 30,21 48,15 S78,10 94,16 S124,20 140,13 L140,34 Z"), Fill = pill, Opacity = 0.8 });
                c.Children.Add(new Path { Data = Geometry.Parse("M0,16 C18,9 30,21 48,15 S78,10 94,16 S124,20 140,13"), Stroke = accent, StrokeThickness = 1.5 });
            }
            else if (id == "droplets")
            {
                c.Children.Add(new Path
                {
                    Data = Geometry.Parse("M38,17 A11,11 0 0 1 58,11 Q61,14 64,11 A11,11 0 0 1 84,11 A11,11 0 0 1 84,23 A11,11 0 0 1 64,23 Q61,20 58,23 A11,11 0 0 1 38,17 Z"),
                    Fill = pill, Stroke = edge
                });
                oval(4, 9, 28, 16, pill, edge); oval(91, 9, 16, 16, pill, edge); oval(112, 9, 16, 16, pill, edge);
                oval(45, 13, 8, 8, accent, null); oval(70, 13, 8, 8, warm, null); oval(95, 13, 8, 8, accent, null); oval(116, 13, 8, 8, accent, null);
            }
            else
            {
                oval(4, 9, 28, 16, pill, edge); oval(36, 7, 68, 20, pill, edge); oval(108, 9, 28, 16, pill, edge);
                for (int i = 0; i < 4; i++) oval(44 + i * 15, 13, 8, 8, i == 2 ? warm : accent, null);
            }
            return new Viewbox { Child = c, Height = 34, Stretch = Stretch.Uniform };
        }

        UIElement ColorRow(string name, string[] choices, Func<string> get, Action<string> set)
        {
            var row = Row(name);
            var right = (StackPanel)row.Tag;
            Action<string> pick = v => { set(v); Changed(); ShowPage("Look"); };
            foreach (var c in choices)
            {
                var v = c;
                var b = Btn(new Ellipse { Width = 18, Height = 18, Fill = Paint(v), Stroke = Theme.Solid(Color.FromArgb(0x40, 255, 255, 255)) }, () => pick(v), Same(v, get()) ? "DotOn" : "Dot");
                b.ToolTip = v;
                right.Children.Add(b);
            }
            var hex = new TextBox { Text = get(), Width = 74, Margin = new Thickness(8, 0, 6, 0), ToolTip = "Type a color code, like #5FE3C6" };
            Action commit = () =>
            {
                var v = hex.Text.Trim();
                if (v.Length > 0 && v[0] != '#') v = "#" + v;
                if (Same(v, get())) return;
                if (System.Text.RegularExpressions.Regex.IsMatch(v, "^#[0-9a-fA-F]{6}$")) pick(v.ToUpperInvariant());
                else hex.Text = get();
            };
            hex.LostKeyboardFocus += (s, e) => commit();
            hex.KeyDown += (s, e) => { if (e.Key == Key.Enter) commit(); };
            right.Children.Add(hex);
            var more = Btn("\uE790", () => { var v = AskColor(get()); if (v != null) pick(v); }, "Icon");
            more.ToolTip = "Pick any color";
            right.Children.Add(more);
            return row;
        }

        string AskColor(string current)
        {
            var c = Theme.Parse(current, "#5FE3C6");
            using (var d = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) })
                return d.ShowDialog(new DialogParent(new System.Windows.Interop.WindowInteropHelper(this).Handle)) == System.Windows.Forms.DialogResult.OK
                    ? string.Format("#{0:X2}{1:X2}{2:X2}", d.Color.R, d.Color.G, d.Color.B) : null;
        }
        class DialogParent : System.Windows.Forms.IWin32Window { public DialogParent(IntPtr h) { Handle = h; } public IntPtr Handle { get; private set; } }

        // ---- Bubbles -------------------------------------------------------------------

        UIElement BubblesPage()
        {
            var p = new StackPanel();
            p.Children.Add(Toggle("Status", "Mic, camera, Wi-Fi, volume, battery and clock", C.showStatus, v => C.showStatus = v));
            p.Children.Add(Toggle("Hidden icons arrow", "Opens the small icons Windows keeps by the clock", C.showTray, v => C.showTray = v));
            p.Children.Add(Toggle("Music", "Shows up when something is playing", C.showMedia, v => C.showMedia = v));
            p.Children.Add(Toggle("Network speed", "Live download and upload", C.showNetwork, v => C.showNetwork = v));
            p.Children.Add(Toggle("Memory", "How much RAM is in use", C.showMemory, v => C.showMemory = v));
            p.Children.Add(Toggle("Today's board", "Sticky notes for the day's tasks", C.showNotes, v => C.showNotes = v));
            p.Children.Add(Toggle("Verse of the day", "A Bible verse each day, shown until you close it", C.showVerse, v => C.showVerse = v));
            p.Children.Add(new Border { Height = 12 });
            p.Children.Add(Toggle("24-hour clock", null, C.clock24h, v => C.clock24h = v));
            p.Children.Add(Toggle("Hide the Windows taskbar", "Off shows both, with the bubble bar on top", C.hideWindowsTaskbar, v => C.hideWindowsTaskbar = v));
            p.Children.Add(MotionChoice());
            p.Children.Add(SoundChoice());
            p.Children.Add(Toggle("Start with Windows", null, C.startWithWindows, v => C.startWithWindows = v));
            return p;
        }

        /// <summary>When music may move the bar. The line below the name explains the choice, and warns when it costs battery.</summary>
        UIElement MotionChoice()
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var note = Label("", 11.5, muted);
            words.Children.Add(Label("Move with music", 13.5, text));
            words.Children.Add(note);
            Action say = () =>
            {
                bool always = C.moveWithMusic == "always";
                note.Text = always ? "Warning: uses more battery" : C.moveWithMusic == "never" ? "Stays still, still shows the song" : "Stays still on battery to save power";
                note.Foreground = always ? Theme.Solid(Color.FromRgb(0xFF, 0xC0, 0x5C)) : muted;
            };
            var now = C.moveWithMusic == "always" || C.moveWithMusic == "never" ? C.moveWithMusic : "charging";
            say();
            return Choice(words, "motion", now, new[] { new[] { "always", "Always" }, new[] { "charging", "When charging" }, new[] { "never", "Never" } },
                          v => { C.moveWithMusic = v; say(); Changed(); });
        }

        /// <summary>What a reminder sounds like. A click plays it, and clicking the same one again plays it again.</summary>
        UIElement SoundChoice()
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Label("Reminder sound", 13.5, text));
            words.Children.Add(Label("Click one to hear it", 11.5, muted));
            var now = C.reminderSound == "bell" || C.reminderSound == "off" ? C.reminderSound : "pop";
            return Choice(words, "sound", now, new[] { new[] { "pop", "Bubble pop" }, new[] { "bell", "Order bell" }, new[] { "off", "Off" } },
                          v => { C.reminderSound = v; Sounds.Play(v); Changed(); });
        }

        /// <summary>Words on the left, and on the right a strip where one of a few options is on. Each option is its value and its name.</summary>
        UIElement Choice(UIElement words, string group, string now, string[][] options, Action<string> pick)
        {
            var choices = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var k in options)
            {
                var value = k[0];
                var b = new RadioButton { Content = k[1], GroupName = group, Tag = value, FontSize = 12, Padding = new Thickness(11, 4, 11, 6), IsChecked = value == now };
                b.Click += (s, e) => pick(value);
                choices.Children.Add(b);
            }
            var strip = new Border { Child = choices, Background = card, CornerRadius = new CornerRadius(17), Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center };
            var g = new DockPanel { MinHeight = 44 };
            DockPanel.SetDock(strip, System.Windows.Controls.Dock.Right);
            g.Children.Add(strip); g.Children.Add(words);
            return g;
        }

        UIElement Toggle(string name, string about, bool on, Action<bool> set)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Label(name, 13.5, text));
            if (about != null) words.Children.Add(Label(about, 11.5, muted));
            var c = new CheckBox { Content = words, IsChecked = on, MinHeight = 44 };
            c.Click += (s, e) => { set(c.IsChecked == true); Changed(); };
            return c;
        }

        // ---- Apps ------------------------------------------------------------------------

        UIElement AppsPage()
        {
            var g = new DockPanel();
            var add = Btn("Add an app", () => { pages.Children.Clear(); pages.Children.Add(AddPage()); }, "Main");
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(add, System.Windows.Controls.Dock.Bottom);
            g.Children.Add(add);
            appList = new StackPanel();
            foreach (var a in C.pinned) appList.Children.Add(AppRow(a));
            if (C.pinned.Count == 0) appList.Children.Add(Label("No apps pinned yet. Open apps still show on the bar.", 13, muted));
            g.Children.Add(new ScrollViewer { Content = appList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return g;
        }

        UIElement AppRow(PinnedApp a)
        {
            var d = new DockPanel { Height = 42, Margin = new Thickness(0, 0, 8, 0) };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(tools, System.Windows.Controls.Dock.Right);
            int i = C.pinned.IndexOf(a);
            var up = Btn("\uE70E", () => MoveApp(a, -1), "Icon"); up.IsEnabled = i > 0; up.ToolTip = "Move left on the bar";
            var down = Btn("\uE70D", () => MoveApp(a, 1), "Icon"); down.IsEnabled = i < C.pinned.Count - 1; down.ToolTip = "Move right on the bar";
            var del = Btn("\uE711", () => { C.pinned.Remove(a); Changed(); RefreshApps(); }, "Icon"); del.ToolTip = "Remove from the bar";
            tools.Children.Add(up); tools.Children.Add(down); tools.Children.Add(del);
            d.Children.Add(tools);
            d.Children.Add(IconFor(a));
            d.Children.Add(Label(a.name, 13.5, text));
            return d;
        }

        /// <summary>Redraws the list without losing the scroll position.</summary>
        void RefreshApps()
        {
            appList.Children.Clear();
            foreach (var x in C.pinned) appList.Children.Add(AppRow(x));
        }

        void MoveApp(PinnedApp a, int by)
        {
            int i = C.pinned.IndexOf(a);
            C.pinned.RemoveAt(i); C.pinned.Insert(i + by, a);
            Changed(); RefreshApps();
        }

        static FrameworkElement IconFor(PinnedApp a)
        {
            var img = new Image { Source = Icons.Get(a.exe, a.appId), Width = 24, Height = 24, Margin = new Thickness(2, 0, 14, 0) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        UIElement AddPage()
        {
            var g = new DockPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var back = Btn("Back", () => ShowPage("Apps"), "Soft"); back.Margin = new Thickness(0, 0, 10, 0);
            top.Children.Add(back);
            var find = new TextBox { ToolTip = "Type to search your apps", VerticalContentAlignment = VerticalAlignment.Center, Height = 34 };
            var hint = Label("Search your apps", 12.5, muted); hint.Margin = new Thickness(11, 0, 0, 1); hint.IsHitTestVisible = false;
            var box = new Grid(); box.Children.Add(find); box.Children.Add(hint);
            find.TextChanged += (s, e) => hint.Visibility = find.Text == "" ? Visibility.Visible : Visibility.Hidden;
            top.Children.Add(box);
            DockPanel.SetDock(top, System.Windows.Controls.Dock.Top);
            g.Children.Add(top);

            var all = Installed().Where(a => !C.pinned.Any(p => Same(p.appId, a.appId))).ToList();
            var list = new StackPanel();
            Action fill = () =>
            {
                list.Children.Clear();
                var hits = all.Where(a => a.name.IndexOf(find.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0).Take(40).ToList();
                foreach (var a in hits)
                {
                    var app = a;
                    var r = new DockPanel();
                    r.Children.Add(IconFor(app)); r.Children.Add(Label(app.name, 13.5, text));
                    list.Children.Add(Btn(r, () => { C.pinned.Add(app); Changed(); ShowPage("Apps"); }, "Row"));
                }
                if (hits.Count == 0) list.Children.Add(Label("No app matches that name.", 13, muted));
            };
            find.TextChanged += (s, e) => fill();
            fill();
            g.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Dispatcher.BeginInvoke(new Action(() => find.Focus()), DispatcherPriority.Loaded);
            return g;
        }

        /// <summary>Everything in the Start menu's app list.</summary>
        static List<PinnedApp> Installed()
        {
            var found = new List<PinnedApp>();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
            {
                string id = i.Path, target = i.ExtendedProperty("System.Link.TargetParsingPath") as string;
                if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;   // web links in the Start menu
                bool program = target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target);
                if (target != null && target.Length > 0 && !program) continue;             // manuals and other documents
                found.Add(new PinnedApp { name = i.Name, appId = id, exe = program ? target : null });
            }
            return found.OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // ---- AI -------------------------------------------------------------------------------

        string aiSays = ""; bool aiFine = true, aiChecking, aiKeyOpen, aiAboutChanged;
        Action aiShow = () => { };          // refreshes the AI page that is open now

        bool Connected(string id) { return C.aiHelp && C.aiService == id && (id != "groq" || Ai.HasSavedKey || Ai.HasOtherKey); }
        void AiSay(string s, bool fine) { aiSays = s; aiFine = fine; aiShow(); }

        /// <summary>Only one answers at a time, so connecting one disconnects the other. Then it's asked something made up, to see that it works.</summary>
        void Connect(string id)
        {
            C.aiHelp = Ai.On = true; C.aiService = Ai.Service = id; aiKeyOpen = false;
            Changed(); SelfCheck();
        }
        void Disconnect() { C.aiHelp = Ai.On = false; Changed(); AiSay("Disconnected. Nothing leaves this PC.", true); }

        async void SelfCheck()
        {
            if (aiChecking) return;
            var id = C.aiService; var app = AiApp.Find(id); var name = app == null ? "Groq" : app.Name;
            aiChecking = true; AiSay("Checking " + name + " with a made-up task. This can take half a minute", true);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string problem = null;
            try { await Ai.Try(); } catch (AiError x) { problem = x.Message; }
            aiChecking = false;
            if (!Connected(id)) { if (C.aiHelp) SelfCheck(); else aiShow(); return; }       // another one was chosen meanwhile
            int seconds = Math.Max(1, (int)Math.Round(clock.Elapsed.TotalSeconds));
            AiSay(problem ?? name + " works. It answered in " + seconds + (seconds == 1 ? " second." : " seconds."), problem == null);
        }

        UIElement AiPage()
        {
            var p = new StackPanel();
            var head = new DockPanel { Height = 32 };
            var check = Btn("Self-check", SelfCheck, "Soft"); check.Padding = new Thickness(12, 4, 12, 6); check.FontSize = 12;
            DockPanel.SetDock(check, System.Windows.Controls.Dock.Right);
            head.Children.Add(check); head.Children.Add(Label("AI on this PC", 13.5, text, true));
            p.Children.Add(head);
            var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            p.Children.Add(chips);
            var state = Paragraph(""); state.Margin = new Thickness(0, 4, 0, 14);
            System.Windows.Automation.AutomationProperties.SetLiveSetting(state, System.Windows.Automation.AutomationLiveSetting.Polite);
            p.Children.Add(state);
            var key = KeyPart(); p.Children.Add(key);

            p.Children.Add(Label("About your work", 13.5, text, true));
            var why = Paragraph("Optional. A line about your project and tools makes the answers fit better."); why.Margin = new Thickness(0, 4, 0, 8);
            p.Children.Add(why);
            var about = new TextBox { Text = C.aiAbout, MaxLength = 300, Height = 54, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) };
            System.Windows.Automation.AutomationProperties.SetName(about, "About your work");
            about.TextChanged += (s, e) => { C.aiAbout = Ai.About = about.Text; aiAboutChanged = true; };
            about.LostFocus += (s, e) => { if (aiAboutChanged) { aiAboutChanged = false; Changed(); } };
            p.Children.Add(about);

            p.Children.Add(Label("What it does", 13.5, text, true));
            p.Children.Add(Paragraph("Right-click a note to break it into steps. Click the light bulb on the board to ask what to do first, or open the chat next to it and paste a conversation to find your tasks in it."));
            p.Children.Add(Label("What leaves this PC", 13.5, text, true));
            var leaves = Paragraph(""); leaves.Margin = new Thickness(0, 4, 0, 0); p.Children.Add(leaves);

            aiShow = () =>
            {
                int focus = chips.Children.Cast<FrameworkElement>().ToList().FindIndex(c => c.IsKeyboardFocusWithin);
                chips.Children.Clear();
                foreach (var app in AiApp.All)
                {
                    var a = app; bool on = Connected(a.Id), here = a.Program != null;
                    chips.Children.Add(Chip(a.Name, on, here || on, on ? "Disconnect" : here ? "Connect" : "Get it", () => { if (on) Disconnect(); else if (here) Connect(a.Id); else Browse(a.Site); }));
                }
                bool groq = Connected("groq"), hasKey = Ai.HasSavedKey || Ai.HasOtherKey;
                chips.Children.Add(Chip("Groq", groq, true, groq ? "Disconnect" : hasKey ? "Connect" : "Add key", () =>
                {
                    if (groq) Disconnect(); else if (hasKey) Connect("groq"); else { aiKeyOpen = !aiKeyOpen; aiShow(); }
                }));
                if (focus >= 0) chips.Children[focus].MoveFocus(new TraversalRequest(FocusNavigationDirection.First));     // the keyboard stays where it was
                key.Visibility = aiKeyOpen || groq ? Visibility.Visible : Visibility.Collapsed;
                var now = !C.aiHelp ? null : C.aiService == "groq" ? (groq ? "Groq" : null) : AiApp.Find(C.aiService) == null ? null : AiApp.Find(C.aiService).Name;
                check.Visibility = now != null ? Visibility.Visible : Visibility.Hidden; check.IsEnabled = !aiChecking;
                state.Text = aiSays != "" ? aiSays : now == null ? "Connect one to use AI on the board. These apps use the account you're already signed in to, so there's no key to add."
                           : now == "Groq" ? "Groq is connected, with your own key." : now + " is connected. It uses the account you're signed in to there, and counts toward its limits.";
                state.Foreground = aiFine ? muted : Theme.Solid(Color.FromRgb(0xFF, 0xC0, 0x5C));
                leaves.Text = (now == null ? "Nothing while none is connected. Once one is, and only when you ask, it gets" : "Only when you ask, and only to " + now + ":") +
                    " the text and tag of the note you break down, today's open notes with their tags, dates and due times, or the conversation you paste with the text of your open notes, plus what you wrote above." +
                    (now == "Antigravity" ? " Antigravity keeps each question in its history, and Google may use it to improve its products unless you turn that off there."
                    : now == null || now == "Groq" ? "" : " What happens to it there depends on your privacy settings in " + now + ".");
            };
            aiShow();
            return p;
        }

        /// <summary>A rounded strip with a name and one button, and a dot that lights up when it is connected.</summary>
        UIElement Chip(string name, bool on, bool here, string action, Action act)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(12, 0, 8, 0), Fill = Theme.Solid(Color.FromArgb(0x40, 255, 255, 255)) };
            if (on) dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
            row.Children.Add(dot);
            row.Children.Add(Label(name, 13, here ? text : muted));
            var b = Btn(action, act, "Soft"); b.FontSize = 12; b.Padding = new Thickness(11, 4, 11, 6); b.Margin = new Thickness(10, 3, 3, 3);
            System.Windows.Automation.AutomationProperties.SetName(b, action + " " + name);
            row.Children.Add(b);
            return new Border { Child = row, Background = card, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 8, 8) };
        }

        void Browse(string page) { try { System.Diagnostics.Process.Start(page); } catch (Exception) { AiSay("Open " + page + " in your browser.", false); } }

        /// <summary>Where a Groq key is added or removed.</summary>
        UIElement KeyPart()
        {
            var p = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
            p.Children.Add(Label("Your Groq key", 13.5, text, true));
            var note = Paragraph(""); note.Margin = new Thickness(0, 4, 0, 10);
            Action<string, bool> say = (s, good) => { note.Text = s; note.Foreground = good ? muted : Theme.Solid(Color.FromRgb(0xFF, 0xC0, 0x5C)); };
            var box = new PasswordBox { Style = (Style)Resources["Secret"], MaxLength = 300 };
            System.Windows.Automation.AutomationProperties.SetName(box, "Groq key");
            var row = new DockPanel();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            var forget = Btn("Remove", () => { }, "Soft"); forget.Margin = new Thickness(6, 0, 0, 0);
            Action show = () =>
            {
                forget.Visibility = Ai.HasSavedKey ? Visibility.Visible : Visibility.Collapsed;
                say(Ai.HasSavedKey ? "Saved on this PC, encrypted for your Windows account. Paste another one to replace it."
                    : Ai.HasOtherKey ? "Using the key from your .env file or environment. You don't need to add one here."
                    : "Paste your key here. Groq has a free plan, and each person uses their own key.", true);
            };
            forget.Click += (s, e) =>
            {
                try { Ai.ForgetKey(); } catch (Exception) { say("Couldn't remove the key. Delete groq.key next to the program.", false); return; }
                show(); aiKeyOpen = true;
                if (C.aiService == "groq" && !Ai.HasOtherKey) Disconnect(); else { Changed(); aiShow(); }
            };
            var save = Btn("Save", () => { }, "Main");
            save.Click += async (s, e) =>
            {
                var key = Ai.Clean(box.Password);
                if (key == null) { say("That doesn't look like a key. Copy all of it, starting with gsk_.", false); return; }
                save.IsEnabled = false; say("Checking the key with Groq", true);
                string problem = null;
                try { await Ai.Check(key); } catch (AiError x) { problem = x.Message; }
                save.IsEnabled = true;
                if (problem != null && problem.Contains("accept")) { say("Groq didn't accept this key, so it wasn't saved.", false); return; }
                try { Ai.SaveKey(key); } catch (Exception) { say("Couldn't save the key on this PC.", false); return; }
                box.Clear(); show();
                if (problem != null) { say("Saved, but not checked yet. " + problem, false); aiShow(); }
                else Connect("groq");
            };
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); e.Handled = true; } };
            buttons.Children.Add(save); buttons.Children.Add(forget);
            DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Right);
            row.Children.Add(buttons); row.Children.Add(box);
            p.Children.Add(note); p.Children.Add(row);
            var get = Btn("Get a key from Groq", () => Browse(Ai.KeyPage), "Soft");
            get.HorizontalAlignment = HorizontalAlignment.Left; get.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(get);
            show();
            return p;
        }

        static TextBlock Paragraph(string s) { return new TextBlock { Text = s, FontSize = 12.5, Foreground = muted, TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 4, 0, 18) }; }

        // ---- small builders -----------------------------------------------------------------

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        static Brush Paint(string hex) { return Theme.Solid(Theme.Parse(hex, "#000000")); }

        static TextBlock Label(string s, double size, Brush color, bool bold = false)
        {
            return new TextBlock { Text = s, FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        Button Btn(object content, Action act, string style)
        {
            var b = new Button { Content = content, Style = (Style)Resources[style] };
            b.Click += (s, e) => act();
            return b;
        }

        /// <summary>A label with controls on the right; the panel for those controls is in Tag.</summary>
        static Grid Row(string name)
        {
            var g = new Grid { Height = 42 };
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            g.Children.Add(Label(name, 13.5, text));
            g.Children.Add(right);
            g.Tag = right;
            return g;
        }

        UIElement SliderRow(string name, double min, double max, double value, double step, string unit, Action<double> set)
        {
            var g = Row(name);
            var show = Label(value + unit, 12.5, muted); show.Width = 48; show.TextAlignment = TextAlignment.Right;
            var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = 250, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step, VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += (o, e) => { show.Text = s.Value + unit; if (loading) return; set(s.Value); Changed(); };
            ((StackPanel)g.Tag).Children.Add(s); ((StackPanel)g.Tag).Children.Add(show);
            return g;
        }

        const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Focus'><Setter Property='Control.Template'><Setter.Value><ControlTemplate>
    <Rectangle Stroke='{DynamicResource Accent}' StrokeThickness='1.5' RadiusX='10' RadiusY='10' Margin='-1'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Base' TargetType='Button'>
    <Setter Property='Foreground' Value='#F1F6F4'/><Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='Transparent'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1.5' CornerRadius='10' Padding='{TemplateBinding Padding}'>
        <Border x:Name='H' CornerRadius='8' Margin='-1'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='#24FFFFFF'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.25'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Icon' TargetType='Button' BasedOn='{StaticResource Base}'>
    <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='12'/><Setter Property='Width' Value='32'/><Setter Property='Height' Value='32'/></Style>
  <Style x:Key='Card' TargetType='Button' BasedOn='{StaticResource Base}'>
    <Setter Property='Padding' Value='7,8,7,8'/><Setter Property='Margin' Value='3,0'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Background' Value='#0FFFFFFF'/></Style>
  <Style x:Key='CardOn' TargetType='Button' BasedOn='{StaticResource Card}'><Setter Property='BorderBrush' Value='{DynamicResource Accent}'/></Style>
  <Style x:Key='Dot' TargetType='Button' BasedOn='{StaticResource Base}'><Setter Property='Width' Value='28'/><Setter Property='Height' Value='28'/></Style>
  <Style x:Key='DotOn' TargetType='Button' BasedOn='{StaticResource Dot}'><Setter Property='BorderBrush' Value='#F1F6F4'/></Style>
  <Style x:Key='Soft' TargetType='Button' BasedOn='{StaticResource Base}'><Setter Property='Background' Value='#14FFFFFF'/><Setter Property='Padding' Value='14,7,14,8'/></Style>
  <Style x:Key='Main' TargetType='Button' BasedOn='{StaticResource Base}'>
    <Setter Property='Padding' Value='16,8,16,9'/><Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='{DynamicResource Accent}'/></Style>
  <Style x:Key='Row' TargetType='Button' BasedOn='{StaticResource Base}'>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Padding' Value='6,7'/><Setter Property='Margin' Value='0,0,8,0'/></Style>

  <Style TargetType='RadioButton'>
    <Setter Property='Foreground' Value='#A9B8B3'/><Setter Property='Padding' Value='20,5,20,7'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
      <Border x:Name='B' Background='Transparent' CornerRadius='14' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='#F1F6F4'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='#24FFFFFF'/><Setter Property='Foreground' Value='#F1F6F4'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='CheckBox'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Grid Background='Transparent'><ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Left'/>
        <Border x:Name='T' Width='40' Height='22' CornerRadius='11' Background='#26FFFFFF' HorizontalAlignment='Right' VerticalAlignment='Center'>
          <Ellipse x:Name='K' Width='16' Height='16' Fill='#A9B8B3' HorizontalAlignment='Left' Margin='3,0'/></Border></Grid>
      <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'>
        <Setter TargetName='T' Property='Background' Value='{DynamicResource Accent}'/><Setter TargetName='K' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='K' Property='Fill' Value='#101917'/>
      </Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style x:Key='Secret' TargetType='PasswordBox'>
    <Setter Property='Foreground' Value='#F1F6F4'/><Setter Property='CaretBrush' Value='#F1F6F4'/><Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='PasswordBox'>
      <Border x:Name='B' Background='#14FFFFFF' BorderBrush='#26FFFFFF' BorderThickness='1' CornerRadius='8' Padding='9,4,9,5'><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Foreground' Value='#F1F6F4'/><Setter Property='CaretBrush' Value='#F1F6F4'/><Setter Property='FontSize' Value='12.5'/><Setter Property='VerticalAlignment' Value='Center'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='B' Background='#14FFFFFF' BorderBrush='#26FFFFFF' BorderThickness='1' CornerRadius='8' Padding='7,4,7,5'><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='Slider'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
      <Grid Height='24' Background='Transparent'><Border Height='4' CornerRadius='2' Background='#26FFFFFF' VerticalAlignment='Center'/>
        <Track x:Name='PART_Track'>
          <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
            <Grid Background='Transparent'><Border Height='4' CornerRadius='2' Background='{DynamicResource Accent}' VerticalAlignment='Center'/></Grid></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
          <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Width='16' Height='16' Fill='#F1F6F4'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        </Track></Grid></ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='#40FFFFFF' CornerRadius='3' Margin='1,0'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ToolTip'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
      <Border Background='#FF1C2624' BorderBrush='#33FFFFFF' BorderThickness='1' CornerRadius='8' Padding='9,4,9,5'><ContentPresenter TextElement.Foreground='#F1F6F4' TextElement.FontSize='12'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
