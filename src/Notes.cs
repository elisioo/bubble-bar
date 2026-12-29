using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace BubbleBar
{
    public class Note
    {
        public string text { get; set; }
        public string tag { get; set; } = "todo";
        /// <summary>Where the note hangs on the board, and how crooked.</summary>
        public double x { get; set; }
        public double y { get; set; }
        public double tilt { get; set; }
        /// <summary>The day it was written, as yyyy-MM-dd.</summary>
        public string created { get; set; }
        /// <summary>The day it was finished; empty while it is still to do.</summary>
        public string shipped { get; set; } = "";

        /// <summary>The day it goes up on the board, or empty when it is up already.</summary>
        public string from { get; set; } = "";
        /// <summary>When to remind, as yyyy-MM-dd HH:mm, and whether that has happened.</summary>
        public string due { get; set; } = "";
        public bool reminded { get; set; }
        /// <summary>The one being worked on, and the seconds spent on it so far.</summary>
        public bool now { get; set; }
        public double spent { get; set; }
        /// <summary>Just came up on the board, which still has to find it a place.</summary>
        public bool unplaced { get; set; }
        /// <summary>The project it belongs to, or empty. There it hangs in its own place, which is empty until it has found one.</summary>
        public string project { get; set; } = "";
        public double? px { get; set; }
        public double? py { get; set; }
        /// <summary>It will look for a new place wherever it is shown next.</summary>
        public void Lift() { unplaced = true; px = py = null; }

        [ScriptIgnore] public DateTime? DueAt
        {
            get { DateTime d; return DateTime.TryParseExact(due, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null; }
            set { due = value == null ? "" : value.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }
        }
        [ScriptIgnore] public bool Done { get { return !string.IsNullOrEmpty(shipped); } }
    }

    /// <summary>A finished task, remembered for the standup after its note has come down.</summary>
    public class Shipped
    {
        public string text { get; set; }
        public string day { get; set; }
        public string project { get; set; } = "";
    }

    /// <summary>One area of work. Typing any of its words after a # picks it.</summary>
    class Kind
    {
        public string Name; public Color Paper; public string[] Words;

        public static readonly Kind[] All =
        {
            New("todo",     "#F1EEE4", "task", "note"),
            New("frontend", "#8FC7FF", "fe", "front", "ui", "css"),
            New("backend",  "#BFA9FF", "be", "back", "api", "server"),
            New("database", "#FFD970", "db", "sql", "data"),
            New("devops",   "#84E3C8", "ops", "deploy", "ci", "infra"),
            New("bug",      "#FF9F91", "fix", "hotfix"),
        };
        static Kind New(string name, string paper, params string[] words) { return new Kind { Name = name, Paper = Theme.Parse(paper, null), Words = words }; }

        public static Kind Find(string word) { return All.FirstOrDefault(t => t.Name == word || t.Words.Contains(word)); }
        public static Kind Of(Note n) { return Find(n.tag) ?? All[0]; }

        static readonly Regex mark = new Regex(@"(?<!\S)#([a-zA-Z]+)(?!\S)");
        /// <summary>The last known #word in the text, or null.</summary>
        public static Kind In(string text) { return mark.Matches(text).Cast<Match>().Select(m => Find(m.Groups[1].Value.ToLowerInvariant())).LastOrDefault(t => t != null); }
        /// <summary>The text without its known #words. Others, like #123, are part of what the user wrote.</summary>
        public static string Strip(string text)
        {
            var s = mark.Replace(text, m => Find(m.Groups[1].Value.ToLowerInvariant()) == null ? m.Value : "");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
    }

    /// <summary>The notes on the board, kept in notes.json next to the program.</summary>
    class Notes
    {
        public class Saved
        {
            public bool keepOpen { get; set; }
            public bool addWithoutAsking { get; set; }
            /// <summary>Where the user dragged the board to. Empty while it hangs above the bar.</summary>
            public double? boardX { get; set; }
            public double? boardY { get; set; }
            /// <summary>How large the user made the part with the notes. Empty means the usual size.</summary>
            public double? boardWide { get; set; }
            public double? boardHigh { get; set; }
            /// <summary>The projects in the order they were made, and the one the board shows. Empty means all notes.</summary>
            public List<string> projects { get; set; } = new List<string>();
            public string project { get; set; } = "";
            public List<Note> notes { get; set; } = new List<Note>();
            public List<Shipped> history { get; set; } = new List<Shipped>();
        }

        static readonly string file = Path.Combine(Config.Folder, "notes.json");
        Saved data = new Saved();
        string day;
        bool unread;        // the file is there but could not be opened, so it must not be written over

        /// <summary>In the order they overlap: the last one is on top.</summary>
        public List<Note> All { get { return data.notes; } }
        public bool KeepOpen { get { return data.keepOpen; } set { data.keepOpen = value; Save(); } }
        /// <summary>Tasks found in a conversation go on the board at once, if they are clearly the user's.</summary>
        public bool AddWithoutAsking { get { return data.addWithoutAsking; } set { data.addWithoutAsking = value; Save(); } }
        /// <summary>The board's own place on the screen, or null when it belongs above the bar.</summary>
        public Point? BoardSpot
        {
            get { return data.boardX == null || data.boardY == null ? (Point?)null : new Point(data.boardX.Value, data.boardY.Value); }
            set { data.boardX = value == null ? (double?)null : value.Value.X; data.boardY = value == null ? (double?)null : value.Value.Y; Save(); }
        }
        /// <summary>The size the user gave the part with the notes, or null for the usual one. It may be more than the screen has room for.</summary>
        public Size? BoardSize
        {
            get { return !(data.boardWide > 0) || !(data.boardHigh > 0) ? (Size?)null : new Size(data.boardWide.Value, data.boardHigh.Value); }
            set { data.boardWide = value == null ? (double?)null : value.Value.Width; data.boardHigh = value == null ? (double?)null : value.Value.Height; Save(); }
        }
        public int DoneCount { get { return All.Count(n => n.Done); } }
        /// <summary>Planned for a later day, so not on today's board yet.</summary>
        public static bool IsLater(Note n) { return !n.Done && string.CompareOrdinal(n.from, Today) > 0; }
        public int BoardCount { get { return All.Count(n => !IsLater(n)); } }
        /// <summary>The note being worked on, or null.</summary>
        public Note Now { get { return All.FirstOrDefault(n => n.now); } }
        /// <summary>Notes that have come due and that the user has not looked at yet.</summary>
        public readonly List<Note> Alerts = new List<Note>();
        /// <summary>False when the last change could not be written to disk.</summary>
        public bool IsSaved { get; private set; } = true;
        /// <summary>False when a project's folder could not be brought up to date. The notes themselves are safe in notes.json.</summary>
        public bool FoldersSaved { get; private set; } = true;
        public event Action Changed;

        public Notes() { Load(); NewDay(); }

        public static string Key(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        public static string Today { get { return Key(DateTime.Now); } }

        void Load()
        {
            if (!File.Exists(file)) { unread = false; return; }
            string json;
            try { json = File.ReadAllText(file); }
            catch (IOException) { unread = true; return; }
            catch (UnauthorizedAccessException) { unread = true; return; }
            unread = false;
            var meanwhile = data.notes;
            Saved found = null;
            try { found = new JavaScriptSerializer().Deserialize<Saved>(json); } catch (Exception) { }
            if (found == null || found.notes == null)
            {
                // Not readable as notes, perhaps after an edit by hand. Put aside, never thrown away.
                try { File.Copy(file, Path.Combine(Config.Folder, "notes.broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), true); }
                catch (IOException) { unread = true; }
                return;
            }
            found.notes.RemoveAll(n => n == null || string.IsNullOrWhiteSpace(n.text));
            found.notes.AddRange(meanwhile);
            if (found.history == null) found.history = new List<Shipped>();
            found.history.RemoveAll(h => h == null);
            // The file may have been changed by hand: every project once, and no note in one that isn't there.
            var names = (found.projects ?? new List<string>()).Concat(found.notes.Select(n => n.project)).Select(Projects.Clean).Where(p => Projects.FolderName(p) != "").ToList();
            found.projects = names.Where((p, i) => names.FindIndex(q => Projects.Same(p, q)) == i).ToList();
            Func<string, string> known = p => found.projects.Find(q => Projects.Same(p, q)) ?? "";
            foreach (var n in found.notes) n.project = known(n.project);
            foreach (var h in found.history) h.project = known(h.project);
            found.project = known(found.project);
            data = found;
        }

        /// <summary>Written to a second file first, so a power cut can't leave half a list.</summary>
        public void Save()
        {
            try
            {
                if (unread) Load();
                if (unread) throw new IOException();
                var temp = file + ".new";
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(data));
                if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
                IsSaved = true;
            }
            catch (IOException) { IsSaved = false; }
            catch (UnauthorizedAccessException) { IsSaved = false; }
            FoldersSaved = true;
            foreach (var p in data.projects)
                try { Projects.Write(p, All.Where(n => n.project == p), data.history.Where(h => h.project == p)); }
                catch (IOException) { FoldersSaved = false; }
                catch (UnauthorizedAccessException) { FoldersSaved = false; }
            Alerts.RemoveAll(n => n.Done || !All.Contains(n) || !(n.DueAt <= DateTime.Now));
            if (Changed != null) Changed();
        }

        /// <summary>Each morning the finished notes come down. Unfinished ones stay until they are done. True when the date changed.</summary>
        public bool NewDay()
        {
            var today = Today;
            if (day == today) return false;
            day = today;
            bool changed = false;
            foreach (var n in All.Where(n => n.Done && n.shipped != today).ToList()) { All.Remove(n); Remember(n); changed = true; }
            foreach (var n in All.Where(n => !string.IsNullOrEmpty(n.from) && !IsLater(n))) { BringUp(n); changed = true; }
            var old = Key(DateTime.Now.AddDays(-14));
            if (data.history.RemoveAll(h => h.project == "" && string.CompareOrdinal(h.day, old) < 0) > 0) changed = true;
            if (changed) Save();
            return true;
        }

        /// <summary>Puts a planned note on today's board.</summary>
        public static void BringUp(Note n)
        {
            if (string.IsNullOrEmpty(n.from)) return;
            n.from = ""; n.created = Today; n.Lift();
        }

        public static void PutOff(Note n, DateTime now)
        {
            var day = now.Date.AddDays(1);
            n.from = Key(day); n.now = false; n.Lift();
            if (n.DueAt < day) { n.DueAt = day + n.DueAt.Value.TimeOfDay; n.reminded = false; }
        }

        // ---- the note being worked on, and reminders ------------------------------------------

        public void Work(Note n, bool on)
        {
            foreach (var x in All) x.now = false;
            if (on) { BringUp(n); n.now = true; }
            Save();
        }

        readonly System.Diagnostics.Stopwatch sinceTick = System.Diagnostics.Stopwatch.StartNew();
        double unsaved;

        /// <summary>
        /// Called every second or two while the bar is awake. The bar rests when the PC is locked or its screen is off, and a long
        /// gap counts as a few seconds at most, so a night's sleep is never added to a task. True when a note has just come due.
        /// </summary>
        public bool Tick()
        {
            double gap = Math.Min(5, sinceTick.Elapsed.TotalSeconds);
            sinceTick.Restart();
            var on = Now;
            if (on != null) { on.spent += gap; unsaved += gap; }

            var now = DateTime.Now;
            var due = All.Where(n => !n.Done && !n.reminded && !IsLater(n) && n.DueAt <= now).ToList();
            foreach (var n in due) { n.reminded = true; Alerts.Add(n); }
            if (due.Count > 0 || unsaved >= 60) { unsaved = 0; Save(); }
            return due.Count > 0;
        }

        public void Ship(Note n) { n.shipped = Today; n.now = false; n.from = ""; Save(); }
        public void Snooze(Note n) { n.DueAt = DateTime.Now.AddMinutes(10); n.reminded = false; Save(); }
        public void Dismiss(Note n) { if (Alerts.Remove(n) && Changed != null) Changed(); }
        public void Seen() { if (Alerts.Count == 0) return; Alerts.Clear(); if (Changed != null) Changed(); }

        // ---- projects ---------------------------------------------------------------------------

        public IList<string> ProjectNames { get { return data.projects.AsReadOnly(); } }
        /// <summary>The project the board shows, or empty for all notes. New notes go into it.</summary>
        public string Project { get { return data.project; } set { if (data.project == value) return; data.project = value; Save(); } }
        public bool InView(Note n) { return data.project == "" || n.project == data.project; }

        /// <summary>What is wrong with a new name, or null when it can be used.</summary>
        string Wrong(string name, string except)
        {
            if (Projects.FolderName(name) == "") return "Use letters or numbers in the name.";
            return data.projects.Exists(p => p != except && Projects.Same(p, name)) ? "You already have a project with that name." : null;
        }

        /// <summary>Makes a project with its folder, and shows it. Gives back what went wrong, or null.</summary>
        public string AddProject(string name)
        {
            name = Projects.Clean(name);
            var wrong = Wrong(name, null);
            if (wrong != null) return wrong;
            try { Projects.KeepOld(name); }
            catch (IOException) { return "Its folder is in use. Close it and try again."; }
            catch (UnauthorizedAccessException) { return "Windows doesn't allow that folder."; }
            data.projects.Add(name); data.project = name;
            Save();
            return null;
        }

        public string RenameProject(string from, string to)
        {
            to = Projects.Clean(to);
            if (to == from) return null;
            var wrong = Wrong(to, from);
            if (wrong != null) return wrong;
            if (!Projects.Same(from, to) && Directory.Exists(Projects.FolderOf(to))) return "There's already a folder with that name.";
            try { Projects.Move(from, to); }
            catch (IOException) { return "Its folder is in use. Close it and try again."; }
            catch (UnauthorizedAccessException) { return "Its folder is in use. Close it and try again."; }
            data.projects[data.projects.IndexOf(from)] = to;
            foreach (var n in All.Where(n => n.project == from)) n.project = to;
            foreach (var h in data.history.Where(h => h.project == from)) h.project = to;
            if (data.project == from) data.project = to;
            Save();
            return null;
        }

        /// <summary>Takes a project off the list. Its notes stay under all notes, and its folder stays on the disk. The result undoes it.</summary>
        public Action RemoveProject(string name)
        {
            int at = data.projects.IndexOf(name);
            var its = All.Where(n => n.project == name).ToList(); var old = data.history.Where(h => h.project == name).ToList();
            bool open = data.project == name;
            data.projects.RemoveAt(at);
            foreach (var n in its) n.project = "";
            foreach (var h in old) h.project = "";
            if (open) data.project = "";
            Save();
            return () =>
            {
                if (data.projects.Exists(p => Projects.Same(p, name))) return;
                data.projects.Insert(Math.Min(at, data.projects.Count), name);
                foreach (var n in its) if (n.project == "") n.project = name;
                foreach (var h in old) h.project = name;
                if (open) data.project = name;
                Save();
            };
        }

        // ---- standup ----------------------------------------------------------------------------

        public Shipped Remember(Note n) { var h = new Shipped { text = n.text, day = n.shipped, project = n.project }; data.history.Add(h); return h; }
        public void Forget(Shipped h) { data.history.Remove(h); }

        /// <summary>What was finished on the last working day, what is finished today and what is next, for the project on the board. Null when there is nothing to tell.</summary>
        public string Standup()
        {
            var now = DateTime.Now; var today = Today;
            var parts = new List<string>();
            Action<string, IEnumerable<string>> add = (head, lines) => { var l = lines.ToList(); if (l.Count > 0) parts.Add(head + "\r\n" + string.Join("\r\n", l.Select(x => "\u2022 " + x))); };

            var old = Key(now.AddDays(-14));
            var history = data.history.Where(h => (data.project == "" || h.project == data.project) && string.CompareOrdinal(h.day, old) >= 0).ToList();
            var last = history.Where(h => string.CompareOrdinal(h.day, today) < 0).Select(h => h.day).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault();
            DateTime day;
            if (last != null && DateTime.TryParseExact(last, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
            {
                int ago = (now.Date - day).Days;
                add((ago == 1 ? "Yesterday" : ago < 7 ? "On " + day.ToString("dddd") : "On " + day.ToString("d MMMM")) + " I shipped:", history.Where(h => h.day == last).Select(h => h.text));
            }
            add("Already shipped today:", history.Where(h => h.day == today).Select(h => h.text).Concat(All.Where(n => n.Done && InView(n)).Select(n => n.text)));
            add("Today I'm on:", All.Where(n => InView(n) && !n.Done && !IsLater(n)).OrderBy(n => !n.now).ThenBy(n => n.DueAt ?? DateTime.MaxValue).Select(n => n.text));
            return parts.Count == 0 ? null : string.Join("\r\n\r\n", parts);
        }

        /// <summary>"since Mon" on a note from an earlier day, or null on today's.</summary>
        public static string Since(Note n)
        {
            DateTime d;
            if (!DateTime.TryParseExact(n.created, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || d >= DateTime.Now.Date) return null;
            return "since " + d.ToString((DateTime.Now.Date - d).TotalDays < 7 ? "ddd" : "d MMM");
        }
    }

    /// <summary>
    /// A small sticky note that fills up, like a glass, as today's tasks get done.
    /// Next to it: a task that is due, or else the one being worked on, or else just the count.
    /// </summary>
    class NotesBubble
    {
        public readonly Grid Root;
        /// <summary>Turns over to make the bubble hop. The water designs watch it.</summary>
        public bool Flip { get; private set; }
        readonly Theme t; readonly Notes notes; readonly bool still;
        readonly TextBlock count, title, under;
        readonly StackPanel row, words;
        readonly ScaleTransform level = new ScaleTransform(1, 0);
        readonly TranslateTransform hop = new TranslateTransform();
        int done; double filled = -1;

        const string Paper = "M4.5,1 H15.5 A3.5,3.5 0 0 1 19,4.5 V12 L12,19 H4.5 A3.5,3.5 0 0 1 1,15.5 V4.5 A3.5,3.5 0 0 1 4.5,1 Z";

        /// <param name="noWater">The design has no water to make it hop, so the bubble's content does it by itself.</param>
        public NotesBubble(Theme theme, Notes list, Action open, bool noWater)
        {
            t = theme; notes = list; still = noWater; done = notes.DoneCount;
            var icon = new Grid { Width = 20, Height = 20 };
            var water = new Rectangle { Fill = t.Accent, RenderTransform = level, RenderTransformOrigin = new Point(0, 1) };
            icon.Children.Add(new Border { Child = water, Clip = Geometry.Parse(Paper) });
            icon.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(Paper + " M19,12 H14.5 A2.5,2.5 0 0 0 12,14.5 V19"), Stroke = t.Text, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round });

            count = t.Label(13, t.Text, true); count.Margin = new Thickness(9, 0, 0, 0);
            title = t.Label(12.5, t.Text, true); title.MaxWidth = 150; title.TextTrimming = TextTrimming.CharacterEllipsis;
            under = t.Label(11, t.Muted);
            words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0) };
            words.Children.Add(title); words.Children.Add(under);
            row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, RenderTransform = hop };
            row.Children.Add(icon); row.Children.Add(words); row.Children.Add(count);
            Root = t.Pill(40, new Thickness(12, 0, 12, 0), row);
            Root.MouseLeftButtonUp += (s, e) => open();
            Update();
        }

        public void Hop()
        {
            Flip = !Flip;
            if (still) hop.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(-7, 0, TimeSpan.FromMilliseconds(520)) { EasingFunction = new System.Windows.Media.Animation.BounceEase { Bounces = 2, Bounciness = 2.5 } });
        }

        public void Update()
        {
            int all = notes.BoardCount, now = notes.DoneCount;
            if (now > done) Flip = !Flip;
            done = now;
            double fill = all == 0 ? 0 : (double)now / all;
            if (fill != filled) { filled = fill; Theme.To(level, ScaleTransform.ScaleYProperty, fill, 450); }

            string score = now + "/" + all;
            Note due = notes.Alerts.FirstOrDefault(), on = notes.Now, show = due ?? on;
            words.Visibility = show == null ? Visibility.Collapsed : Visibility.Visible;
            count.Visibility = show != null || all == 0 ? Visibility.Collapsed : Visibility.Visible;
            count.Text = score;
            count.Foreground = all > 0 && now == all ? t.Accent : t.Text;
            if (show != null)
            {
                title.Text = show.text;
                title.Foreground = due != null ? t.Warm : t.Text;
                under.Text = due == null ? When.Spent(on.spent) + "  \u00B7  " + score
                           : (due.DueAt.Value.Date < DateTime.Now.Date ? "late" : "due " + When.Clock(due.DueAt.Value)) + (notes.Alerts.Count > 1 ? ", " + (notes.Alerts.Count - 1) + " more" : "");
            }
            row.ToolTip = show != null ? (due != null ? "Due: " : "Working on: ") + show.text
                        : all == 0 ? "Today's board. Click to pin your first task" : now == all ? "Everything on today's board is done" : (all - now) + " to do. Click for today's board";
        }
    }
}
