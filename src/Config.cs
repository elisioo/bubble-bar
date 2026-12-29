using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace BubbleBar
{
    public class PinnedApp
    {
        public string name { get; set; }
        /// <summary>Start menu app id. Used to launch and to match Store apps.</summary>
        public string appId { get; set; }
        /// <summary>Program path. Used to match windows, and to launch when there is no appId.</summary>
        public string exe { get; set; }
        public string args { get; set; }
    }

    public class Config
    {
        /// <summary>droplets, waterline or classic.</summary>
        public string design { get; set; } = "droplets";
        public string accent { get; set; } = "#5FE3C6";
        public string accentWarm { get; set; } = "#F5A15F";
        public string pillColor { get; set; } = "#101917";
        public double pillOpacity { get; set; } = 0.95;
        public double scale { get; set; } = 1.0;
        public int iconSize { get; set; } = 26;
        public bool clock24h { get; set; } = false;
        public bool hideWindowsTaskbar { get; set; } = true;
        public bool startWithWindows { get; set; } = false;
        /// <summary>When music moves the bar: always, charging (only while plugged in) or never.</summary>
        public string moveWithMusic { get; set; } = "charging";
        public bool showTray { get; set; } = true;
        public bool showStatus { get; set; } = true;
        public bool showMedia { get; set; } = true;
        public bool showNetwork { get; set; } = true;
        public bool showMemory { get; set; } = true;
        /// <summary>Today's board. The notes themselves are in notes.json.</summary>
        public bool showNotes { get; set; } = true;
        /// <summary>What a reminder sounds like: pop, bell or off.</summary>
        public string reminderSound { get; set; } = "pop";
        /// <summary>Lets the board ask an online AI for help.</summary>
        public bool aiHelp { get; set; } = false;
        /// <summary>Which one: claude, codex or antigravity (apps on this PC, with their own sign-in), or groq (with a key, kept encrypted in groq.key).</summary>
        public string aiService { get; set; } = "claude";
        /// <summary>The model to ask at Groq. The apps choose their own.</summary>
        public string aiModel { get; set; } = "openai/gpt-oss-120b";
        /// <summary>What the user wrote about their work, sent along with a question so the answer fits better.</summary>
        public string aiAbout { get; set; } = "";
        public bool showVerse { get; set; } = true;
        /// <summary>The day the verse card was last closed; it stays away until the date changes.</summary>
        public string verseClosed { get; set; } = "";
        public List<PinnedApp> pinned { get; set; } = new List<PinnedApp>();

        public static readonly string Folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        public static readonly string FilePath = Path.Combine(Folder, "config.json");

        /// <summary>Returns null when the file exists but is not valid JSON, so a typo never wipes settings.</summary>
        public static Config Load()
        {
            if (!File.Exists(FilePath))
            {
                var c = new Config();
                c.pinned.Add(new PinnedApp
                {
                    name = "File Explorer",
                    appId = "Microsoft.Windows.Explorer",
                    exe = Environment.ExpandEnvironmentVariables(@"%WINDIR%\explorer.exe")
                });
                c.Save();
                return c;
            }
            try
            {
                var c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(FilePath));
                if (c != null && c.pinned == null) c.pinned = new List<PinnedApp>();
                return c;
            }
            catch (Exception) { return null; }
        }

        public void Save()
        {
            var js = new JavaScriptSerializer();
            var sb = new StringBuilder("{\r\n");
            foreach (var p in typeof(Config).GetProperties())
                if (p.Name != "pinned")
                    sb.Append("  \"" + p.Name + "\": " + js.Serialize(p.GetValue(this)) + ",\r\n");
            sb.Append("  \"pinned\": [");
            for (int i = 0; i < pinned.Count; i++)
            {
                var parts = new List<string>();
                foreach (var p in typeof(PinnedApp).GetProperties())
                {
                    var v = p.GetValue(pinned[i]) as string;
                    if (!string.IsNullOrEmpty(v)) parts.Add("\"" + p.Name + "\": " + js.Serialize(v));
                }
                sb.Append((i == 0 ? "" : ",") + "\r\n    { " + string.Join(", ", parts) + " }");
            }
            sb.Append("\r\n  ]\r\n}\r\n");
            File.WriteAllText(FilePath, sb.ToString());
        }
    }
}
