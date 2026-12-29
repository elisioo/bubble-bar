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

        [ScriptIgnore] public bool Done { get { return !string.IsNullOrEmpty(shipped); } }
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
            /// <summary>Where the user dragged the board to. Empty while it hangs above the bar.</summary>
            public double? boardX { get; set; }
            public double? boardY { get; set; }
            public List<Note> notes { get; set; } = new List<Note>();
        }

        static readonly string file = Path.Combine(Config.Folder, "notes.json");
        Saved data = new Saved();
        string day;
        bool unread;        // the file is there but could not be opened, so it must not be written over

        /// <summary>In the order they overlap: the last one is on top.</summary>
        public List<Note> All { get { return data.notes; } }
        public bool KeepOpen { get { return data.keepOpen; } set { data.keepOpen = value; Save(); } }
        /// <summary>The board's own place on the screen, or null when it belongs above the bar.</summary>
        public Point? BoardSpot
        {
            get { return data.boardX == null || data.boardY == null ? (Point?)null : new Point(data.boardX.Value, data.boardY.Value); }
            set { data.boardX = value == null ? (double?)null : value.Value.X; data.boardY = value == null ? (double?)null : value.Value.Y; Save(); }
        }
        public int DoneCount { get { return All.Count(n => n.Done); } }
        /// <summary>False when the last change could not be written to disk.</summary>
        public bool IsSaved { get; private set; } = true;
        public event Action Changed;

        public Notes() { Load(); NewDay(); }

        public static string Today { get { return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); } }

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
            if (Changed != null) Changed();
        }

        /// <summary>Each morning the finished notes come down. Unfinished ones stay until they are done. True when the date changed.</summary>
        public bool NewDay()
        {
            var today = Today;
            if (day == today) return false;
            day = today;
            if (All.RemoveAll(n => n.Done && n.shipped != today) > 0) Save();
            return true;
        }

        /// <summary>"since Mon" on a note from an earlier day, or null on today's.</summary>
        public static string Since(Note n)
        {
            DateTime d;
            if (!DateTime.TryParseExact(n.created, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || d >= DateTime.Now.Date) return null;
            return "since " + d.ToString((DateTime.Now.Date - d).TotalDays < 7 ? "ddd" : "d MMM");
        }
    }

    /// <summary>A small sticky note that fills up, like a glass, as today's tasks get done.</summary>
    class NotesBubble
    {
        public readonly Grid Root;
        /// <summary>Turns over each time a task is finished. The water design sees the change and makes the bubble hop.</summary>
        public bool Flip { get; private set; }
        readonly Theme t; readonly Notes notes;
        readonly TextBlock count;
        readonly ScaleTransform level = new ScaleTransform(1, 0);
        readonly StackPanel row;
        int done;

        const string Paper = "M4.5,1 H15.5 A3.5,3.5 0 0 1 19,4.5 V12 L12,19 H4.5 A3.5,3.5 0 0 1 1,15.5 V4.5 A3.5,3.5 0 0 1 4.5,1 Z";

        public NotesBubble(Theme theme, Notes list, Action open)
        {
            t = theme; notes = list; done = notes.DoneCount;
            var icon = new Grid { Width = 20, Height = 20 };
            var water = new Rectangle { Fill = t.Accent, RenderTransform = level, RenderTransformOrigin = new Point(0, 1) };
            icon.Children.Add(new Border { Child = water, Clip = Geometry.Parse(Paper) });
            icon.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(Paper + " M19,12 H14.5 A2.5,2.5 0 0 0 12,14.5 V19"), Stroke = t.Text, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round });

            count = t.Label(13, t.Text, true); count.Margin = new Thickness(9, 0, 0, 0);
            row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            row.Children.Add(icon); row.Children.Add(count);
            Root = t.Pill(40, new Thickness(12, 0, 12, 0), row);
            Root.MouseLeftButtonUp += (s, e) => open();
            Update();
        }

        public void Update()
        {
            int all = notes.All.Count, now = notes.DoneCount;
            if (now > done) Flip = !Flip;
            done = now;
            count.Text = now + "/" + all;
            count.Visibility = all == 0 ? Visibility.Collapsed : Visibility.Visible;
            count.Foreground = all > 0 && now == all ? t.Accent : t.Text;
            Theme.To(level, ScaleTransform.ScaleYProperty, all == 0 ? 0 : (double)now / all, 450);
            var next = notes.All.FirstOrDefault(n => !n.Done);
            row.ToolTip = all == 0 ? "Today's board. Click to pin your first task" : next == null ? "Everything on today's board is done" : (all - now) + " to do. Click for today's board";
        }
    }
}
