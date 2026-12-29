using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BubbleBar
{
    /// <summary>
    /// The chat next to the board: paste a conversation, and the AI looks for the user's tasks in it. Nothing goes on the board
    /// without a yes, unless the user chose otherwise. It outlives the board's window, because copying from another app closes that,
    /// but it is never written to disk.
    /// </summary>
    class Chat
    {
        class Said
        {
            public bool Mine, Trouble, Settled;         // Settled: the question about these tasks has been answered
            public string Text, Again;                  // Again: what to send once more after something went wrong
            public List<Ai.Found> Tasks;
            public List<Note> Added;
        }

        const int Most = 20000;                         // characters; several days of a busy channel
        readonly Notes notes;
        readonly List<Said> said = new List<Said>();
        string draft = "", before;                      // before: the last conversation, for a remark like "I'm Dana"
        CancellationTokenSource asking;

        public bool Showing;
        /// <summary>Set by the open board: draw the chat again, drop these notes in, open the AI settings, close the chat.</summary>
        public Action Changed, Connect, Hide;
        public Action<List<Note>> Pinned;

        public Chat(Notes list) { notes = list; }
        void Update() { if (Changed != null) Changed(); }

        // ---- asking ----------------------------------------------------------------------

        async void Send(string text)
        {
            text = text.Trim();
            if (text == "" || asking != null) return;
            if (!Ai.Ready) { Update(); return; }
            if (text.Length > Most)
            {
                said.Add(new Said { Text = "That's too long to read at once. Paste the part that matters, up to about " + Most.ToString("N0") + " characters.", Trouble = true });
                Update();
                return;
            }
            draft = "";
            said.Add(new Said { Mine = true, Text = text });
            // A short line may be a remark about the last conversation. A longer one stands on its own.
            var open = said.LastOrDefault(s => s.Tasks != null && !s.Settled);
            bool remark = before != null && text.Length <= 300 && text.Count(c => c == '\n') < 3;
            var mine = asking = new CancellationTokenSource();
            Update();
            try
            {
                var found = await Ai.ReadChat(text, remark ? before : null, remark && open != null ? open.Tasks : null, notes.All.Where(n => !n.Done).Take(40).Select(n => n.text).ToList(), mine.Token);
                if (asking != mine) return;
                asking = null;
                if (!remark || !found.Changes && found.Tasks.Count > 0) before = text;
                if (remark && open != null && !open.Settled && found.Changes) said.Remove(open);
                Answer(found);
            }
            catch (AiError e)
            {
                if (asking != mine) return;
                asking = null;
                said.Add(new Said { Text = e.Message, Trouble = true, Again = text });
            }
            Update();
        }

        void Answer(Ai.Reading found)
        {
            var sure = notes.AddWithoutAsking ? found.Tasks.Where(f => f.Sure).ToList() : new List<Ai.Found>();
            var rest = found.Tasks.Except(sure).ToList();
            if (!rest.Exists(f => f.Sure)) rest.ForEach(f => f.On = true);      // nothing better to tick
            if (sure.Count > 0)
            {
                var s = new Said { Text = found.Reply, Tasks = sure };
                said.Add(s);
                Pin(s);
            }
            if (rest.Count > 0)
                said.Add(new Said { Tasks = rest, Text = sure.Count > 0 || !rest.Exists(f => f.Sure)
                    ? (sure.Count > 0 ? "" : found.Reply + " ") + "I'm not sure " + (rest.Count == 1 ? "this one is" : "these are") + " yours. Want me to add " + (rest.Count == 1 ? "it?" : "them?")
                    : found.Reply + " Want me to add " + (rest.Count == 1 ? "this?" : "these?") });
            if (found.Tasks.Count == 0) said.Add(new Said { Text = found.Reply });
        }

        void Stop() { if (asking == null) return; asking.Cancel(); asking = null; said.Add(new Said { Text = "Stopped.", Again = said.Last(s => s.Mine).Text }); Update(); }

        void Clear() { if (asking != null) { asking.Cancel(); asking = null; } said.Clear(); before = null; draft = ""; Update(); }

        /// <summary>Puts the ticked tasks on the board.</summary>
        void Pin(Said s)
        {
            var now = DateTime.Now;
            s.Added = s.Tasks.Where(f => f.On).Select(f => new Note { text = f.Text, tag = f.Tag, created = Notes.Today, DueAt = f.Due, reminded = f.Due <= now, tilt = Board.Crooked(), unplaced = true, project = notes.Project }).ToList();
            s.Settled = true;
            notes.All.AddRange(s.Added);
            notes.Save();
            if (Pinned != null) Pinned(s.Added);
        }

        void Unpin(Said s)
        {
            notes.All.RemoveAll(n => s.Added.Contains(n) && !n.Done);
            s.Added = null; s.Settled = false;
            notes.Save();
            if (Pinned != null) Pinned(new List<Note>());
        }

        // ---- how it looks -------------------------------------------------------------------

        TextBox input;
        public void Focus() { if (input != null) { input.Focus(); input.CaretIndex = input.Text.Length; } }

        /// <summary>Draws the chat for the board that is open. The styles come from that board.</summary>
        public UIElement View(Theme t, Func<string, Style> style)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Func<string, string, string, Action, Button> button = (kind, text, name, act) =>
            {
                var b = new Button { Style = style(kind), Content = text };
                if (name != null) { b.ToolTip = name; AutomationProperties.SetName(b, name); }
                b.Click += (s, e) => act();
                return b;
            };
            Func<double, Brush, string, TextBlock> words = (size, color, text) => { var w = t.Label(size, color); w.Text = text; w.TextWrapping = TextWrapping.Wrap; w.LineHeight = size * 1.45; return w; };

            var head = new DockPanel { Height = 34 };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            var auto = new ToggleButton { Style = style("View"), Content = "Add without asking", IsChecked = notes.AddWithoutAsking, VerticalAlignment = VerticalAlignment.Center, ToolTip = "On: tasks that are clearly yours go straight on the board.\nOff: you're asked first." };
            auto.Click += (s, e) => notes.AddWithoutAsking = auto.IsChecked == true;
            tools.Children.Add(auto);
            if (said.Count > 0) tools.Children.Add(button("Icon", "\uE74D", "Clear the chat", Clear));
            tools.Children.Add(button("Icon", "\uE711", "Close the chat", () => { if (Hide != null) Hide(); }));
            DockPanel.SetDock(tools, System.Windows.Controls.Dock.Right);
            head.Children.Add(tools); var name0 = t.Label(15, t.Text, true); name0.Text = "Chat"; head.Children.Add(name0);
            g.Children.Add(head);

            var list = new StackPanel { Margin = new Thickness(0, 6, 8, 6) };
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            AutomationProperties.SetLiveSetting(list, AutomationLiveSetting.Polite);
            Grid.SetRow(scroll, 1); g.Children.Add(scroll);
            bool ready = Ai.Ready;
            if (said.Count == 0 || !ready)
                list.Children.Add(words(13.5, t.Muted, !ready ? "Connect an AI first. Then paste a conversation here, and it looks for your tasks."
                    : "Paste a conversation from Slack or anywhere else. I'll look for what you need to do, " + (notes.AddWithoutAsking ? "and put it on the board." : "and ask before I add it.")));
            if (!ready)
            {
                var c = button("Soft", "Choose an AI", null, () => { if (Connect != null) Connect(); });
                c.HorizontalAlignment = HorizontalAlignment.Left; c.Margin = new Thickness(0, 10, 0, 6);
                list.Children.Add(c);
            }
            foreach (var one in said) list.Children.Add(Draw(one, t, style, button, words));
            if (asking != null)
            {
                var wait = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                wait.Children.Add(words(13.5, t.Muted, "Reading it"));
                var stop = button("Link", "Stop", null, Stop); stop.Margin = new Thickness(6, 0, 0, 0);
                wait.Children.Add(stop); list.Children.Add(wait);
            }
            scroll.Loaded += (s, e) => scroll.ScrollToEnd();

            var foot = new StackPanel();
            Grid.SetRow(foot, 2); g.Children.Add(foot);
            input = new TextBox { Style = style("Talk"), Text = draft, IsEnabled = ready };
            AutomationProperties.SetName(input, "Paste a conversation");
            var hint = words(13.5, t.Muted, said.Count == 0 ? "Paste a conversation here" : "Paste another one, or say what to change");
            hint.Margin = new Thickness(14, 0, 8, 1); hint.IsHitTestVisible = false;
            Action look = () => hint.Visibility = input.Text == "" ? Visibility.Visible : Visibility.Hidden;
            look();
            input.TextChanged += (s, e) => { draft = input.Text; look(); };
            input.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
                e.Handled = true; Send(input.Text);
            };
            var cell = new Grid(); cell.Children.Add(input); cell.Children.Add(hint);
            foot.Children.Add(cell);
            var under = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var go = button("Main", "Find my tasks", null, () => Send(input.Text)); go.IsEnabled = ready && asking == null;
            DockPanel.SetDock(go, System.Windows.Controls.Dock.Right); under.Children.Add(go);
            var where = words(11.5, t.Muted, ready ? "Goes to " + Ai.Name + ", with your open notes." : ""); where.Margin = new Thickness(2, 0, 10, 0);
            under.Children.Add(where);
            foot.Children.Add(under);
            return g;
        }

        UIElement Draw(Said one, Theme t, Func<string, Style> style, Func<string, string, string, Action, Button> button, Func<double, Brush, string, TextBlock> words)
        {
            if (one.Mine)
            {
                var w = words(13, t.Text, one.Text); w.MaxHeight = 13 * 1.45 * 4; w.TextTrimming = TextTrimming.CharacterEllipsis;
                return new Border { Child = w, Background = t.Hover, CornerRadius = new CornerRadius(12, 12, 3, 12), Padding = new Thickness(12, 7, 12, 9), Margin = new Thickness(36, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            }
            var box = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            box.Children.Add(words(13.5, one.Trouble ? t.Warm : t.Text, one.Text));
            if (one.Again != null)
            {
                var again = button("Link", "Try again", null, () =>
                {
                    int at = said.IndexOf(one);
                    if (asking != null || at < 0) return;
                    said.RemoveAt(at);
                    if (at > 0 && said[at - 1].Mine) said.RemoveAt(at - 1);
                    Send(one.Again);
                });
                again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(-7, 4, 0, 0);
                box.Children.Add(again);
            }
            if (one.Tasks == null) return box;

            var add = button("Main", "", null, () => { Pin(one); Update(); });
            Action count = () => { int n = one.Tasks.Count(f => f.On); add.Content = n == 0 ? "Add" : "Add " + n; add.IsEnabled = n > 0; };
            foreach (var f in one.Tasks)
            {
                var task = f;
                var text = new StackPanel();
                text.Children.Add(words(13.5, t.Text, task.Text));
                var about = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
                about.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2.5), Background = Theme.Solid(Kind.Find(task.Tag).Paper), Margin = new Thickness(0, 1, 6, 0) });
                var more = "#" + task.Tag + (task.Due == null ? "" : "  \u00B7  " + new When { At = task.Due }.Describe(DateTime.Now)) + (task.From == "" ? "" : "  \u00B7  from " + task.From);
                var small = t.Label(11.5, t.Muted); small.Text = more; small.TextTrimming = TextTrimming.CharacterEllipsis; small.MaxWidth = 225;
                about.Children.Add(small);
                text.Children.Add(about);
                var row = new ToggleButton { Style = style("Pick"), Content = text, IsChecked = one.Added == null ? task.On : one.Tasks.Where(x => x.On).Contains(task), IsEnabled = !one.Settled, Margin = new Thickness(0, 6, 0, 0) };
                AutomationProperties.SetName(row, task.Text + ", " + more);
                row.Click += (s, e) => { task.On = row.IsChecked == true; count(); };
                box.Children.Add(row);
            }
            var end = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 4) };
            if (!one.Settled)
            {
                count(); add.Height = 34; add.FontSize = 13;
                end.Children.Add(add);
                var no = button("Link", "No thanks", null, () => { one.Settled = true; Update(); }); no.Margin = new Thickness(6, 0, 0, 0);
                end.Children.Add(no);
            }
            else if (one.Added != null)
            {
                end.Children.Add(words(13, t.Muted, one.Added.Count == 1 ? "Added to the board." : "Added " + one.Added.Count + " to the board."));
                if (one.Added.Exists(n => notes.All.Contains(n) && !n.Done)) end.Children.Add(button("Link", "Undo", null, () => { Unpin(one); Update(); }));
            }
            else end.Children.Add(words(13, t.Muted, "Not added."));
            box.Children.Add(end);
            return box;
        }
    }
}
