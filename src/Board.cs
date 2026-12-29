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
        const double BigW = 300;                                       // a note that was clicked, to read all of it
        const double W = 148, H = 122, StepX = 159, StepY = 133;       // a note, and the distance between tidy notes
        const double Wide = 4 * StepX + W, High = 2 * StepY + H + Top0;     // the usual size of the part with the notes; it can be made larger
        const double Pad = 22, Room = 26;        // Room is the space around the board for its shadow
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
        StackPanel tabs;            // all notes, then every project
        DockPanel shelf;            // the row they are in
        readonly Dictionary<string, RadioButton> tabOf = new Dictionary<string, RadioButton>();
        bool viewLater;             // showing the notes planned for later days instead of today's
        Grid usual;                 // the row above the text box: tags and Later
        readonly Chat chat; Border side; StackPanel main; ToggleButton chatButton;      // the chat, to the right of the board
        DockPanel ai;               // takes that row's place while the AI is asked, and shows the answer
        System.Threading.CancellationTokenSource asking;
        bool plain;                 // the user said the day or time being typed is just words
        TextBox input;
        Kind tag = Kind.All[0], picked = Kind.All[0];      // for the next note: a click stays picked, a typed #word is for one note only
        readonly Dictionary<Kind, RadioButton> chipOf = new Dictionary<Kind, RadioButton>();
        Note opened;                // the note that is shown large, if any
        readonly Dictionary<Note, Action<bool>> resize = new Dictionary<Note, Action<bool>>();
        Action finishEdit;          // saves the note being edited, if any
        double wide = Wide, areaHeight = High;
        Grid pinboard; Button expand;
        Size? smaller;              // the size to go back to from the largest one
        readonly Dictionary<Note, Point> aside = new Dictionary<Note, Point>();       // where notes hang for now, while the board is too small for their own place
        bool closing;
        int top;
        double homeMiddle, homeBottom;         // where the board belongs when it has not been moved

        const double ChatWide = 330;

        public Board(Theme theme, Notes list, Chat talk = null)
        {
            notes = list; chat = talk ?? new Chat(list);
            chat.Changed = DrawChat; chat.Hide = () => ShowChat(false);
            chat.Pinned = made => { viewLater = false; Redraw(); if (!notes.IsSaved) AfterSave(); foreach (var n in made) if (shown.ContainsKey(n)) DropIn(shown[n]); };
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
                if (chat.Showing) chat.Focus(); else { input.Focus(); input.CaretIndex = input.Text.Length; }
            };
            Closing += (s, e) => { closing = true; chat.Changed = chat.Hide = null; chat.Pinned = null; messageOver.Stop(); StopAsking(); EndEdit(); };
            Activated += (s, e) => notes.Seen();
            Deactivated += (s, e) => { EndEdit(); if (!closing && !notes.KeepOpen) Close(); };
            KeyDown += (s, e) => { if (e.Key != Key.Escape) return; if (opened != null) Shut(); else Close(); };
            Restyle(theme);
        }

        /// <summary>Puts the board just above the bar, over its bubble, or where the user dragged it. All in window units.</summary>
        public void Place(double middle, double bottom)
        {
            homeMiddle = middle; homeBottom = bottom;
            var size = notes.BoardSize ?? new Size(Wide, High);
            SetSize(size.Width, size.Height);
            var whole = Whole();
            var spot = notes.BoardSpot;
            // The largest board fills the main screen above the bar, wherever it was before on that screen.
            if (spot != null && IsLargest && new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight).Contains(spot.Value + new Vector(200, 60))) spot = null;
            MoveTo(spot != null ? OnScreen(spot.Value, whole.Width, whole.Height) : Home(whole));
        }

        Size Whole()
        {
            UpdateLayout();
            var c = (FrameworkElement)Content;
            c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return c.DesiredSize;
        }

        Point Home(Size s) { return new Point(Math.Max(8 - Room, Math.Min(SystemParameters.PrimaryScreenWidth - s.Width + Room - 8, homeMiddle - s.Width / 2)), homeBottom - s.Height + Room); }

        // ---- how large it is ---------------------------------------------------------------

        /// <summary>
        /// What the main screen has room for. On a small one the board gets shorter instead of running off the top.
        /// The room for the shadow and the thin line around it count too: Windows cuts off a window that is wider than the screen.
        /// </summary>
        double MostWide { get { return Math.Max(Wide, SystemParameters.PrimaryScreenWidth - 2 * Room - 2 * Pad - 2 - (chat.Showing && !Narrow ? ChatWide + Pad : 0)); } }
        double MostHigh { get { return Math.Max(H + Top0, homeBottom - 12 - 2 * Pad - 208); } }
        bool IsLargest { get { return wide >= MostWide - 1 && areaHeight >= MostHigh - 1; } }

        void SetSize(double w, double h)
        {
            w = Math.Max(Wide, Math.Min(MostWide, w)); h = Math.Max(H + Top0, Math.Min(MostHigh, h));
            if (Math.Abs(w - wide) > 0.5 || Math.Abs(h - areaHeight) > 0.5)
            {
                EndEdit(); Shut();
                wide = w; areaHeight = h;
                main.Width = w; pinboard.Height = h;
                FitChat();
                PutAside();
                foreach (var n in shown) PutAt(n.Value, n.Key);
            }
            expand.Content = IsLargest ? "\uE73F" : "\uE740";
            expand.ToolTip = IsLargest ? "Make the board smaller" : "Make the board larger. You can also drag its edges";
            AutomationProperties.SetName(expand, IsLargest ? "Make the board smaller" : "Make the board larger");
        }

        /// <summary>To the largest size, and back to the one before.</summary>
        void Expand()
        {
            if (IsLargest) notes.BoardSize = smaller;
            else { smaller = notes.BoardSize; notes.BoardSize = new Size(99999, 99999); }
            Place(homeMiddle, homeBottom);
            if (chat.Showing) chat.Focus(); else input.Focus();
        }

        /// <summary>Along the edges and corners: strips that can't be seen, but that the mouse can take hold of.</summary>
        void AddEdges(Grid over)
        {
            for (int corner = 0; corner < 2; corner++)          // the corners last, so they lie on top
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                    {
                        if (Math.Abs(dx) + Math.Abs(dy) != corner + 1) continue;
                        double thick = corner == 1 ? 22 : 10, at = Room - (corner == 1 ? 2 : 4);
                        var b = new Border { Background = Theme.Solid(Color.FromArgb(1, 0, 0, 0)), Margin = new Thickness(at), Cursor = dx == 0 ? Cursors.SizeNS : dy == 0 ? Cursors.SizeWE : dx == dy ? Cursors.SizeNWSE : Cursors.SizeNESW };
                        if (dx != 0) { b.Width = thick; b.HorizontalAlignment = dx < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right; }
                        if (dy != 0) { b.Height = thick; b.VerticalAlignment = dy < 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom; }
                        over.Children.Add(b);
                        DragEdge(b, dx, dy);
                    }
        }

        void DragEdge(Border edge, int dx, int dy)
        {
            Point from = new Point(), at = new Point(); Size was = new Size(); bool held = false, moved = false;
            edge.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (main.Visibility != Visibility.Visible) return;       // only the chat is shown, and that has no size of its own
                EndEdit(); Shut();
                from = OnDesk(e); at = new Point(Left, Top); was = new Size(wide, areaHeight);
                moved = false; held = edge.CaptureMouse();
            };
            edge.MouseMove += (s, e) =>
            {
                if (!held) return;
                var by = OnDesk(e) - from;
                if (!moved && by.Length < 3) return;
                moved = true;
                Stretch(dx, dy, by, was, at);
            };
            edge.MouseLeftButtonUp += (s, e) => { if (held) edge.ReleaseMouseCapture(); };
            edge.LostMouseCapture += (s, e) => { if (!held) return; held = false; if (moved && !closing) KeepSize(dx, dy); };
        }

        /// <summary>The mouse on the whole desktop, in window units. The window itself may be moving under it.</summary>
        Point OnDesk(MouseEventArgs e)
        {
            var p = PointToScreen(e.GetPosition(this));
            var source = PresentationSource.FromVisual(this);
            return source == null ? p : source.CompositionTarget.TransformFromDevice.Transform(p);
        }

        /// <summary>One edge or corner follows the mouse, the opposite one stays where it is.</summary>
        void Stretch(int dx, int dy, Vector by, Size was, Point at)
        {
            SetSize(was.Width + dx * by.X, was.Height + dy * by.Y);
            UpdateLayout();
            if (dx < 0) Left = at.X - (wide - was.Width);
            if (dy < 0) Top = at.Y - (areaHeight - was.Height);
        }

        void KeepSize(int dx, int dy)
        {
            var size = notes.BoardSize ?? new Size(Wide, High);         // a direction that wasn't dragged keeps its wish, even if there is no room for it now
            notes.BoardSize = new Size(dx == 0 ? size.Width : wide, dy == 0 ? size.Height : areaHeight);
            var now = new Point(Left, Top);
            notes.BoardSpot = (now - Home(Whole())).Length < 2 ? (Point?)null : now;
            AfterSave();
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
            EndEdit(); Shut();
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

            var all = new StackPanel { Width = wide };
            all.Children.Add(Header());
            all.Children.Add(Shelf());
            all.Children.Add(Pinboard());
            all.Children.Add(Composer());
            main = all;
            side = new Border { Margin = new Thickness(Pad + 8, -8, -8, -8), Padding = new Thickness(14, 8, 8, 14), CornerRadius = new CornerRadius(16), BorderBrush = t.Hover, BorderThickness = new Thickness(1.5) };
            all.SizeChanged += (s, e) => FitChat();
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(all); both.Children.Add(side);
            var card = t.Card(both, new Thickness(Pad), 24, Room);
            card.MouseLeftButtonDown += (s, e) => DragBoard(e);
            var whole = new Grid(); whole.Children.Add(card); AddEdges(whole);
            Content = whole;
            DrawNotes();
            LayOutChat();
        }

        // ---- the chat next to the notes ------------------------------------------------

        /// <summary>On a screen with no room for both, the chat takes the place of the notes while it is open.</summary>
        static bool Narrow { get { return SystemParameters.PrimaryScreenWidth < Wide + ChatWide + 3 * Pad + 2 * Room + 2; } }

        public void OpenChat() { if (chat.Showing) chat.Focus(); else ShowChat(true); }

        void ShowChat(bool on)
        {
            EndEdit();
            chat.Showing = on;
            LayOutChat();
            Place(homeMiddle, homeBottom);
            if (on) chat.Focus(); else input.Focus();
        }

        void LayOutChat()
        {
            chatButton.IsChecked = chat.Showing;
            side.Visibility = chat.Showing ? Visibility.Visible : Visibility.Collapsed;
            main.Visibility = chat.Showing && Narrow ? Visibility.Collapsed : Visibility.Visible;
            FitChat();
            DrawChat();
        }

        /// <summary>As high as the board. A long chat scrolls instead of stretching it.</summary>
        void FitChat()
        {
            side.Width = Narrow ? wide : ChatWide;
            double high = main.ActualHeight;
            if (high <= 0) { main.Measure(new Size(wide, double.PositiveInfinity)); high = main.DesiredSize.Height; }
            side.Height = Math.Max(300, high > 0 ? high + 16 : areaHeight + 224);
        }

        void DrawChat()
        {
            if (!chat.Showing) { side.Child = null; return; }
            bool had = side.IsKeyboardFocusWithin;
            side.Child = chat.View(t, k => (Style)FindResource(k));
            if (had) Dispatcher.BeginInvoke(new Action(chat.Focus), DispatcherPriority.Input);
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
            var g = new Grid { Height = 40 + Pad, Margin = new Thickness(-Pad, -Pad, -Pad, 10), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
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
            chatButton = new ToggleButton { Style = (Style)FindResource("Keep"), Content = "\uE8BD", ToolTip = "Find tasks in a conversation" };
            AutomationProperties.SetName(chatButton, "Find tasks in a conversation");
            chatButton.Click += (s, e) => ShowChat(chatButton.IsChecked == true);
            right.Children.Add(chatButton);
            right.Children.Add(IconButton("\uF0E2", "Tidy up the notes", TidyUp));
            expand = IconButton("\uE740", "Make the board larger", Expand);
            right.Children.Add(expand);
            var keep = new ToggleButton { Style = (Style)FindResource("Keep"), Content = "\uE718", IsChecked = notes.KeepOpen, ToolTip = "Keep the board open while you work" };
            AutomationProperties.SetName(keep, "Keep the board open");
            keep.Click += (s, e) => notes.KeepOpen = keep.IsChecked == true;
            right.Children.Add(keep);
            right.Children.Add(IconButton("\uE8BB", "Close", Close));
            g.Children.Add(right);
            return g;
        }

        // ---- projects ------------------------------------------------------------------------

        UIElement Shelf()
        {
            shelf = new DockPanel { Height = 30, Margin = new Thickness(0, 0, 0, 10) };
            DrawTabs();
            return shelf;
        }

        /// <summary>The tabs, or a text box in the place of one of them while a project gets its name.</summary>
        void DrawTabs(string renaming = null, bool making = false)
        {
            shelf.Children.Clear(); tabOf.Clear();
            var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            if (notes.Project != "")
            {
                var open = new Button { Style = (Style)FindResource("Link"), Content = "Open folder", ToolTip = Projects.FolderOf(notes.Project) };
                open.Click += (s, e) => OpenFolder(notes.Project);
                right.Children.Add(open);
            }
            var add = new Button { Style = (Style)FindResource("Link"), Content = "+ New project", ToolTip = "Keeps a project's notes together, with a folder on this PC" };
            add.Click += (s, e) => { EndEdit(); DrawTabs(null, true); };
            right.Children.Add(add);
            DockPanel.SetDock(right, System.Windows.Controls.Dock.Right);
            shelf.Children.Add(right);

            tabs = new StackPanel { Orientation = Orientation.Horizontal };
            tabs.Children.Add(Tab("", "All notes"));
            TextBox name = null;
            foreach (var p in notes.ProjectNames) tabs.Children.Add(p == renaming ? name = NameBox(p) : Tab(p, p));
            if (making) tabs.Children.Add(name = NameBox(null));
            var strip = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            strip.PreviewMouseWheel += (s, e) => { strip.ScrollToHorizontalOffset(strip.HorizontalOffset - e.Delta); e.Handled = true; };
            shelf.Children.Add(strip);
            CountTabs();
            var see = (FrameworkElement)name ?? tabOf[notes.Project];
            Dispatcher.BeginInvoke(new Action(() => { see.BringIntoView(); if (name != null) { name.Focus(); name.SelectAll(); } }), DispatcherPriority.Loaded);
        }

        FrameworkElement Tab(string project, string label)
        {
            var c = new StackPanel { Orientation = Orientation.Horizontal };
            if (project != "") { var g = t.Glyph("\uE8B7", 13, t.Accent); g.Margin = new Thickness(0, 1, 7, 0); c.Children.Add(g); }
            c.Children.Add(new TextBlock { Text = label, FontSize = 13, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            c.Children.Add(new TextBlock { FontSize = 12, Opacity = 0.7, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });      // how many are open
            var r = new RadioButton { Content = c, GroupName = "project", Style = (Style)FindResource("Tab"), IsChecked = notes.Project == project };
            AutomationProperties.SetName(r, project == "" ? label : "Project: " + label);
            r.Click += (s, e) => { SwitchTo(project); input.Focus(); };
            tabOf[project] = r;
            if (project == "") return r;
            r.ToolTip = "Right-click to rename or remove it. Drop a note here to move it in";
            var m = new ContextMenu { Resources = Resources };
            Bar.Add(m, "Open folder", () => OpenFolder(project));
            Bar.Add(m, "Rename", () => Dispatcher.BeginInvoke(new Action(() => { EndEdit(); DrawTabs(project); }), DispatcherPriority.ContextIdle));     // after the menu has given the keyboard back
            m.Items.Add(new Separator());
            Bar.Add(m, "Remove project", () => RemoveProject(project));
            r.ContextMenu = m;
            return r;
        }

        /// <summary>How many notes are still open in each.</summary>
        void CountTabs()
        {
            foreach (var tab in tabOf)
            {
                int open = notes.All.Count(n => !n.Done && (tab.Key == "" || n.project == tab.Key));
                ((StackPanel)tab.Value.Content).Children.OfType<TextBlock>().Last().Text = open == 0 ? "" : open.ToString();
            }
        }

        /// <summary>Enter gives the name; Esc or a click elsewhere leaves things as they were.</summary>
        TextBox NameBox(string old)
        {
            var box = new TextBox { Style = (Style)FindResource("Line"), Height = 30, FontSize = 13, Width = 190, MaxLength = 40, Text = old ?? "", Margin = new Thickness(0, 0, 4, 0), ToolTip = "Type a name and press Enter" };
            AutomationProperties.SetName(box, "Project name");
            bool over = false;
            Action leave = () =>
            {
                int at = tabs.Children.IndexOf(box);
                if (over || closing || at < 0) return;
                over = true;
                tabs.Children.RemoveAt(at);         // the other tabs stay as they are: one of them may be in the middle of a click
                if (old != null) tabs.Children.Insert(at, Tab(old, old));
                CountTabs();
            };
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; leave(); input.Focus(); }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (Projects.Clean(box.Text) == "") { leave(); input.Focus(); return; }
                var wrong = old == null ? notes.AddProject(box.Text) : notes.RenameProject(old, box.Text);
                if (wrong != null) { Say(wrong, t.Warm); return; }
                over = true;
                Switched();
                if (old == null && notes.IsSaved && notes.FoldersSaved) Say("New notes go in here.", t.Muted);
                input.Focus();
            };
            box.LostKeyboardFocus += (s, e) => leave();
            return box;
        }

        public void SwitchTo(string project)
        {
            if (notes.Project == project) return;
            EndEdit();
            notes.Project = project;
            Switched();
        }

        /// <summary>Shows the notes of the project that is open now. An answer of the AI was about the ones before.</summary>
        void Switched()
        {
            StopAsking(); HideAi(); ClearMessage();
            DrawTabs(); DrawNotes();
            AfterSave();
        }

        void RemoveProject(string project)
        {
            EndEdit();
            var undo = notes.RemoveProject(project);
            Switched();
            if (notes.IsSaved) Say("Its notes and folder are kept.", t.Muted, "Undo", () => { EndEdit(); undo(); Switched(); });
        }

        void OpenFolder(string project)
        {
            try { Projects.Open(project); }
            catch (Exception e) { if (!(e is System.IO.IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception)) throw; Say("Couldn't open the folder.", t.Warm); }
        }

        void PutIn(Note n, string project)
        {
            if (n.project == project) return;
            EndEdit();
            var from = n.project;
            Action<string> put = p => { n.project = p; n.px = n.py = null; Save(); DrawNotes(); };
            put(project);
            if (notes.IsSaved && notes.FoldersSaved) Say(project == "" ? "Taken out of the project." : "Moved to " + Short(project, 24) + ".", t.Muted, "Undo", () => { EndEdit(); put(notes.ProjectNames.Contains(from) ? from : ""); });
        }

        void OpenProjectMenu(Note n)
        {
            var m = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint, Resources = Resources };
            foreach (var p in notes.ProjectNames) { var name = p; Bar.Add(m, p, () => PutIn(n, name), n.project == p); }
            m.Items.Add(new Separator());
            Bar.Add(m, "No project", () => PutIn(n, ""), n.project == "");
            m.IsOpen = true;
        }

        /// <summary>The project whose tab is under the mouse, or null.</summary>
        string TabAt(Func<IInputElement, Point> mouse)
        {
            var p = mouse(shelf);
            if (p.X < 0 || p.Y < 0 || p.X > shelf.ActualWidth || p.Y > shelf.ActualHeight) return null;
            return tabOf.Where(x => x.Key != "").Where(x => { var q = mouse(x.Value); return q.X >= 0 && q.X <= x.Value.ActualWidth; }).Select(x => x.Key).FirstOrDefault();
        }

        // Where a note hangs depends on what is shown: it has one place among all notes and another in its project.
        bool Loose(Note n) { return notes.Project == "" ? n.unplaced : n.px == null || n.py == null; }
        Point SpotOf(Note n) { Point p; return aside.TryGetValue(n, out p) ? p : OwnSpot(n); }
        Point OwnSpot(Note n) { return notes.Project == "" ? new Point(n.x, n.y) : new Point(n.px ?? 0, n.py ?? 0); }
        void Hang(Note n, double x, double y)
        {
            aside.Remove(n);
            if (notes.Project == "") { n.x = x; n.y = y; n.unplaced = false; } else { n.px = x; n.py = y; }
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
            var g = pinboard = new Grid { Height = areaHeight };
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
            input.GotKeyboardFocus += (s, e) => Shut();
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
            var mine = notes.All.Where(notes.InView).ToList();
            int later = mine.Count(Notes.IsLater), all = mine.Count - later, done = mine.Count(n => n.Done);
            CountTabs();
            title.Text = viewLater ? "Later" : "Today";
            date.Text = viewLater ? "These come up on their day" : DateTime.Now.ToString("dddd, d MMMM");
            score.Text = viewLater || all == 0 ? "" : done == all ? "All shipped" : done + " of " + all + " shipped";
            score.Foreground = all > 0 && done == all ? t.Accent : t.Text;
            empty.Text = viewLater ? "Nothing is planned for later.\nAdd a day to a task, like \u201Ccall the client tomorrow\u201D."
                                   : notes.Project != "" ? "Nothing here yet for " + Short(notes.Project, 40) + ".\nWrite a task below and press Enter to pin it here."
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

        static string Short(string text, int most = 48) { return text.Length <= most ? text : text.Substring(0, most - 1).TrimEnd() + "\u2026"; }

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
                var made = steps.Select(s => new Note { text = s.Text, tag = s.Tag, created = n.created, from = n.from, tilt = Crooked(), unplaced = true, project = n.project }).ToList();
                made[0].x = n.x; made[0].y = n.y; made[0].unplaced = n.unplaced; made[0].px = n.px; made[0].py = n.py; made[0].now = wasNow; made[0].spent = n.spent;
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
            var open = notes.All.Where(n => notes.InView(n) && !Notes.IsLater(n) && !n.Done).Take(40).ToList();
            if (open.Count < 2) { Say("Pin at least two tasks first.", t.Muted); return; }
            AskAi("Looking at your " + open.Count + " open tasks", stop => Ai.Plan(open, stop), plan =>
            {
                var order = plan.Order.Where(n => notes.All.Contains(n) && notes.InView(n) && !n.Done && !Notes.IsLater(n)).ToList();
                if (order.Count == 0) return;
                if (viewLater) { viewLater = false; DrawNotes(); }
                var pile = notes.All.ToList();
                var before = shown.Keys.ToDictionary(n => n, OwnSpot);
                LineUp(order.Concat(shown.Keys.Where(n => !order.Contains(n)).OrderBy(n => n.Done)).ToList());
                var first = order[0];
                var buttons = new List<KeyValuePair<string, Action>>();
                if (!first.now) buttons.Add(Do("Start it", () => { if (notes.All.Contains(first) && !first.now && !first.Done) Work(first); }));
                buttons.Add(Do("Undo", () =>
                {
                    EndEdit();
                    foreach (var b in before) Hang(b.Key, b.Value.X, b.Value.Y);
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
            date.Visibility = Visibility.Collapsed;       // room for the message
            messageOver.Start();
        }
        void ClearMessage() { messageOver.Stop(); message.Children.Clear(); date.Visibility = Visibility.Visible; }

        void Save()
        {
            notes.Save();
            AfterSave();
        }
        void AfterSave()
        {
            UpdateScore();
            if (!notes.IsSaved) Say("Couldn't save notes.json", t.Warm);
            else if (!notes.FoldersSaved) Say("Couldn't update a project's folder", t.Warm);
        }

        // ---- changing the notes -----------------------------------------------------------

        void AddNote()
        {
            var text = Kind.Strip(input.Text);
            if (text == "") return;
            var when = Typed(input.Text);
            var n = new Note { text = when == null ? text : when.Rest, tag = tag.Name, created = Notes.Today, tilt = Crooked(), unplaced = true, project = notes.Project };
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
            if (opened == n) opened = null;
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
            Shut();
            int i = 0;
            foreach (var n in inOrder)
            {
                var p = Slot(i++);
                var el = shown[n];
                double fromX = Canvas.GetLeft(el), fromY = Canvas.GetTop(el);
                Hang(n, p.X, p.Y);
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

        public static double Crooked() { return Math.Round((rnd.Next(2) == 0 ? -1 : 1) * (0.8 + rnd.NextDouble() * 1.8), 1); }

        int Rows { get { return Math.Max(1, (int)((areaHeight - Top0 + StepY - H + 10) / StepY)); } }

        int Columns { get { return Math.Max(1, (int)((wide - W + StepX + 1) / StepX)); } }

        /// <summary>Notes from a larger board get a free place in sight. They keep their own, and go back to it when there is room again.</summary>
        void PutAside()
        {
            aside.Clear();
            foreach (var n in notes.All.Where(n => notes.InView(n) && Notes.IsLater(n) == viewLater && !Loose(n)))
            {
                var own = OwnSpot(n);
                if (own.X > wide - W + 12 || own.Y > areaHeight - H + 14) aside[n] = FreeSpot(n);
            }
        }

        /// <summary>The i-th tidy place. When the board is full, the next notes overlap the first ones a little.</summary>
        Point Slot(int i)
        {
            int full = Columns * Rows, layer = i / full; i %= full;
            return new Point(i % Columns * StepX + layer * 12, i / Columns * StepY + Top0 + layer * 12);
        }

        /// <summary>Finds a note its first place among the others it is shown with.</summary>
        void Settle(Note n)
        {
            var spot = FreeSpot(n);
            Hang(n, spot.X + rnd.Next(-3, 4), spot.Y + rnd.Next(-3, 4));
        }

        Point FreeSpot(Note mine)
        {
            var others = notes.All.Where(n => n != mine && notes.InView(n) && !Loose(n) && Notes.IsLater(n) == Notes.IsLater(mine)).Select(SpotOf).ToList();
            for (int i = 0; i < Columns * Rows; i++)
            {
                var p = Slot(i);
                if (!others.Any(n => Math.Abs(n.X - p.X) < W * 0.7 && Math.Abs(n.Y - p.Y) < H * 0.7)) return p;
            }
            return Slot(others.Count);
        }

        // ---- one note ------------------------------------------------------------------------

        void DrawNotes()
        {
            area.Children.Clear(); shown.Clear(); resize.Clear(); opened = null; top = 0;
            PutAside();
            var here = notes.All.Where(n => notes.InView(n) && Notes.IsLater(n) == viewLater).ToList();
            bool placed = false;
            foreach (var n in here) if (Loose(n)) { Settle(n); placed = true; }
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
        void PutAt(FrameworkElement el, Note n)
        {
            var p = SpotOf(n);
            Canvas.SetLeft(el, Math.Max(0, Math.Min(wide - el.Width, p.X + (W - el.Width) / 2)));       // a large one stays around its own place
            Canvas.SetTop(el, Math.Max(Top0 - 4, Math.Min(areaHeight - el.Height, p.Y)));
        }

        // ---- reading a note ----------------------------------------------------------------

        /// <summary>Brings a note to the front, large enough for all of its text.</summary>
        void Open(Note n)
        {
            if (opened == n || !shown.ContainsKey(n)) return;
            Shut();
            opened = n;
            Panel.SetZIndex(shown[n], ++top);
            resize[n](true);
        }

        void Shut()
        {
            var n = opened;
            opened = null;
            if (n != null && shown.ContainsKey(n)) resize[n](true);
        }

        static string Numbers(FormattableString s) { return s.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        /// <summary>Paper of any size, with its corner folded up like the icon on the bar.</summary>
        static Geometry Sheet(double w, double h) { return Geometry.Parse(Numbers($"M8,0 H{w - 8} A8,8 0 0 1 {w},8 V{h - 22} L{w - 22},{h} H8 A8,8 0 0 1 0,{h - 8} V8 A8,8 0 0 1 8,0 Z")); }
        static Geometry Fold(double w, double h) { return Geometry.Parse(Numbers($"M{w},{h - 22} H{w - 16} A6,6 0 0 0 {w - 22},{h - 16} V{h} Z")); }

        /// <summary>What a small note has no room for.</summary>
        static string Details(Note n, DateTime now)
        {
            var lines = new List<string>();
            if (n.project != "") lines.Add("In " + n.project);
            if (n.DueAt != null && !n.Done) lines.Add((n.DueAt <= now ? "Was due " : "Due ") + When.DayName(n.DueAt.Value, now, false) + " at " + When.Clock(n.DueAt.Value));
            if (Notes.IsLater(n)) lines.Add("Comes up " + DayOf(n, now));
            else if (n.created == Notes.Today) lines.Add("Added today");
            else if (Notes.Since(n) != null) lines.Add("On the board " + Notes.Since(n));
            if (n.spent >= 60) lines.Add("Worked on for " + When.Spent(n.spent));
            return string.Join("\n", lines);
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
            AutomationProperties.SetName(el, (n.Done ? "Shipped: " : "To do: ") + n.text + (n.project == "" ? "" : ", in " + n.project));

            var sheets = new List<Path>();          // every layer with the shape of the paper
            if (n.now)
            {
                var ring = new Canvas { IsHitTestVisible = false };      // a canvas, because a grid would cut off the part outside the note
                sheets.Add(new Path { Stroke = t.Accent, StrokeThickness = 7, StrokeLineJoin = PenLineJoin.Round });
                ring.Children.Add(sheets[0]);
                el.Children.Add(ring);
            }
            var shade = new Path { Fill = Brushes.Black, Opacity = 0.55, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 26 }, RenderTransform = new TranslateTransform(0, 8), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            sheets.Add(shade); el.Children.Add(shade);
            for (int i = 1; i <= 3; i++)
            {
                var under = new Path { Fill = Theme.Solid(Color.FromArgb(0x20, 0, 0, 0)), RenderTransform = new TranslateTransform(0, i * 1.6), IsHitTestVisible = false };
                sheets.Add(under); el.Children.Add(under);
            }
            var paper = new Path { Fill = Theme.Solid(n.Done ? Fade(kind.Paper) : kind.Paper) };
            sheets.Add(paper); el.Children.Add(paper);
            var fold = new Path { Fill = Theme.Solid(Color.FromArgb(0x30, 0, 0, 0)), IsHitTestVisible = false };
            el.Children.Add(fold);

            var inside = new Grid { Margin = new Thickness(12, 9, 10, 8) };
            inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            inside.RowDefinitions.Add(new RowDefinition());
            inside.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            // Among all notes a small one shows its project here. The paper's color already tells the kind of work.
            var kindText = new TextBlock { Text = "#" + kind.Name, FontFamily = code, FontSize = 11, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center };
            var where = new TextBlock { FontSize = 11.5, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis };
            where.Inlines.Add(new System.Windows.Documents.Run("\uE8B7") { FontFamily = icons, FontSize = 10.5 }); where.Inlines.Add(new System.Windows.Documents.Run("  " + n.project));
            inside.Children.Add(kindText); inside.Children.Add(where);

            // To the left of where the cross appears.
            var dueText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
            var due = new Border { Child = dueText, CornerRadius = new CornerRadius(7), Padding = new Thickness(4, 0, 4, 1), Margin = new Thickness(0, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            inside.Children.Add(due);

            var remove = new Button { Style = (Style)FindResource("NoteIcon"), Content = "\uE711", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -4, 0), Opacity = 0 };
            remove.Click += (s, e) => { if (opened == n) Shut(); else Remove(n); };
            inside.Children.Add(remove);

            var words = new TextBlock
            {
                Text = n.text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = n.Done ? inkSoft : ink,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0)
            };
            if (n.Done) words.TextDecorations = TextDecorations.Strikethrough;
            Grid.SetRow(words, 1); inside.Children.Add(words);
            var more = new TextBlock { FontSize = 12.5, LineHeight = 18, Foreground = inkSoft, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 6) };
            Grid.SetRow(more, 2); inside.Children.Add(more);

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
            var pen = new Button { Style = (Style)FindResource("NoteIcon"), Content = "\uE70F", ToolTip = "Edit", Margin = new Thickness(3, 0, 0, 0) };
            AutomationProperties.SetName(pen, "Edit");
            pen.Click += (s, e) => Edit(n, inside, words);
            foot.Children.Add(pen);
            var bin = new Button { Style = (Style)FindResource("NoteIcon"), Content = "\uE74D", ToolTip = "Take down", Margin = new Thickness(3, 0, 0, 0) };
            AutomationProperties.SetName(bin, "Take down");
            bin.Click += (s, e) => Remove(n);
            foot.Children.Add(bin);
            var side = new TextBlock { FontSize = 11.5, Foreground = inkSoft, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 1) };
            if (n.now) { side.Foreground = ink; side.FontWeight = FontWeights.SemiBold; }
            foot.Children.Add(side);
            Action live = () =>
            {
                var time = DateTime.Now;
                side.Text = n.Done ? "" : n.now ? When.Spent(n.spent) : Notes.IsLater(n) ? DayOf(n, time) : Notes.Since(n) ?? "";
                more.Text = Details(n, time);
                bool set = n.DueAt != null && !n.Done, late = set && n.DueAt <= time;
                due.Visibility = set ? Visibility.Visible : Visibility.Collapsed;
                where.MaxWidth = W - 22 - 16;
                if (!set) return;
                dueText.Text = n.from == Notes.Key(n.DueAt.Value) ? When.Clock(n.DueAt.Value) : When.Short(n.DueAt.Value, time);
                dueText.Foreground = late ? Brushes.White : ink;
                due.Background = late ? ink : Brushes.Transparent;
                due.ToolTip = (late ? "Was due " : "Reminds you ") + When.DayName(n.DueAt.Value, time, false) + " at " + When.Clock(n.DueAt.Value);
                due.Measure(new Size(W, H));
                where.MaxWidth = Math.Max(20, W - 22 - due.DesiredSize.Width - 4);
            };
            live();
            el.Tag = live;
            Grid.SetRow(foot, 3); inside.Children.Add(foot);
            el.Children.Add(inside);

            if (n.Done) el.Children.Add(Stamp(stamp));
            el.Children.Add(Pin());

            Action<bool> near = on =>
            {
                bool big = opened == n, up = on || big;
                Theme.To(remove, OpacityProperty, up ? 1 : 0, 120);
                Theme.To(turn, RotateTransform.AngleProperty, up ? 0 : n.tilt, up ? 160 : 420, !up);
                Theme.To(size, ScaleTransform.ScaleXProperty, on && !big ? 1.03 : 1); Theme.To(size, ScaleTransform.ScaleYProperty, on && !big ? 1.03 : 1);
            };
            resize[n] = move =>
            {
                bool big = opened == n;
                double w = big ? BigW : W, h = H, fromW = el.Width, fromX = Canvas.GetLeft(el), fromY = Canvas.GetTop(el);
                words.FontSize = n.text.Length > 44 ? 12 : 13.5;
                bool named = !big && n.project != "" && notes.Project == "";
                where.Visibility = named ? Visibility.Visible : Visibility.Collapsed; kindText.Visibility = named ? Visibility.Collapsed : Visibility.Visible;
                words.ToolTip = big || n.text.Length <= 50 ? null : "Click to read all of it";
                more.Visibility = pen.Visibility = bin.Visibility = shade.Visibility = big ? Visibility.Visible : Visibility.Collapsed;
                side.Visibility = big && !n.now ? Visibility.Collapsed : Visibility.Visible;       // the details say it already
                remove.ToolTip = big ? "Close" : "Take down"; AutomationProperties.SetName(remove, big ? "Close" : "Take down");
                if (big)
                {
                    double room = w - inside.Margin.Left - inside.Margin.Right;
                    double most = Math.Max(H, areaHeight - Top0);
                    foreach (var letter in new[] { 17, 15, 13.5, 12 })
                    {
                        words.FontSize = letter;
                        if (letter == 12) more.Visibility = Visibility.Collapsed;      // on a very low board the text comes first
                        words.Measure(new Size(room, double.PositiveInfinity)); more.Measure(new Size(room, double.PositiveInfinity));
                        h = Math.Ceiling(words.DesiredSize.Height + more.DesiredSize.Height) + 20 + 24 + inside.Margin.Top + inside.Margin.Bottom + 2;
                        if (h <= most) break;
                    }
                    h = Math.Min(most, Math.Max(180, h));
                }
                el.Width = w; el.Height = h;
                foreach (var s in sheets) s.Data = Sheet(w, h);
                fold.Data = Fold(w, h);
                PutAt(el, n);
                near(el.IsMouseOver);
                if (!move) return;
                foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
                    size.BeginAnimation(p, new DoubleAnimation(fromW / w, 1, TimeSpan.FromMilliseconds(big ? 220 : 160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                Glide(el, Canvas.LeftProperty, fromX + (fromW - w) / 2); Glide(el, Canvas.TopProperty, fromY);
            };
            resize[n](false);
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
            Point first = new Point(), own = new Point(), start = new Point();
            bool held = false, moved = false;
            string over = null;         // the project whose tab the note is held above
            el.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (e.ClickCount == 2) { edit(); return; }
                el.Focus();
                if (!shown.ContainsKey(n) || shown[n] != el) return;       // this click ended an edit, and the note was drawn again
                Panel.SetZIndex(el, ++top);
                start = e.GetPosition(area);
                first = SpotOf(n); own = OwnSpot(n);
                moved = false; over = null; held = el.CaptureMouse();
            };
            el.MouseMove += (s, e) =>
            {
                if (!held) return;
                var p = e.GetPosition(area);
                if (!moved && (p - start).Length < 4) return;
                moved = true;
                Hang(n, Math.Max(0, Math.Min(wide - W, first.X + p.X - start.X)), Math.Max(Top0 - 4, Math.Min(areaHeight - H, first.Y + p.Y - start.Y)));
                over = TabAt(e.GetPosition);
                if (over == n.project) over = null;
                foreach (var tab in tabOf) tab.Value.Tag = tab.Key == over ? "over" : null;
                PutAt(el, n);
            };
            el.MouseLeftButtonUp += (s, e) =>
            {
                bool click = held && !moved;
                if (held) el.ReleaseMouseCapture();
                if (!click) return;
                if (opened == n) Shut(); else Open(n);
            };
            el.LostMouseCapture += (s, e) =>
            {
                if (!held) return;
                held = false;
                if (!moved) return;
                foreach (var tab in tabOf.Values) tab.Tag = null;
                if (over != null) { Hang(n, own.X, own.Y); PutIn(n, over); return; }
                notes.All.Remove(n); notes.All.Add(n);      // the note moved last lies on top
                Save();
            };
        }

        void Edit(Note n, Grid inside, TextBlock words)
        {
            EndEdit();
            Open(n);            // room to write
            var box = new TextBox { Text = n.text, Style = (Style)FindResource("OnPaper"), MaxLength = 140, FontSize = words.FontSize, Margin = new Thickness(-5, 0, -3, 0) };
            AutomationProperties.SetName(box, "Task");
            Grid.SetRow(box, 1);
            words.Visibility = Visibility.Hidden;
            inside.Children.Add(box);
            Action<bool> end = keep =>
            {
                finishEdit = null; opened = null;
                var text = Kind.Strip(box.Text);
                var typed = Kind.In(box.Text);
                if (keep && text != "" && (text != n.text || typed != null))
                {
                    // A day or time counts when it is new. One that was already in the text had been kept as ordinary words.
                    var when = When.Read(n.text, DateTime.Now) == null ? When.Read(text, DateTime.Now) : null;
                    n.text = when == null ? text : when.Rest;
                    if (when != null) { when.PutOn(n, DateTime.Now); if (Notes.IsLater(n)) { n.now = false; n.Lift(); } }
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
            if (notes.ProjectNames.Count > 0) Bar.Add(m, "Move to a project", () => Dispatcher.BeginInvoke(new Action(() => OpenProjectMenu(n)), DispatcherPriority.ContextIdle));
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
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='Opacity' Value='0.86'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='B' Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers>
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
  <Style x:Key='Tab' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{DynamicResource Muted}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='Margin' Value='0,0,4,0'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
      <Border x:Name='B' Background='Transparent' BorderBrush='Transparent' BorderThickness='1.5' CornerRadius='10' Padding='11,4,11,6'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='{DynamicResource Hover}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
        <Trigger Property='Tag' Value='over'><Setter TargetName='B' Property='BorderBrush' Value='{DynamicResource Accent}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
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
  <Style x:Key='Talk' TargetType='TextBox'>
    <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='CaretBrush' Value='{DynamicResource Ink}'/><Setter Property='FontSize' Value='13.5'/><Setter Property='MinHeight' Value='42'/><Setter Property='MaxHeight' Value='118'/>
    <Setter Property='AcceptsReturn' Value='True'/><Setter Property='TextWrapping' Value='Wrap'/><Setter Property='VerticalScrollBarVisibility' Value='Auto'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='B' Background='{DynamicResource Hover}' BorderBrush='Transparent' BorderThickness='1.5' CornerRadius='12' Padding='11,9,5,10'><ScrollViewer x:Name='PART_ContentHost'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Pick' TargetType='ToggleButton'>
    <Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
      <Border x:Name='B' Background='{DynamicResource Hover}' CornerRadius='10' Padding='10,7,10,9'>
        <DockPanel>
          <Border x:Name='O' DockPanel.Dock='Left' Width='18' Height='18' CornerRadius='5' BorderBrush='{DynamicResource Muted}' BorderThickness='1.5' VerticalAlignment='Top' Margin='0,2,10,0'>
            <Path x:Name='V' Data='M3.4,7.6 L6.3,10.4 L11.6,4.6' Stroke='{DynamicResource OnAccent}' StrokeThickness='1.8' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Opacity='0'/></Border>
          <ContentPresenter/>
        </DockPanel></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='O' Property='BorderBrush' Value='{DynamicResource Ink}'/></Trigger>
        <Trigger Property='IsChecked' Value='True'><Setter TargetName='O' Property='Background' Value='{DynamicResource Accent}'/><Setter TargetName='O' Property='BorderBrush' Value='{DynamicResource Accent}'/><Setter TargetName='V' Property='Opacity' Value='1'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='B' Property='Opacity' Value='0.6'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='6'/><Setter Property='MinWidth' Value='6'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='3' Background='{DynamicResource Muted}' Opacity='0.45'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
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
