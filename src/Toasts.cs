using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BubbleBar
{
    /// <summary>
    /// Reminders as cards in the corner of the screen. They show the notes that have come due and stay until something is done
    /// with them. The window never takes the keyboard, so a reminder can't swallow what is being typed somewhere else.
    /// </summary>
    class Toasts : Window
    {
        const double Wide = 372, Room = 22;     // Room is the space around a card for its shadow
        const int Most = 3;                     // the next one waits until there is space

        readonly Notes notes;
        readonly Action openBoard, changed;
        readonly StackPanel list = new StackPanel();
        readonly Dictionary<Note, FrameworkElement> cards = new Dictionary<Note, FrameworkElement>();
        Theme t;
        double edge;
        bool atTop;

        /// <param name="noteChanged">Called after a button here has changed a note, so an open board can show it.</param>
        public Toasts(Theme theme, Notes source, Action open, Action noteChanged)
        {
            notes = source; openBoard = open; changed = noteChanged;
            Title = "Reminder";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true;
            SizeToContent = SizeToContent.Height; Width = Wide + 2 * Room;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            Content = list;
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
            };
            SizeChanged += (s, e) => Stay();
            t = theme; Resources = Board.Look(t);      // Sync adds the cards once the window is up, so that they are seen sliding in
        }

        public void Restyle(Theme theme)
        {
            t = theme;
            Resources = Board.Look(t);
            cards.Clear(); list.Children.Clear();
            foreach (var n in notes.Alerts.Take(Most)) Show(n, false);
        }

        /// <summary>Against the right side of the screen, growing up from just above the bar, or down from the top.</summary>
        public void Place(double y, bool top) { edge = y; atTop = top; Stay(); }
        void Stay()
        {
            Left = SystemParameters.PrimaryScreenWidth - Width + Room - 14;
            Top = atTop ? edge - Room : edge - ActualHeight + Room;
        }

        /// <summary>Makes the cards match the notes that are due.</summary>
        public void Sync()
        {
            foreach (var n in cards.Keys.Except(notes.Alerts).ToList()) Leave(n);
            foreach (var n in notes.Alerts.Take(Most)) if (!cards.ContainsKey(n)) Show(n, true);
        }

        void Show(Note n, bool slide)
        {
            var card = Card(n, slide);
            cards[n] = card;
            list.Children.Add(card);
            if (!slide) return;
            var move = new TranslateTransform();
            card.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(atTop ? -Room : Room, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }

        void Leave(Note n)
        {
            var card = cards[n];
            cards.Remove(n);
            card.IsHitTestVisible = false;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170));
            fade.Completed += (s, e) => { list.Children.Remove(card); if (list.Children.Count == 0) Close(); };
            card.BeginAnimation(OpacityProperty, fade);
        }

        FrameworkElement Card(Note n, bool ring)
        {
            var now = DateTime.Now; var due = n.DueAt ?? now;
            var g = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // The bell sits on the note's own color, so the kind of work is clear at a glance.
            var swing = new RotateTransform();
            var bell = t.Glyph("\uEA8F", 17, Theme.Solid(Color.FromRgb(0x17, 0x20, 0x1E)));
            bell.HorizontalAlignment = HorizontalAlignment.Center; bell.RenderTransform = swing; bell.RenderTransformOrigin = new Point(0.5, 0.1);
            g.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = Theme.Solid(Kind.Of(n).Paper), Child = bell, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            if (ring)
            {
                var a = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(350), RepeatBehavior = new RepeatBehavior(3), Duration = TimeSpan.FromMilliseconds(1400) };
                var angles = new[] { 0, 20, -17, 13, -9, 5, 0 };
                for (int i = 0; i < angles.Length; i++) a.KeyFrames.Add(new EasingDoubleKeyFrame(angles[i], TimeSpan.FromMilliseconds(i * 95), new SineEase { EasingMode = EasingMode.EaseInOut }));
                swing.BeginAnimation(RotateTransform.AngleProperty, a);
            }

            var words = new StackPanel();
            var title = t.Label(14, t.Text, true); title.Text = n.text; title.TextWrapping = TextWrapping.Wrap; title.TextTrimming = TextTrimming.CharacterEllipsis; title.LineHeight = 20; title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; title.MaxHeight = 42; title.ToolTip = n.text;
            var about = t.Label(13, t.Muted); about.Margin = new Thickness(0, 2, 0, 12);
            about.Text = (due.Date == now.Date ? "Due at " + When.Clock(due) : "Was due " + When.DayName(due, now, false) + " at " + When.Clock(due)) + "  \u00B7  " + (n.project != "" ? n.project : "#" + Kind.Of(n).Name); about.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(title); words.Children.Add(about);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Action("Ship it", "Main", () => notes.Ship(n)));
            var later = Action("In 10 minutes", "Outline", () => notes.Snooze(n));
            later.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(later);
            words.Children.Add(buttons);
            Grid.SetColumn(words, 1); g.Children.Add(words);

            var close = new Button { Style = (Style)FindResource("Icon"), Content = "\uE711", FontSize = 11, Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, -5, -6, 0), ToolTip = "Dismiss" };
            AutomationProperties.SetName(close, "Dismiss");
            close.Click += (s, e) => notes.Dismiss(n);
            Grid.SetColumn(close, 2); g.Children.Add(close);

            g.MouseLeftButtonUp += (s, e) => openBoard();      // buttons keep their own clicks
            var card = t.Card(g, new Thickness(16, 16, 16, 16), 14, Room);
            // Cards sit closer together than their shadows would allow.
            card.Margin = new Thickness(Room, Room, Room, Room);
            if (list.Children.Count > 0) card.Margin = new Thickness(Room, 10 - Room, Room, Room);
            AutomationProperties.SetName(card, "Reminder: " + n.text);
            return card;
        }

        Button Action(string text, string style, Action act)
        {
            var b = new Button { Content = text, Style = (Style)FindResource(style), Height = 32, FontSize = 12.5 };
            b.Click += (s, e) => { act(); changed(); };
            return b;
        }
    }
}
