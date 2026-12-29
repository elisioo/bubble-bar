using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BubbleBar
{
    /// <summary>
    /// A real folder for every project, with its tasks in a file that any editor can read.
    /// They live in the user's own folder and not in Documents, which Windows often copies to OneDrive.
    /// </summary>
    static class Projects
    {
        public static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bubble Bar");
        const string FileName = "Tasks.md";
        const string Mine = "<!-- Bubble Bar never changes anything below this line. -->";
        static readonly Dictionary<string, string> written = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Clean(string name) { return Regex.Replace(name ?? "", @"\s+", " ").Trim(); }

        /// <summary>The name as Windows allows it for a folder, or empty when nothing is left of it.</summary>
        public static string FolderName(string name)
        {
            var bad = Path.GetInvalidFileNameChars();
            var s = Clean(new string(Clean(name).Select(c => bad.Contains(c) ? ' ' : c).ToArray())).TrimEnd('.', ' ');
            return Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$", RegexOptions.IgnoreCase) ? "_" + s : s;
        }
        public static string FolderOf(string name) { return Path.Combine(Root, FolderName(name)); }
        public static bool Same(string a, string b) { return string.Equals(FolderName(a), FolderName(b), StringComparison.OrdinalIgnoreCase); }

        /// <summary>For a new project whose folder is there already, from an earlier project: its old list is kept next to the new one.</summary>
        public static void KeepOld(string name)
        {
            var file = Path.Combine(FolderOf(name), FileName);
            if (File.Exists(file)) File.Copy(file, Path.Combine(FolderOf(name), "Tasks kept " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + ".md"), true);
        }

        /// <summary>Gives the folder its new name. Fails when it is in use, or when there is another one with that name.</summary>
        public static void Move(string from, string to)
        {
            written.Remove(from);
            if (!Same(from, to) && Directory.Exists(FolderOf(from))) Directory.Move(FolderOf(from), FolderOf(to));
        }

        /// <summary>Writes the project's tasks to its folder if anything changed. What the user wrote below the line stays.</summary>
        public static void Write(string name, IEnumerable<Note> notes, IEnumerable<Shipped> history)
        {
            string folder = FolderOf(name), file = Path.Combine(folder, FileName), text = Text(name, notes.ToList(), history), last;
            bool there = File.Exists(file);
            if (there && written.TryGetValue(name, out last) && last == text) return;
            Directory.CreateDirectory(folder);
            string own = Mine + "\r\n\r\n## My own notes\r\n\r\n";
            if (there)
            {
                var old = File.ReadAllText(file);
                int at = old.IndexOf(Mine, StringComparison.Ordinal);
                if (at >= 0) own = old.Substring(at); else if (old.Trim() != "") KeepOld(name);
            }
            var temp = file + ".new";
            File.WriteAllText(temp, text + own, new UTF8Encoding(false));
            if (there) File.Replace(temp, file, null); else File.Move(temp, file);
            written[name] = text;
        }

        static string Text(string name, List<Note> notes, IEnumerable<Shipped> history)
        {
            var s = new StringBuilder("# " + name + "\r\n\r\nBubble Bar keeps this list up to date. Change the tasks on the board, and write your own notes at the bottom.\r\n\r\n");
            Action<string, IEnumerable<string>> part = (head, lines) => { var l = lines.ToList(); if (l.Count > 0) s.Append("## " + head + "\r\n\r\n" + string.Join("\r\n", l) + "\r\n\r\n"); };
            Func<Note, string> open = n => "- [ ] " + n.text + " #" + Kind.Of(n).Name + (n.now ? " (working on it now)" : "") + (n.DueAt == null ? "" : " (due " + n.due + ")") + (Notes.IsLater(n) ? " (comes up " + n.from + ")" : "");
            part("To do", notes.Where(n => !n.Done && !Notes.IsLater(n)).OrderBy(n => n.created, StringComparer.Ordinal).Select(open));
            part("Later", notes.Where(Notes.IsLater).OrderBy(n => n.from, StringComparer.Ordinal).Select(open));
            part("Shipped", notes.Where(n => n.Done).Select(n => new Shipped { text = n.text, day = n.shipped }).Concat(history).OrderByDescending(h => h.day, StringComparer.Ordinal).Select(h => "- [x] " + h.day + " " + h.text));
            return s.ToString();
        }

        /// <summary>Shows the folder in File Explorer.</summary>
        public static Action<string> Open = name => { Directory.CreateDirectory(FolderOf(name)); Process.Start(new ProcessStartInfo(FolderOf(name)) { UseShellExecute = true }); };
    }
}
