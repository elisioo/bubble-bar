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
        TextBlock title, date, score, empty;
        StackPanel message;
        ToggleButton laterButton;
        Button whenButton;
        bool viewLater;             // showing the notes planned for later days instead of today's
        Grid usual;                 // the row above the text box: tags and Later
        DockPanel ai;               // takes that row's place while Groq is asked, and shows the answer
        System.Threading.CancellationTokenSource asking;
        bool plain;                 // the user said the day or time being typed is just words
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
            Closing += (s, e) => { closing = true; messageOver.Stop(); StopAsking(); EndEdit(); };
            Activated += (s, e) => notes.Seen();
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
            Resources = Look(t);

            var all = new StackPanel { Width = Wide };
            all.Children.Add(Header());
            all.Children.Add(Pinboard());
            all.Children.Add(Composer());
            var card = t.Card(all, new Thickness(Pad), 24, Room);
            card.MouseLeftButtonDown += (s, e) => DragBoard(e);
            Content = card;
            DrawNotes();
        }

        /// <summary>The buttons and text boxes in the bar's colors. The reminders use them too.</summary>
        public static ResourceDictionary Look(Theme t)
        {
            var r = t.MenuStyles();
            r["Ink"] = t.Text; r["Muted"] = t.Muted; r["Hover"] = t.Hover; r["Accent"] = t.Accent;
            r["OnAccent"] = 0.299 * t.AccentColor.R + 0.587 * t.AccentColor.G + 0.114 * t.AccentColor.B > 140 ? ink : Theme.Solid(Colors.White);
            r.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Styles));
            return r;
        }

        /// <summary>Shows changes made to the notes from outside the board.</summary>
        public void Redraw() { EndEdit(); DrawNotes(); }

        UIElement Header()
        {
            // Reaches the board's own edges, so the whole top strip can be grabbed.
            var g = new Grid { Height = 40 + Pad, Margin = new Thickness(-Pad, -Pad, -Pad, 14), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
            g.Children.Add(new Border { Width = 38, Height = 4, CornerRadius = new CornerRadius(2), Background = t.Dim, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 9, 0, 0), IsHitTestVisible = false });
            g.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { e.Handled = true; GoHome(); } };
            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Pad, Pad, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent,
                                        ToolTip = "Drag to move the board. Double-click to put it back above the bar" };
            title = t.Label(21, t.Text, true); title.Margin = new Thickness(2, 0, 12, 2);
            date = t.Label(13, t.Muted); date.Margin = new Thickness(0, 4, 16, 0);
            message = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            left.Children.Add(title); left.Children.Add(date); left.Children.Add(message);
            g.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, Pad, Pad, 0), Cursor = Cursors.Arrow };
            score = t.Label(13, t.Text, true); score.Margin = new Thickness(0, 0, 12, 0);
            right.Children.Add(score);
            var standup = new Button { Style = (Style)FindResource("Soft"), Content = "Copy standup", ToolTip = "Copies what you shipped and what's next, ready to paste", Margin = new Thickness(0, 0, 6, 0) };
            standup.Click += (s, e) => CopyStandup();
            right.Children.Add(standup);
            if (Ai.Ready) right.Children.Add(IconButton("\uEA80", "Ask AI what to do first", PlanDay));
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
            // On the right: what was understood from the words being typed, or else the way to the notes for later days.
            whenButton = new Button { Style = (Style)FindResource("When"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, ToolTip = "Click to keep these as ordinary words" };
            whenButton.Click += (s, e) => { plain = true; ShowWhen(); input.Focus(); };
            laterButton = new ToggleButton { Style = (Style)FindResource("View"), IsChecked = viewLater, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            laterButton.Click += (s, e) => { EndEdit(); viewLater = laterButton.IsChecked == true; DrawNotes(); };
            usual = new Grid(); usual.Children.Add(chips); usual.Children.Add(laterButton); usual.Children.Add(whenButton);
            StopAsking();
            ai = new DockPanel { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 0, 10) };
            var above = new Grid(); above.Children.Add(usual); above.Children.Add(ai);
            box.Children.Add(above);

            var line = new DockPanel();
            var pin = new Button { Content = "Pin it", Style = (Style)FindResource("Main"), Margin = new Thickness(10, 0, 0, 0) };
            pin.Click += (s, e) => AddNote();
            DockPanel.SetDock(pin, System.Windows.Controls.Dock.Right);
            line.Children.Add(pin);
            input = new TextBox { Style = (Style)FindResource("Line"), MaxLength = 140, Text = draft };
            AutomationProperties.SetName(input, "New task");
            var hint = t.Label(13.5, t.Muted); hint.Text = "What needs doing? For example: deploy to staging 3pm #ops";
            hint.Margin = new Thickness(15, 0, 0, 1); hint.IsHitTestVisible = false;
            hint.Visibility = draft == "" ? Visibility.Visible : Visibility.Hidden;
            input.TextChanged += (s, e) =>
            {
                draft = input.Text;
                hint.Visibility = draft == "" ? Visibility.Visible : Visibility.Hidden;
                var typed = Kind.In(draft);
                chipOf[typed ?? picked].IsChecked = true;
                if (draft.Trim() == "") plain = false; else if (asking == null) HideAi();
                ShowWhen();
            };
            input.KeyDown += (s, e) => { if (e.Key == Key.Enter) { AddNote(); e.Handled = true; } };
            var cell = new Grid(); cell.Children.Add(input); cell.Children.Add(hint);
            line.Children.Add(cell);
            box.Children.Add(line);
            ShowWhen();
            return box;
        }

        void UpdateScore()
        {
            int all = notes.BoardCount, done = notes.DoneCount, later = notes.All.Count - all;
            title.Text = viewLater ? "Later" : "Today";
            date.Text = viewLater ? "These come up on their day" : DateTime.Now.ToString("dddd, d MMMM");
            score.Text = viewLater || all == 0 ? "" : done == all ? "All shipped" : done + " of " + all + " shipped";
            score.Foreground = all > 0 && done == all ? t.Accent : t.Text;
            empty.Text = viewLater ? "Nothing is planned for later.\nAdd a day to a task, like \u201Ccall the client tomorrow\u201D."
                                   : "The board is clear.\nWrite a task below and press Enter to pin it here.";
            empty.Visibility = (viewLater ? later : all) == 0 ? Visibility.Visible : Visibility.Hidden;
            laterButton.Content = later == 0 ? "Later" : "Later  " + later;
            laterButton.IsChecked = viewLater;
        }

        // ---- days and times -------------------------------------------------------------

        When Typed(string text) { return plain ? null : When.Read(Kind.Strip(text), DateTime.Now); }

        void ShowWhen()
        {
            var w = Typed(input.Text);
            whenButton.Visibility = w == null ? Visibility.Collapsed : Visibility.Visible;
            laterButton.Visibility = w == null ? Visibility.Visible : Visibility.Hidden;
            if (w != null) whenButton.Content = w.Describe(DateTime.Now) + "  \u00D7";
        }

        /// <summary>Called every second or two while the bar is awake: keeps the times on the notes right.</summary>
        public void Tick() { foreach (var el in shown.Values) ((Action)el.Tag)(); }

        void CopyStandup()
        {
            EndEdit();
            var text = notes.Standup();
            if (text == null) { Say("Nothing to report yet.", t.Muted); return; }
            try { Clipboard.SetDataObject(text, true); Say("Copied. Paste it anywhere.", t.Accent); }
            catch (System.Runtime.InteropServices.ExternalException) { Say("The clipboard is busy. Try again.", t.Warm); }
        }

        // ---- help from an AI, when it is switched on ---------------------------------------

        void HideAi() { ai.Visibility = Visibility.Collapsed; usual.Visibility = Visibility.Visible; }
        void StopAsking() { if (asking != null) { asking.Cancel(); asking = null; } }

        /// <summary>Shows a line in place of the tags. The words are cut off when they don't fit, the buttons never are.</summary>
        void ShowAi(string text, Brush color, params KeyValuePair<string, Action>[] buttons)
        {
            ai.Children.Clear();
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var b in buttons)
            {
                var act = b.Value;
                var link = new Button { Content = b.Key, Style = (Style)FindResource("Link"), Margin = new Thickness(6, 0, 0, 0) };
                link.Click += (s, e) => { HideAi(); act(); };
                right.Children.Add(link);
            }
            var close = IconButton("\uE711", asking != null ? "Stop" : "Close this", () => { StopAsking(); HideAi(); });
            close.Height = 24; close.FontSize = 11; right.Children.Add(close);
            DockPanel.SetDock(right, System.Windows.Controls.Dock.Right);
            ai.Children.Add(right);
            var bulb = t.Glyph("\uEA80", 15, t.Accent); bulb.Margin = new Thickness(0, 0, 9, 0);
            ai.Children.Add(bulb);
            var words = t.Label(13.5, color); words.Text = text; words.ToolTip = text; words.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            ai.Children.Add(words);
            ai.Height = Math.Max(24, usual.DesiredSize.Height - 10);     // exactly the tags' height, so the board keeps its size
            usual.Visibility = Visibility.Hidden; ai.Visibility = Visibility.Visible;
        }
        static KeyValuePair<string, Action> Do(string name, Action act) { return new KeyValuePair<string, Action>(name, act); }

        /// <summary>Asks, and hands over the answer unless the user stopped it or closed the board in the meantime.</summary>
        async void AskAi<T>(string waiting, Func<System.Threading.CancellationToken, System.Threading.Tasks.Task<T>> ask, Action<T> use)
        {
            if (asking != null) return;
            EndEdit(); ClearMessage();
            var mine = asking = new System.Threading.CancellationTokenSource();
            ShowAi(waiting, t.Muted);
            try
            {
                var answer = await ask(mine.Token);
                if (asking != mine) return;
                asking = null;
                EndEdit(); HideAi();
                use(answer);
            }
            catch (AiError e)
            {
                if (asking != mine) return;
                asking = null;
                ShowAi(e.Message, t.Warm);
            }
        }

        static string Short(string text) { return text.Length <= 48 ? text : text.Substring(0, 47).TrimEnd() + "\u2026"; }

        /// <summary>Replaces a note with the steps it takes. The first one lands where the note was.</summary>
        void BreakDown(Note n)
        {
            if (!Ai.Ready || n.Done) return;
            var text = n.text;
            AskAi("Breaking down \u201C" + Short(text) + "\u201D", stop => Ai.BreakDown(text, Kind.Of(n).Name, stop), steps =>
            {
                int at = notes.All.IndexOf(n);
                if (at < 0 || n.Done || n.text != text) return;         // changed while the AI was thinking
                bool wasNow = n.now;
                var made = steps.Select(s => new Note { text = s.Text, tag = s.Tag, created = n.created, from = n.from, tilt = Crooked(), unplaced = true }).ToList();
                made[0].x = n.x; made[0].y = n.y; made[0].unplaced = false; made[0].now = wasNow; made[0].spent = n.spent;
                var last = made[made.Count - 1]; last.DueAt = n.DueAt; last.reminded = n.reminded;     // done by then means all of it
                notes.All.RemoveAt(at); notes.All.InsertRange(at, made);
                Save(); DrawNotes();
                foreach (var m in made) if (shown.ContainsKey(m)) DropIn(shown[m]);
                ShowAi("\u201C" + Short(text) + "\u201D is now " + made.Count + " steps.", t.Text, Do("Undo", () =>
                {
                    EndEdit();
                    int back = notes.All.FindIndex(made.Contains);
                    notes.All.RemoveAll(m => made.Contains(m) && !m.Done);
                    n.now = wasNow && notes.Now == null;
                    notes.All.Insert(back < 0 ? notes.All.Count : Math.Min(back, notes.All.Count), n);
                    Save(); DrawNotes();
                }));
            });
        }

        /// <summary>Lines today's notes up in the order to do them, and suggests the first one.</summary>
        void PlanDay()
        {
            EndEdit();
            var open = notes.All.Where(n => !Notes.IsLater(n) && !n.Done).Take(40).ToList();
            if (open.Count < 2) { Say("Pin at least two tasks first.", t.Muted); return; }
            AskAi("Looking at your " + open.Count + " open tasks", stop => Ai.Plan(open, stop), plan =>
            {
                var order = plan.Order.Where(n => notes.All.Contains(n) && !n.Done && !Notes.IsLater(n)).ToList();
                if (order.Count == 0) return;
                if (viewLater) { viewLater = false; DrawNotes(); }
                var pile = notes.All.ToList();
                var before = shown.Keys.ToDictionary(n => n, n => new Point(n.x, n.y));
                LineUp(order.Concat(shown.Keys.Where(n => !order.Contains(n)).OrderBy(n => n.Done)).ToList());
                var first = order[0];
                var buttons = new List<KeyValuePair<string, Action>>();
                if (!first.now) buttons.Add(Do("Start it", () => { if (notes.All.Contains(first) && !first.now && !first.Done) Work(first); }));
                buttons.Add(Do("Undo", () =>
                {
                    EndEdit();
                    foreach (var b in before) { b.Key.x = b.Value.X; b.Key.y = b.Value.Y; }
                    var back = pile.Where(notes.All.Contains).Concat(notes.All.Where(n => !pile.Contains(n))).ToList();
                    notes.All.Clear(); notes.All.AddRange(back);
                    Save(); DrawNotes();
                }));
                ShowAi((first.now ? "Keep going with \u201C" : "Start with \u201C") + Short(first.text) + "\u201D" + (plan.Why == "" ? "" : ": " + plan.Why), t.Text, buttons.ToArray());
            });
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
            AfterSave();
        }
        void AfterSave()
        {
            UpdateScore();
            if (!notes.IsSaved) Say("Couldn't save notes.json", t.Warm);
        }

        // ---- changing the notes -----------------------------------------------------------

        void AddNote()
        {
            var text = Kind.Strip(input.Text);
            if (text == "") return;
            var when = Typed(input.Text);
            var n = new Note { text = when == null ? text : when.Rest, tag = tag.Name, created = Notes.Today, tilt = Crooked() };
            if (when != null) when.PutOn(n, DateTime.Now);
            bool later = Notes.IsLater(n);
            if (viewLater && !later) { viewLater = false; DrawNotes(); }
            Settle(n);
            notes.All.Add(n);
            input.Text = "";
            Save();
            if (later == viewLater) DropIn(ShowNote(n));
            else if (notes.IsSaved) Say("Planned for " + When.DayName(when.Day.Value, DateTime.Now, false) + ".", t.Muted);
        }

        void ToggleDone(Note n)
        {
            n.shipped = n.Done ? "" : Notes.Today;
            if (n.Done) { n.now = false; n.from = ""; }
            Save();
            if (viewLater) DrawNotes(); else Refresh(n, n.Done);
        }

        void Work(Note n)
        {
            var before = notes.Now;
            notes.Work(n, !n.now);
            AfterSave();
            if (viewLater) { viewLater = false; DrawNotes(); return; }
            if (before != null && before != n) Refresh(before);
            Refresh(n);
        }

        /// <summary>Moves a note between today's board and the ones for later.</summary>
        void PutOff(Note n)
        {
            if (Notes.IsLater(n)) Notes.BringUp(n); else Notes.PutOff(n, DateTime.Now);
            Save();
            DrawNotes();
            if (notes.IsSaved) Say(Notes.IsLater(n) ? "Moved to tomorrow." : "Moved to today.", t.Muted);
        }

        void Remove(Note n)
        {
            int at = notes.All.IndexOf(n);
            if (at < 0) return;
            notes.All.RemoveAt(at);
            area.Children.Remove(shown[n]); shown.Remove(n);
            var kept = n.Done ? notes.Remember(n) : null;       // finished work still counts for the standup
            Save();
            if (notes.IsSaved) Say("Note taken down.", t.Muted, "Undo", () =>
            {
                if (kept != null) notes.Forget(kept);
                if (notes.Now != null) n.now = false;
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
            LineUp(shown.Keys.OrderBy(n => n.Done).ThenBy(n => !n.now).ThenBy(n => n.from).ThenBy(n => n.DueAt ?? DateTime.MaxValue).ThenBy(n => Array.IndexOf(Kind.All, Kind.Of(n))).ToList());
        }

        void LineUp(List<Note> inOrder)
        {
            int i = 0;
            foreach (var n in inOrder)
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
            var order = shown.Keys.OrderBy(n => Panel.GetZIndex(shown[n])).ToList();
            notes.All.RemoveAll(shown.ContainsKey); notes.All.AddRange(order);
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

        /// <summary>Finds a note its first place among the others it is shown with.</summary>
        void Settle(Note n)
        {
            var spot = FreeSpot(n);
            n.x = spot.X + rnd.Next(-3, 4); n.y = spot.Y + rnd.Next(-3, 4); n.unplaced = false;
        }

        Point FreeSpot(Note mine)
        {
            var others = notes.All.Where(n => n != mine && !n.unplaced && Notes.IsLater(n) == Notes.IsLater(mine)).ToList();
            for (int i = 0; i < 5 * Rows; i++)
            {
                var p = Slot(i);
                if (!others.Any(n => Math.Abs(n.x - p.X) < W * 0.7 && Math.Abs(n.y - p.Y) < H * 0.7)) return p;
            }
            return Slot(others.Count);
        }

        // ---- one note ------------------------------------------------------------------------

        void DrawNotes()
        {
            area.Children.Clear(); shown.Clear(); top = 0;
            var here = notes.All.Where(n => Notes.IsLater(n) == viewLater).ToList();
            bool placed = false;
            foreach (var n in here) if (n.unplaced) { Settle(n); placed = true; }
            foreach (var n in here) ShowNote(n);
            if (placed) notes.Save();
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
            if (n.now)
            {
                var ring = new Canvas { IsHitTestVisible = false };      // a canvas, because a grid would cut off the part outside the note
                ring.Children.Add(new Path { Data = shape, Stroke = t.Accent, StrokeThickness = 7, StrokeLineJoin = PenLineJoin.Round });
                el.Children.Add(ring);
            }
            for (int i = 1; i <= 3; i++) el.Children.Add(new Path { Data = shape, Fill = Theme.Solid(Color.FromArgb(0x20, 0, 0, 0)), RenderTransform = new TranslateTransform(0, i * 1.6), IsHitTestVisible = false });
            el.Children.Add(new Path { Data = shape, Fill = Theme.Solid(n.Done ? Fade(kind.Paper) : kind.Paper) });
            el.Children.Add(new Path { Data = Geometry.Parse("M148,100 H132 A6,6 0 0 0 126,106 V122 Z"), Fill = Theme.Solid(Color.FromArgb(0x30, 0, 0, 0)), IsHitTestVisible = false });

            var inside = new Grid { Margin = new Thickness(12, 9, 10, 8) };
            inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            inside.RowDefinitions.Add(new RowDefinition());
            inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            inside.Children.Add(new TextBlock { Text = "#" + kind.Name, FontFamily = code, FontSize = 11, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center });

            // To the left of where the cross appears.
            var dueText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
            var due = new Border { Child = dueText, CornerRadius = new CornerRadius(7), Padding = new Thickness(4, 0, 4, 1), Margin = new Thickness(0, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            inside.Children.Add(due);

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
            if (!n.Done)
            {
                var work = new Button { Style = (Style)FindResource("NoteIcon"), Content = n.now ? "\uE769" : "\uE768", ToolTip = n.now ? "Pause" : "Work on this now", Margin = new Thickness(3, 0, 0, 0) };
                AutomationProperties.SetName(work, n.now ? "Pause" : "Work on this now");
                work.Click += (s, e) => Work(n);
                foot.Children.Add(work);
            }
            var side = new TextBlock { FontSize = 11.5, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 1) };
            if (n.now) { side.Foreground = ink; side.FontWeight = FontWeights.SemiBold; }
            foot.Children.Add(side);
            Action live = () =>
            {
                var time = DateTime.Now;
                side.Text = n.Done ? "" : n.now ? When.Spent(n.spent) : Notes.IsLater(n) ? DayOf(n, time) : Notes.Since(n) ?? "";
                bool set = n.DueAt != null && !n.Done, late = set && n.DueAt <= time;
                due.Visibility = set ? Visibility.Visible : Visibility.Collapsed;
                if (!set) return;
                dueText.Text = n.from == Notes.Key(n.DueAt.Value) ? When.Clock(n.DueAt.Value) : When.Short(n.DueAt.Value, time);
                dueText.Foreground = late ? Brushes.White : ink;
                due.Background = late ? ink : Brushes.Transparent;
                due.ToolTip = (late ? "Was due " : "Reminds you ") + When.DayName(n.DueAt.Value, time, false) + " at " + When.Clock(n.DueAt.Value);
            };
            live();
            el.Tag = live;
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
                else if (e.Key == Key.N && !n.Done) Work(n);
                else if (e.Key == Key.B) BreakDown(n);
                else return;
                e.Handled = true;
            };
            el.MouseRightButtonUp += (s, e) => { e.Handled = true; OpenMenu(el, n, () => Edit(n, inside, words)); };
            return el;
        }

        static string DayOf(Note n, DateTime now)
        {
            DateTime d;
            return DateTime.TryParse(n.from, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? When.DayName(d, now, false) : "";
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
                    // A day or time counts when it is new. One that was already in the text had been kept as ordinary words.
                    var when = When.Read(n.text, DateTime.Now) == null ? When.Read(text, DateTime.Now) : null;
                    n.text = when == null ? text : when.Rest;
                    if (when != null) { when.PutOn(n, DateTime.Now); if (Notes.IsLater(n)) { n.now = false; n.unplaced = true; } }
                    if (typed != null) n.tag = typed.Name;
                    Save();
                    if (when != null && !closing) { DrawNotes(); if (notes.IsSaved) Say(Notes.IsLater(n) ? "Planned for " + DayOf(n, DateTime.Now) + "." : n.DueAt != null ? "Reminder set." : "", t.Muted); return; }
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
            if (!n.Done) Bar.Add(m, n.now ? "Pause" : "Work on this now", () => Work(n));
            Bar.Add(m, "Edit", () => Dispatcher.BeginInvoke(edit, DispatcherPriority.ContextIdle));     // after the menu has given the keyboard back
            if (!n.Done && Ai.Ready) Bar.Add(m, "Break into steps with AI", () => BreakDown(n));
            if (!n.Done)
            {
                m.Items.Add(new Separator());
                if (n.DueAt <= DateTime.Now) Bar.Add(m, "Remind me in 10 minutes", () => { notes.Snooze(n); AfterSave(); Refresh(n); });
                if (n.DueAt != null) Bar.Add(m, "Remove the reminder", () => { n.DueAt = null; Save(); Refresh(n); });
                Bar.Add(m, Notes.IsLater(n) ? "Do it today" : "Move to tomorrow", () => PutOff(n));
            }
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
  <Style x:Key='Outline' TargetType='Button' BasedOn='{StaticResource Main}'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='Transparent' BorderBrush='{DynamicResource Hover}' BorderThickness='1.5' CornerRadius='12' Padding='16,0,16,2'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers>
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
  <Style x:Key='Soft' TargetType='Button' BasedOn='{StaticResource Link}'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='FontWeight' Value='Normal'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='{DynamicResource Hover}' CornerRadius='10' Padding='12,6,12,8'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Opacity' Value='0.75'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='When' TargetType='Button' BasedOn='{StaticResource Link}'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='B' Background='Transparent' BorderBrush='{DynamicResource Accent}' BorderThickness='1.5' CornerRadius='10' Padding='11,2,11,4'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='View' TargetType='ToggleButton'>
    <Setter Property='Foreground' Value='{DynamicResource Muted}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
      <Border x:Name='B' Background='Transparent' CornerRadius='10' Padding='12,4,12,6'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Accent}'/><Setter Property='Foreground' Value='{DynamicResource OnAccent}'/></Trigger>
      </ControlTemplate.Triggers>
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
