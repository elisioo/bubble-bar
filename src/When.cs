using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BubbleBar
{
    /// <summary>
    /// Days and times typed as part of a task: "deploy to staging 3pm", "call the client tomorrow", "invoice by friday".
    /// Only words at the start or the end count, so "the 3am job crashes" stays an ordinary sentence.
    /// </summary>
    class When
    {
        public string Rest;             // the task without those words
        public DateTime? Day;           // stays off the board until this day
        public DateTime? At;            // reminds at this moment

        /// <summary>Set from the bar's own clock setting.</summary>
        public static bool Clock24;

        const string TimeWords = @"(?:(?:at|by|@)\s*)?(?:(?<h>1[0-2]|0?[1-9])(?::(?<m>[0-5]\d))?\s?(?<half>am|pm)|(?<h24>[01]?\d|2[0-3]):(?<m24>[0-5]\d))";
        const string SpanWords = @"in\s+(?<n>\d{1,3})\s?(?<unit>m|mins?|minutes?|h|hrs?|hours?)";
        const string DayWords = @"(?:(?<how>on|by)\s+)?(?:(?<rel>today|tomorrow|next\s+week)|(?<next>next\s+)?(?:(?<wd>mon|fri|sun)(?:day)?|(?<wd>tue)(?:s|sday)?|(?<wd>wed)(?:nesday)?|(?<wd>thu)(?:r|rs|rsday)?|(?<wd>sat)(?:urday)?))";
        static readonly Regex time = Edge(TimeWords), span = Edge(SpanWords), day = Edge(DayWords);
        static Regex Edge(string words) { return new Regex(@"(?:^(?:" + words + @")[\s,]+(?=\S))|(?:(?<=\S)[\s,]+(?:" + words + @")$)", RegexOptions.IgnoreCase); }

        /// <summary>Null when the text names no day or time.</summary>
        public static When Read(string text, DateTime now)
        {
            var w = new When { Rest = text.Trim() };
            DateTime? date = null; TimeSpan? clock = null;
            bool by = false, any = false;
            for (bool again = true; again;)
            {
                again = false;
                Match m;
                if (clock == null && w.At == null && (m = time.Match(w.Rest)).Success)
                {
                    int h = m.Groups["h"].Success ? int.Parse(m.Groups["h"].Value) % 12 + (m.Groups["half"].Value.ToLowerInvariant() == "pm" ? 12 : 0) : int.Parse(m.Groups["h24"].Value);
                    string min = m.Groups["h"].Success ? m.Groups["m"].Value : m.Groups["m24"].Value;
                    clock = new TimeSpan(h, min == "" ? 0 : int.Parse(min), 0);
                    w.Cut(m); again = any = true;
                }
                else if (clock == null && w.At == null && date == null && (m = span.Match(w.Rest)).Success)
                {
                    int n = int.Parse(m.Groups["n"].Value);
                    var at = now.AddMinutes(char.ToLowerInvariant(m.Groups["unit"].Value[0]) == 'h' ? n * 60 : n);
                    w.At = at.AddSeconds(-at.Second).AddMilliseconds(-at.Millisecond);
                    w.Cut(m); again = any = true;
                }
                else if (date == null && w.At == null && (m = day.Match(w.Rest)).Success
                         && (m.Index > 0 || m.Groups["rel"].Value.ToLowerInvariant() != "today"))      // "Today page redesign" is a name, not a day
                {
                    date = DayOf(m, now.Date);
                    by = m.Groups["how"].Value.ToLowerInvariant() == "by";
                    w.Cut(m); again = any = true;
                }
            }
            if (!any) return null;
            if (clock != null)
            {
                // A time that has already passed means the next one, unless "today" was typed too.
                w.At = (date ?? now.Date) + clock.Value;
                if (date == null && w.At <= now) { w.At = w.At.Value.AddDays(1); date = w.At.Value.Date; }
            }
            if (date > now.Date)
            {
                // "By friday" is a deadline: the note is on the board now, and reminds that morning.
                if (!by) w.Day = date; else if (w.At == null) w.At = date.Value.AddHours(9);
            }
            return w;
        }

        void Cut(Match m) { Rest = Rest.Remove(m.Index, m.Length).Trim(' ', ',', '\t'); }

        static DateTime DayOf(Match m, DateTime today)
        {
            var rel = m.Groups["rel"].Value.ToLowerInvariant();
            int monday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
            if (monday == 0) monday = 7;
            if (rel == "today") return today;
            if (rel == "tomorrow") return today.AddDays(1);
            if (rel != "") return today.AddDays(monday);
            int wd = Array.IndexOf(new[] { "mon", "tue", "wed", "thu", "fri", "sat", "sun" }, m.Groups["wd"].Value.ToLowerInvariant());
            if (m.Groups["next"].Success) return today.AddDays(monday + wd);
            int ahead = (wd + 1 - (int)today.DayOfWeek + 7) % 7;
            return today.AddDays(ahead == 0 ? 7 : ahead);
        }

        public void PutOn(Note n, DateTime now)
        {
            n.from = Day == null ? "" : Notes.Key(Day.Value);
            n.DueAt = At;
            n.reminded = At != null && At <= now;       // typed for a moment that has passed: marked late, but no alarm
        }

        /// <summary>"Tomorrow 3pm", or "" when the words only said today.</summary>
        public string Describe(DateTime now)
        {
            if (At != null) return (Day == null && At.Value.Date > now.Date ? "Due " + DayName(At.Value, now, false) : DayName(At.Value, now)) + " " + Clock(At.Value);
            return DayName(Day ?? now, now);
        }

        // ---- how days and times are written -------------------------------------------------

        public static string Clock(DateTime d)
        {
            if (Clock24) return d.ToString("HH:mm", CultureInfo.InvariantCulture);
            return d.ToString(d.Minute == 0 ? "htt" : "h:mmtt", CultureInfo.InvariantCulture).ToLowerInvariant();
        }

        public static string DayName(DateTime d, DateTime now, bool capital = true)
        {
            int days = (d.Date - now.Date).Days;
            if (days == 0) return capital ? "Today" : "today";
            if (days == 1) return capital ? "Tomorrow" : "tomorrow";
            return d.ToString(days > 0 && days < 7 ? "dddd" : "d MMM");
        }

        /// <summary>Short enough for the corner of a note: 3pm, late, Fri or 5 Jan.</summary>
        public static string Short(DateTime d, DateTime now)
        {
            int days = (d.Date - now.Date).Days;
            return days == 0 ? Clock(d) : days < 0 ? "late" : d.ToString(days < 7 ? "ddd" : "d MMM");
        }

        public static string Spent(double seconds)
        {
            int m = (int)(seconds / 60);
            return m < 60 ? m + "m" : m / 60 + "h" + (m % 60 == 0 ? "" : " " + m % 60 + "m");
        }
    }
}
