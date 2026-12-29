using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BubbleBar
{
    /// <summary>Today's board: a dotted pinboard above the bar, where every task is a sticky note that can be moved around.</summary>
    class Board : Window
    {
        const double W = 148, H = 122, StepX = 159, StepY = 133;       // a note, and the distance between tidy notes
        const double Wide = 4 * StepX + W, Pad = 22, Room = 26;        // Room is the space around the board for its shadow
        const double Top0 = 8;                                         // the first row starts lower, so its pins fit

        static readonly Color inkColor = Color.FromRgb(0x17, 0x20, 0x1E);
        static readonly Brush ink = Theme.Solid(inkColor), inkSoft = Theme.Solid(Color.FromArgb(0xB4, 0x17, 0x20, 0x1E)), stampInk = Theme.Solid(Color.FromRgb(0x0B, 0x55, 0x3E));
        static readonly FontFamily code = new FontFamily("Cascadia Mono, Consolas");
        static readonly FontFamily icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        static readonly Random rnd = new Random();
        static string draft = "";                                      // a half-typed task survives closing the board

        readonly Notes notes;
        readonly Dictionary<Note, Grid> shown = new Dictionary<Note, Grid>();
        readonly DispatcherTimer messageOver = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        Theme t;
        Canvas area;
        TextBlock score, empty;
        StackPanel message;
        TextBox input;
        Kind tag = Kind.All[0], picked = Kind.All[0];      // for the next note: a click stays picked, a typed #word is for one note only
        readonly Dictionary<Kind, RadioButton> chipOf = new Dictionary<Kind, RadioButton>();
        Action finishEdit;          // saves the note being edited, if any
        double areaHeight = 2 * StepY + H + Top0;
        bool closing;
        int top;
        double homeMiddle, homeBottom;         // where the board belongs when it has not been moved

        public Board(Theme theme, Notes list)
        {
            notes = list;
            Title = "Today's board";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            SizeToContent = SizeToContent.WidthAndHeight;
            ToolTipService.SetInitialShowDelay(this, 500);
            messageOver.Tick += (s, e) => ClearMessage();

            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW));
            };
            Loaded += (s, e) =>
            {
                ShowActivated = false;      // only the first time; coming back after a full-screen app must not take the keyboard
                var rise = new TranslateTransform(0, 16);
                ((UIElement)Content).RenderTransform = rise;
                Theme.To(rise, TranslateTransform.YProperty, 0, 260);
                ((UIElement)Content).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
                input.Focus(); input.CaretIndex = input.Text.Length;
            };
            Closing += (s, e) => { closing = true; messageOver.Stop(); EndEdit(); };
            Deactivated += (s, e) => { EndEdit(); if (!closing && !notes.KeepOpen) Close(); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            Restyle(theme);
        }

        /// <summary>Puts the board just above the bar, over its bubble, or where the user dragged it. All in window units.</summary>
        public void Place(double middle, double bottom)
        {
            homeMiddle = middle; homeBottom = bottom;
            // On a small screen the board gets shorter instead of running off the top.
            double chrome = Pad * 2 + 172;
            double fit = Math.Max(H + Top0, Math.Min(2 * StepY + H + Top0, bottom - 12 - chrome));
            if (Math.Abs(fit - areaHeight) > 1) { areaHeight = fit; Restyle(t); }
            UpdateLayout();
            var c = (FrameworkElement)Content;
            c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = c.DesiredSize.Width, h = c.DesiredSize.Height;
            var spot = notes.BoardSpot;
            if (spot != null) { MoveTo(OnScreen(spot.Value, w, h)); return; }
            MoveTo(new Point(Math.Max(8 - Room, Math.Min(SystemParameters.PrimaryScreenWidth - w + Room - 8, middle - w / 2)), bottom - h + Room));
        }

        void MoveTo(Point p) { Left = p.X; Top = p.Y; }

        /// <summary>Keeps the whole board on the screens there are now, also after one has been unplugged.</summary>
        static Point OnScreen(Point p, double w, double h)
        {
            double x = SystemParameters.VirtualScreenLeft - Room, y = SystemParameters.VirtualScreenTop - Room;
            return new Point(Math.Max(x, Math.Min(x + SystemParameters.VirtualScreenWidth + 2 * Room - w, p.X)),
                             Math.Max(y, Math.Min(y + SystemParameters.VirtualScreenHeight + 2 * Room - h, p.Y)));
        }

        /// <summary>Any empty part of the board drags the window. Notes, buttons and text boxes keep their own clicks.</summary>
        void DragBoard(MouseButtonEventArgs e)
        {
            EndEdit();
            if (e.ButtonState != MouseButtonState.Pressed) return;
            var from = new Point(Left, Top);
            DragMove();                 // returns when the button is let go
            if (closing || (new Point(Left, Top) - from).Length < 1) return;
            var to = OnScreen(new Point(Left, Top), ActualWidth, ActualHeight);
            MoveTo(to);
            notes.BoardSpot = to;
        }

        void GoHome()
        {
            if (notes.BoardSpot == null) return;
            notes.BoardSpot = null;
            Place(homeMiddle, homeBottom);
        }

        // ---- the frame around the notes ------------------------------------------------

        public void Restyle(Theme theme)
        {
            EndEdit();
            t = theme;
            Resources = t.MenuStyles();
            Resources["Ink"] = t.Text; Resources["Muted"] = t.Muted; Resources["Hover"] = t.Hover; Resources["Accent"] = t.Accent;
            Resources["OnAccent"] = 0.299 * t.AccentColor.R + 0.587 * t.AccentColor.G + 0.114 * t.AccentColor.B > 140 ? ink : Theme.Solid(Colors.White);
            Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Styles));

            var all = new StackPanel { Width = Wide };
            all.Children.Add(Header());
            all.Children.Add(Pinboard());
            all.Children.Add(Composer());
            var card = t.Card(all, new Thickness(Pad), 24, Room);
            card.MouseLeftButtonDown += (s, e) => DragBoard(e);
            Content = card;
            DrawNotes();
        }

        UIElement Header()
        {
            // Reaches the board's own edges, so the whole top strip can be grabbed.
            var g = new Grid { Height = 40 + Pad, Margin = new Thickness(-Pad, -Pad, -Pad, 14), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
            g.Children.Add(new Border { Width = 38, Height = 4, CornerRadius = new CornerRadius(2), Background = t.Dim, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 9, 0, 0), IsHitTestVisible = false });
            g.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { e.Handled = true; GoHome(); } };
            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Pad, Pad, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent,
                                        ToolTip = "Drag to move the board. Double-click to put it back above the bar" };
            var title = t.Label(21, t.Text, true); title.Text = "Today"; title.Margin = new Thickness(2, 0, 12, 2);
            var date = t.Label(13, t.Muted); date.Text = DateTime.Now.ToString("dddd, d MMMM"); date.Margin = new Thickness(0, 4, 16, 0);
            message = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            left.Children.Add(title); left.Children.Add(date); left.Children.Add(message);
            g.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, Pad, Pad, 0), Cursor = Cursors.Arrow };
            score = t.Label(13, t.Text, true); score.Margin = new Thickness(0, 0, 12, 0);
            right.Children.Add(score);
            right.Children.Add(IconButton("\uF0E2", "Tidy up the notes", TidyUp));
            var keep = new ToggleButton { Style = (Style)FindResource("Keep"), Content = "\uE718", IsChecked = notes.KeepOpen, ToolTip = "Keep the board open while you work" };
            AutomationProperties.SetName(keep, "Keep the board open");
            keep.Click += (s, e) => notes.KeepOpen = keep.IsChecked == true;
            right.Children.Add(keep);
            right.Children.Add(IconButton("\uE8BB", "Close", Close));
            g.Children.Add(right);
            return g;
        }

        Button IconButton(string glyph, string name, Action act)
        {
            var b = new Button { Style = (Style)FindResource("Icon"), Content = glyph, ToolTip = name };
            AutomationProperties.SetName(b, name);
            b.Click += (s, e) => act();
            return b;
        }

        UIElement Pinboard()
        {
            var dot = new GeometryDrawing(t.Dim, null, new EllipseGeometry(new Point(10, 10), 0.9, 0.9));
            var dots = new DrawingBrush(dot) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 20, 20), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 20, 20), ViewboxUnits = BrushMappingMode.Absolute, Opacity = 0.55 };
            dots.Freeze();
            var g = new Grid { Height = areaHeight };
            g.Children.Add(new Rectangle { Fill = dots, Margin = new Thickness(-Pad, -6, -Pad, -6), IsHitTestVisible = false });
            empty = t.Label(15, t.Muted); empty.TextAlignment = TextAlignment.Center; empty.HorizontalAlignment = HorizontalAlignment.Center; empty.LineHeight = 24;
            empty.Text = "The board is clear.\nWrite a task below and press Enter to pin it here.";
            g.Children.Add(empty);
            area = new Canvas();
            g.Children.Add(area);
            return g;
        }

        UIElement Composer()
        {
            var box = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var k in Kind.All)
            {
                var me = k;
                var c = new StackPanel { Orientation = Orientation.Horizontal };
                c.Children.Add(new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(3), Background = Theme.Solid(k.Paper), BorderBrush = t.Hover, BorderThickness = new Thickness(1), Margin = new Thickness(0, 1, 7, 0) });
                c.Children.Add(new TextBlock { Text = "#" + k.Name, FontFamily = code, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                var r = new RadioButton { Content = c, GroupName = "tag", IsChecked = k == tag, Style = (Style)FindResource("Chip") };
                AutomationProperties.SetName(r, k.Name);
                r.Checked += (s, e) => tag = me;
                r.Click += (s, e) => { picked = me; input.Focus(); };
                chipOf[k] = r;
                chips.Children.Add(r);
            }
            box.Children.Add(chips);

            var line = new DockPanel();
            var pin = new Button { Content = "Pin it", Style = (Style)FindResource("Main"), Margin = new Thickness(10, 0, 0, 0) };
            pin.Click += (s, e) => AddNote();
            DockPanel.SetDock(pin, System.Windows.Controls.Dock.Right);
            line.Children.Add(pin);
            input = new TextBox { Style = (Style)FindResource("Line"), MaxLength = 140, Text = draft };
            AutomationProperties.SetName(input, "New task");
            var hint = t.Label(13.5, t.Muted); hint.Text = "What needs doing? For example: login redirect loops #bug";
            hint.Margin = new Thickness(15, 0, 0, 1); hint.IsHitTestVisible = false;
            hint.Visibility = draft == "" ? Visibility.Visible : Visibility.Hidden;
            input.TextChanged += (s, e) =>
            {
                draft = input.Text;
                hint.Visibility = draft == "" ? Visibility.Visible : Visibility.Hidden;
                var typed = Kind.In(draft);
                chipOf[typed ?? picked].IsChecked = true;
            };
            input.KeyDown += (s, e) => { if (e.Key == Key.Enter) { AddNote(); e.Handled = true; } };
            var cell = new Grid(); cell.Children.Add(input); cell.Children.Add(hint);
            line.Children.Add(cell);
            box.Children.Add(line);
            return box;
        }

        void UpdateScore()
        {
            int all = notes.All.Count, done = notes.DoneCount;
            score.Text = all == 0 ? "" : done == all ? "All shipped" : done + " of " + all + " shipped";
            score.Foreground = all > 0 && done == all ? t.Accent : t.Text;
            empty.Visibility = all == 0 ? Visibility.Visible : Visibility.Hidden;
        }

        // ---- short messages next to the date --------------------------------------------

        void Say(string text, Brush color, string action = null, Action act = null)
        {
            ClearMessage();
            var words = t.Label(13, color); words.Text = text;
            message.Children.Add(words);
            if (act != null)
            {
                var b = new Button { Content = action, Style = (Style)FindResource("Link"), Margin = new Thickness(4, 0, 0, 0) };
                b.Click += (s, e) => { ClearMessage(); act(); };
                message.Children.Add(b);
            }
            messageOver.Start();
        }
        void ClearMessage() { messageOver.Stop(); message.Children.Clear(); }

        void Save()
        {
            notes.Save();
            UpdateScore();
            if (!notes.IsSaved) Say("Couldn't save. Is notes.json open somewhere else?", t.Warm);
        }

        // ---- changing the notes -----------------------------------------------------------

        void AddNote()
        {
            var text = Kind.Strip(input.Text);
            if (text == "") return;
            var spot = FreeSpot();
            var n = new Note { text = text, tag = tag.Name, created = Notes.Today, x = spot.X + rnd.Next(-3, 4), y = spot.Y + rnd.Next(-3, 4), tilt = Crooked() };
            notes.All.Add(n);
            input.Text = "";
            Save();
            DropIn(ShowNote(n));
        }

        void ToggleDone(Note n)
        {
            n.shipped = n.Done ? "" : Notes.Today;
            Save();
            Refresh(n, n.Done);
        }

        void Remove(Note n)
        {
            int at = notes.All.IndexOf(n);
            if (at < 0) return;
            notes.All.RemoveAt(at);
            area.Children.Remove(shown[n]); shown.Remove(n);
            Save();
            if (notes.IsSaved) Say("Note taken down.", t.Muted, "Undo", () =>
            {
                notes.All.Insert(Math.Min(at, notes.All.Count), n);
                Save();
                DrawNotes();
            });
            input.Focus();
        }

        /// <summary>Lines the notes up, open ones first.</summary>
        void TidyUp()
        {
            EndEdit();
            int i = 0;
            foreach (var n in notes.All.OrderBy(n => n.Done).ThenBy(n => Array.IndexOf(Kind.All, Kind.Of(n))).ToList())
            {
                var p = Slot(i++);
                var el = shown[n];
                double fromX = Canvas.GetLeft(el), fromY = Canvas.GetTop(el);
                n.x = p.X; n.y = p.Y;
                Panel.SetZIndex(el, i);
                PutAt(el, n);
                Glide(el, Canvas.LeftProperty, fromX); Glide(el, Canvas.TopProperty, fromY);
            }
            top = i;
            notes.All.Sort((a, b) => Panel.GetZIndex(shown[a]).CompareTo(Panel.GetZIndex(shown[b])));
            Save();
        }

        /// <summary>Moves something to where it already is, from where it was. The animation then lets go, so it can be dragged.</summary>
        static void Glide(UIElement el, DependencyProperty p, double from)
        {
            el.BeginAnimation(p, new DoubleAnimation(from, (double)el.GetValue(p), TimeSpan.FromMilliseconds(380)) { FillBehavior = FillBehavior.Stop, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        }

        static double Crooked() { return Math.Round((rnd.Next(2) == 0 ? -1 : 1) * (0.8 + rnd.NextDouble() * 1.8), 1); }

        int Rows { get { return Math.Max(1, (int)((areaHeight - Top0 + StepY - H) / StepY)); } }

        /// <summary>The i-th tidy place. When the board is full, the next notes overlap the first ones a little.</summary>
        Point Slot(int i)
        {
            int full = 5 * Rows, layer = i / full; i %= full;
            return new Point(i % 5 * StepX + layer * 12, i / 5 * StepY + Top0 + layer * 12);
        }

        Point FreeSpot()
        {
            for (int i = 0; i < 5 * Rows; i++)
            {
                var p = Slot(i);
                if (!notes.All.Any(n => Math.Abs(n.x - p.X) < W * 0.7 && Math.Abs(n.y - p.Y) < H * 0.7)) return p;
            }
            return Slot(notes.All.Count);
        }

        // ---- one note ------------------------------------------------------------------------

        void DrawNotes()
        {
            area.Children.Clear(); shown.Clear(); top = 0;
            foreach (var n in notes.All) ShowNote(n);
            UpdateScore();
        }

        Grid ShowNote(Note n)
        {
            var el = Paper(n);
            Panel.SetZIndex(el, ++top);
            PutAt(el, n);
            area.Children.Add(el);
            shown[n] = el;
            return el;
        }

        /// <summary>Draws a changed note again in the same place, and keeps the keyboard on it.</summary>
        void Refresh(Note n, bool stamp = false)
        {
            Grid old;
            if (!shown.TryGetValue(n, out old)) return;
            bool had = old.IsKeyboardFocusWithin;
            int z = Panel.GetZIndex(old), at = area.Children.IndexOf(old);
            var el = Paper(n, stamp);
            Panel.SetZIndex(el, z);
            PutAt(el, n);
            area.Children.RemoveAt(at); area.Children.Insert(at, el);
            shown[n] = el;
            if (had) el.Focus();
        }

        /// <summary>Always fully on the board, also when it was larger the last time.</summary>
        void PutAt(UIElement el, Note n)
        {
            Canvas.SetLeft(el, Math.Max(0, Math.Min(Wide - W, n.x)));
            Canvas.SetTop(el, Math.Max(Top0 - 4, Math.Min(areaHeight - H, n.y)));
        }

        static Transform[] Motion(Grid el) { return ((TransformGroup)el.RenderTransform).Children.ToArray(); }

        static void DropIn(Grid el)
        {
            var m = Motion(el);
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
                m[0].BeginAnimation(p, new DoubleAnimation(1.35, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } });
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        }

        Grid Paper(Note n, bool stamp = false)
        {
            var kind = Kind.Of(n);
            var size = new ScaleTransform(1, 1); var turn = new RotateTransform(n.tilt);
            var both = new TransformGroup(); both.Children.Add(size); both.Children.Add(turn);
            var el = new Grid
            {
                Width = W, Height = H, Focusable = true, Cursor = Cursors.Hand, FocusVisualStyle = (Style)FindResource("NoteFocus"),
                RenderTransformOrigin = new Point(0.5, 0.04), RenderTransform = both       // it swings from its pin
            };
            AutomationProperties.SetName(el, (n.Done ? "Shipped: " : "To do: ") + n.text);

            // Paper with its corner folded up, like the icon on the bar.
            const string sheet = "M8,0 H140 A8,8 0 0 1 148,8 V100 L126,122 H8 A8,8 0 0 1 0,114 V8 A8,8 0 0 1 8,0 Z";
            var shape = Geometry.Parse(sheet);
            for (int i = 1; i <= 3; i++) el.Children.Add(new Path { Data = shape, Fill = Theme.Solid(Color.FromArgb(0x20, 0, 0, 0)), RenderTransform = new TranslateTransform(0, i * 1.6), IsHitTestVisible = false });
            el.Children.Add(new Path { Data = shape, Fill = Theme.Solid(n.Done ? Fade(kind.Paper) : kind.Paper) });
            el.Children.Add(new Path { Data = Geometry.Parse("M148,100 H132 A6,6 0 0 0 126,106 V122 Z"), Fill = Theme.Solid(Color.FromArgb(0x30, 0, 0, 0)), IsHitTestVisible = false });

            var inside = new Grid { Margin = new Thickness(12, 9, 10, 8) };
            inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            inside.RowDefinitions.Add(new RowDefinition());
            inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            inside.Children.Add(new TextBlock { Text = "#" + kind.Name, FontFamily = code, FontSize = 11, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center });

            var remove = new Button { Style = (Style)FindResource("NoteIcon"), Content = "\uE711", ToolTip = "Take down", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -4, 0), Opacity = 0 };
            AutomationProperties.SetName(remove, "Take down");
            remove.Click += (s, e) => Remove(n);
            inside.Children.Add(remove);

            var words = new TextBlock
            {
                Text = n.text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = n.Done ? inkSoft : ink,
                FontSize = n.text.Length > 44 ? 12 : 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0)
            };
            if (n.Done) words.TextDecorations = TextDecorations.Strikethrough;
            if (n.text.Length > 50) words.ToolTip = new ToolTip { Content = new TextBlock { Text = n.text, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 } };
            Grid.SetRow(words, 1); inside.Children.Add(words);

            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            var check = new ToggleButton { Style = (Style)FindResource("Check"), IsChecked = n.Done, ToolTip = n.Done ? "Not done after all" : "Ship it" };
            AutomationProperties.SetName(check, "Done");
            check.Click += (s, e) => ToggleDone(n);
            foot.Children.Add(check);
            var since = n.Done ? null : Notes.Since(n);
            if (since != null) foot.Children.Add(new TextBlock { Text = since, FontSize = 11.5, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 1) });
            Grid.SetRow(foot, 2); inside.Children.Add(foot);
            el.Children.Add(inside);

            if (n.Done) el.Children.Add(Stamp(stamp));
            el.Children.Add(Pin());

            Action<bool> near = on =>
            {
                Theme.To(remove, OpacityProperty, on ? 1 : 0, 120);
                Theme.To(turn, RotateTransform.AngleProperty, on ? 0 : n.tilt, on ? 160 : 420, !on);
                Theme.To(size, ScaleTransform.ScaleXProperty, on ? 1.03 : 1); Theme.To(size, ScaleTransform.ScaleYProperty, on ? 1.03 : 1);
            };
            el.MouseEnter += (s, e) => near(true);
            el.MouseLeave += (s, e) => near(false);
            el.IsKeyboardFocusWithinChanged += (s, e) => { if (!el.IsMouseOver) near(el.IsKeyboardFocusWithin); };

            Drag(el, n, () => Edit(n, inside, words));
            el.KeyDown += (s, e) =>
            {
                if (e.OriginalSource != el) return;      // a button or the text box inside has the keyboard
                if (e.Key == Key.Space) ToggleDone(n);
                else if (e.Key == Key.Enter || e.Key == Key.F2) Edit(n, inside, words);
                else if (e.Key == Key.Delete) Remove(n);
                else return;
                e.Handled = true;
            };
            el.MouseRightButtonUp += (s, e) => { e.Handled = true; OpenMenu(el, n, () => Edit(n, inside, words)); };
            return el;
        }

        /// <summary>Finished paper is paler: halfway to the board's own color would be muddy, so it goes grey instead.</summary>
        static Color Fade(Color c)
        {
            Func<byte, byte> f = v => (byte)(v * 0.45 + 0xB8 * 0.55);
            return Color.FromRgb(f(c.R), f(c.G), f(c.B));
        }

        UIElement Pin()
        {
            var g = new Grid { Width = 14, Height = 16, Margin = new Thickness(0, -6, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
            g.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = Theme.Solid(Color.FromArgb(0x50, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Bottom });
            g.Children.Add(new Ellipse { Width = 13, Height = 13, Fill = t.Warm, Stroke = Theme.Solid(Color.FromArgb(0x38, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Top });
            g.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = Theme.Solid(Color.FromArgb(0xC8, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 3, 0, 0) });
            return g;
        }

        static UIElement Stamp(bool now)
        {
            var size = new ScaleTransform(1, 1);
            var move = new TransformGroup(); move.Children.Add(size); move.Children.Add(new RotateTransform(-9));
            var s = new Border
            {
                BorderBrush = stampInk, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 1, 7, 3), Margin = new Thickness(0, 0, 25, 13),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = move,
                Child = new TextBlock { Text = "shipped", FontFamily = code, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = stampInk }
            };
            if (now)
            {
                foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
                    size.BeginAnimation(p, new DoubleAnimation(2.4, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
                s.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            }
            return s;
        }

        void Drag(Grid el, Note n, Action edit)
        {
            Point grip = new Point(), start = new Point();
            bool held = false, moved = false;
            el.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (e.ClickCount == 2) { edit(); return; }
                el.Focus();
                Panel.SetZIndex(el, ++top);
                start = e.GetPosition(area);
                grip = new Point(start.X - Canvas.GetLeft(el), start.Y - Canvas.GetTop(el));
                moved = false; held = el.CaptureMouse();
            };
            el.MouseMove += (s, e) =>
            {
                if (!held) return;
                var p = e.GetPosition(area);
                if (!moved && (p - start).Length < 4) return;
                moved = true;
                n.x = Math.Max(0, Math.Min(Wide - W, p.X - grip.X)); n.y = Math.Max(Top0 - 4, Math.Min(areaHeight - H, p.Y - grip.Y));
                PutAt(el, n);
            };
            el.MouseLeftButtonUp += (s, e) => { if (held) el.ReleaseMouseCapture(); };
            el.LostMouseCapture += (s, e) =>
            {
                if (!held) return;
                held = false;
                if (!moved) return;
                notes.All.Remove(n); notes.All.Add(n);      // the note moved last lies on top
                Save();
            };
        }

        void Edit(Note n, Grid inside, TextBlock words)
        {
            EndEdit();
            var box = new TextBox { Text = n.text, Style = (Style)FindResource("OnPaper"), MaxLength = 140, FontSize = words.FontSize, Margin = new Thickness(-5, 0, -3, 0) };
            AutomationProperties.SetName(box, "Task");
            Grid.SetRow(box, 1);
            words.Visibility = Visibility.Hidden;
            inside.Children.Add(box);
            Action<bool> end = keep =>
            {
                finishEdit = null;
                var text = Kind.Strip(box.Text);
                var typed = Kind.In(box.Text);
                if (keep && text != "" && (text != n.text || typed != null))
                {
                    n.text = text;
                    if (typed != null) n.tag = typed.Name;
                    Save();
                }
                Refresh(n);
            };
            finishEdit = () => end(true);
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                e.Handled = true;
                if (finishEdit != null) end(e.Key == Key.Enter);
            };
            box.LostKeyboardFocus += (s, e) => EndEdit();
            box.Focus(); box.SelectAll();
        }

        void EndEdit() { if (finishEdit != null) finishEdit(); }

        void OpenMenu(Grid el, Note n, Action edit)
        {
            EndEdit();
            var m = new ContextMenu { PlacementTarget = el, Placement = PlacementMode.MousePoint, Resources = Resources };
            Bar.Add(m, n.Done ? "Not done after all" : "Ship it", () => ToggleDone(n));
            Bar.Add(m, "Edit", () => Dispatcher.BeginInvoke(edit, DispatcherPriority.ContextIdle));     // after the menu has given the keyboard back
            m.Items.Add(new Separator());
            foreach (var k in Kind.All)
            {
                var kind = k;
                Bar.Add(m, "#" + k.Name, () => { n.tag = kind.Name; Save(); Refresh(n); }, Kind.Of(n) == k);
            }
            m.Items.Add(new Separator());
            Bar.Add(m, "Take down", () => Remove(n));
            m.IsOpen = true;
        }

        const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Focus'><Setter Property='Control.Template'><Setter.Value><ControlTemplate>
    <Rectangle Stroke='{DynamicResource Accent}' StrokeThickness='2' RadiusX='12' RadiusY='12' Margin='-2'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='NoteFocus'><Setter Property='Control.Template'><Setter.Value><ControlTemplate>
    <Rectangle Stroke='{DynamicResource Accent}' StrokeThickness='2' RadiusX='11' RadiusY='11' Margin='-4'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='InkFocus'><Setter Property='Control.Template'><Setter.Value><ControlTemplate>
    <Rectangle Stroke='#17201E' StrokeThickness='1.5' RadiusX='11' RadiusY='11' Margin='-2'/></ControlTemplate></Setter.Value></Setter></Style>

  <Style x:Key='Icon' TargetType='Button'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='13'/><Setter Property='Width' Value='34'/><Setter Property='Height' Value='34'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='Transparent' CornerRadius='10'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='NoteIcon' TargetType='Button' BasedOn='{StaticResource Icon}'>
    <Setter Property='Foreground' Value='#17201E'/><Setter Property='FontSize' Value='10'/><Setter Property='Width' Value='22'/><Setter Property='Height' Value='22'/>
    <Setter Property='FocusVisualStyle' Value='{StaticResource InkFocus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='Transparent' CornerRadius='11'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='#2617201E'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Keep' TargetType='ToggleButton'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='14'/><Setter Property='Width' Value='34'/><Setter Property='Height' Value='34'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
      <Border x:Name='B' Background='Transparent' CornerRadius='10'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Accent}'/><Setter Property='Foreground' Value='{DynamicResource OnAccent}'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Main' TargetType='Button'>
    <Setter Property='Foreground' Value='{DynamicResource OnAccent}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='FontSize' Value='13.5'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Height' Value='42'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='{DynamicResource Accent}' CornerRadius='12' Padding='20,0,20,2'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Opacity' Value='0.86'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Link' TargetType='Button'>
    <Setter Property='VerticalAlignment' Value='Center'/>
    <Setter Property='Foreground' Value='{DynamicResource Accent}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='FontSize' Value='13'/><Setter Property='FontWeight' Value='SemiBold'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='Transparent' CornerRadius='8' Padding='7,3,7,4'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Chip' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{DynamicResource Muted}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='Margin' Value='0,0,4,0'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
      <Border x:Name='B' Background='Transparent' CornerRadius='10' Padding='10,6,11,7'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Check' TargetType='ToggleButton'>
    <Setter Property='Width' Value='22'/><Setter Property='Height' Value='22'/><Setter Property='FocusVisualStyle' Value='{StaticResource InkFocus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
      <Grid Background='Transparent'><Ellipse x:Name='O' Width='19' Height='19' Stroke='#17201E' StrokeThickness='1.6' Fill='Transparent'/>
        <Path x:Name='V' Data='M6.5,11.5 L9.8,14.6 L15.6,8.2' Stroke='#17201E' StrokeThickness='1.8' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Opacity='0'/></Grid>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='V' Property='Opacity' Value='0.6'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='O' Property='Fill' Value='#17201E'/><Setter TargetName='V' Property='Stroke' Value='White'/><Setter TargetName='V' Property='Opacity' Value='1'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Line' TargetType='TextBox'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='CaretBrush' Value='{DynamicResource Ink}'/><Setter Property='FontSize' Value='13.5'/><Setter Property='Height' Value='42'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='B' Background='{DynamicResource Hover}' BorderBrush='Transparent' BorderThickness='1.5' CornerRadius='12' Padding='11,0,11,1'><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='OnPaper' TargetType='TextBox'>
    <Setter Property='Foreground' Value='#17201E'/><Setter Property='CaretBrush' Value='#17201E'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='TextWrapping' Value='Wrap'/><Setter Property='SelectionBrush' Value='#17201E'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border Background='#40FFFFFF' CornerRadius='6' Padding='3,1,1,1'><ScrollViewer x:Name='PART_ContentHost' VerticalScrollBarVisibility='Hidden'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
