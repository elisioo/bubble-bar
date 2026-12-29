using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace BubbleBar
{
    /// <summary>
    /// The AI apps people may already have and be signed in to. Bubble Bar starts the app itself, unchanged, the way its makers
    /// document for scripts: one question in, one answer out. It never sees, reads or stores the sign-in. The apps run in an empty
    /// folder and without their tools as far as they allow it, because a question about a sticky note needs none.
    /// </summary>
    class AiApp
    {
        public string Id, Name, Site;
        string program;
        string[] places;                                // where its installer puts it, for when that isn't in PATH yet
        Func<string, string[]> arguments;               // from the shape of the answer
        Func<string, string> question = q => q;
        Func<string, Reply> read;
        string[] signedIn;                              // a quick way to ask whether it is signed in, if it has one

        class Reply { public Dictionary<string, object> Answer; public string Problem; }

        static int patience = 90000;
        static readonly string folder = Path.Combine(Path.GetTempPath(), "BubbleBar");

        public static readonly AiApp[] All =
        {
            new AiApp
            {
                Id = "claude", Name = "Claude Code", Site = "https://code.claude.com/docs/en/setup", program = "claude", places = new[] { @"%USERPROFILE%\.local\bin", @"%APPDATA%\npm" },
                arguments = shape => new[] { "-p", "--safe-mode", "--tools", "", "--strict-mcp-config", "--disable-slash-commands", "--no-session-persistence",
                                             "--permission-prompts", "none", "--effort", "low", "--output-format", "json", "--json-schema", shape },
                read = ReadClaude
            },
            new AiApp
            {
                Id = "codex", Name = "Codex", Site = "https://learn.chatgpt.com/docs/codex/cli", program = "codex", places = new[] { @"%APPDATA%\npm" },
                arguments = shape => new[] { "exec", "-", "--json", "--ephemeral", "--skip-git-repo-check", "--ignore-user-config", "--ignore-rules", "-s", "read-only", "--output-schema", ShapeFile(shape),
                                             "-c", "model_reasoning_effort=low", "-c", "web_search=disabled" }
                                     .Concat(new[] { "shell_tool", "unified_exec", "apps", "plugins", "hooks", "browser_use", "computer_use", "image_generation", "skill_search", "tool_suggest", "goals" }
                                     .SelectMany(f => new[] { "-c", "features." + f + "=false" })).ToArray(),
                read = ReadCodex, signedIn = new[] { "login", "status" }      // without this it would try again for almost a minute
            },
            new AiApp
            {
                Id = "antigravity", Name = "Antigravity", Site = "https://antigravity.google/docs/cli", program = "agy", places = new[] { @"%LOCALAPPDATA%\agy\bin" },
                arguments = shape => new[] { "--no-server", "--sandbox", "--disable-slash-commands", "--model", "gemini-3.8-flash-low", "--settings", "{\"toolPermission\":\"strict\"}",
                                             "--input-format", "stream-json", "--output-format", "stream-json", "--json-schema", shape },
                question = q => "{\"event\":\"user\",\"message\":{\"content\":" + new JavaScriptSerializer().Serialize(q) + "}}\n",
                read = ReadAntigravity
            }
        };
        public static AiApp Find(string id) { return All.FirstOrDefault(a => a.Id == id); }

        /// <summary>The program's full path, or null when it isn't on this PC.</summary>
        public string Program
        {
            get
            {
                var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Concat(places).Select(f => Environment.ExpandEnvironmentVariables(f.Trim().Trim('"')));
                foreach (var f in folders)
                    foreach (var ending in new[] { ".exe", ".cmd" })
                    {
                        // Only full paths: never something that happens to lie in the current folder.
                        if (!Regex.IsMatch(f, @"^([A-Za-z]:|\\)\\") || f.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
                        var file = Path.Combine(f, program + ending);
                        if (File.Exists(file)) return file;
                    }
                return null;
            }
        }

        /// <summary>Asks one question and waits for the answer. Runs on a background thread.</summary>
        public Dictionary<string, object> Ask(string text, string shape, CancellationToken stop)
        {
            var file = Program;
            if (file == null) throw new AiError(Name + " isn't on this PC. Install it, or choose another AI in the settings.");
            string[] asked;
            try { Directory.CreateDirectory(folder); asked = arguments(shape); }
            catch (Exception) { throw new AiError("Couldn't get " + Name + " ready. Is the disk full?"); }

            string output, errors;
            int code;
            try
            {
                if (signedIn != null && Run(file, signedIn, "", 15000, stop, out output, out errors) != 0) throw new AiError(SignIn);
                code = Run(file, asked, question(text), patience, stop, out output, out errors);
                int model = Array.IndexOf(asked, "--model");
                if (code != 0 && model >= 0 && (output + errors).Contains("invalid model"))      // a newer version may have dropped it
                    code = Run(file, asked.Where((a, i) => i != model && i != model + 1).ToArray(), question(text), patience, stop, out output, out errors);
            }
            finally { foreach (var a in asked.Where(a => a.StartsWith(folder + "\\answer-", StringComparison.OrdinalIgnoreCase))) try { File.Delete(a); } catch (Exception) { } }
            Reply reply;
            try { reply = read(output); }
            catch (Exception) { reply = new Reply(); }          // not the format it promised
            if (reply.Answer != null) return reply.Answer;
            if (code == 0 && string.IsNullOrEmpty(reply.Problem)) return null;
            throw new AiError(Explain(string.IsNullOrEmpty(reply.Problem) ? errors : reply.Problem));
        }

        string SignIn { get { return Name + " isn't signed in. Open it, sign in, then try again."; } }

        /// <summary>Turns the app's own error into one line that says what to do.</summary>
        string Explain(string problem)
        {
            Func<string, bool> has = words => Regex.IsMatch(problem ?? "", words, RegexOptions.IgnoreCase);
            if (has(@"\b401\b|not logged in|/login|unauthorized|authentication|invalid_grant|sign in")) return SignIn;
            if (has(@"\b429\b|(usage|session|weekly|rate).?limit|hit your|quota|RESOURCE_EXHAUSTED|credit balance")) return "You've reached your " + Name + " limit. Try again later, or choose another AI in the settings.";
            if (has(@"unknown (option|flag)|unexpected argument|unrecognized|flag provided but not defined|invalid model|requires a newer version")) return Name + " doesn't work with this version of Bubble Bar. Update it, then try again.";
            if (has(@"ENOTFOUND|ECONNREFUSED|unable to connect|could not resolve|no such host|dns|error sending request|network|connection|timed out")) return Name + " couldn't get online. Check your connection.";
            return Name + " couldn't answer. Open it to see what's wrong.";
        }

        // ---- reading the answers ---------------------------------------------------------

        static Dictionary<string, object> Object(string json) { return new JavaScriptSerializer { MaxJsonLength = 20000000 }.Deserialize<Dictionary<string, object>>(json); }
        static object Get(Dictionary<string, object> from, string name) { object v = null; if (from != null) from.TryGetValue(name, out v); return v; }
        static Dictionary<string, object> Part(Dictionary<string, object> from, string name) { return Get(from, name) as Dictionary<string, object>; }

        /// <summary>One JSON object to a line. Other lines are skipped: an app may add a remark of its own.</summary>
        static IEnumerable<Dictionary<string, object>> Lines(string output)
        {
            foreach (var line in output.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("{")))
            {
                Dictionary<string, object> o = null;
                try { o = Object(line); } catch (Exception) { }
                if (o != null) yield return o;
            }
        }

        static Reply ReadClaude(string output)
        {
            var r = Lines(output).LastOrDefault(l => (Get(l, "type") as string) == "result");
            return Equals(Get(r, "is_error"), true) ? new Reply { Problem = Get(r, "result") as string } : new Reply { Answer = Part(r, "structured_output") };
        }

        static Reply ReadCodex(string output)
        {
            var reply = new Reply();
            foreach (var l in Lines(output))
            {
                var type = Get(l, "type") as string;
                var item = Part(l, "item");
                if (type == "item.completed" && Get(item, "type") as string == "agent_message") { try { reply.Answer = Object(Get(item, "text") as string); } catch (Exception) { reply.Answer = null; } }
                else if (type == "turn.failed") return new Reply { Problem = Get(Part(l, "error"), "message") as string };
                else if (type == "error") reply.Problem = Get(l, "message") as string;       // often only a hiccup that it gets over
            }
            return reply;
        }

        static Reply ReadAntigravity(string output)
        {
            var r = Part(Lines(output).LastOrDefault(l => Get(l, "event") as string == "result"), "result");
            return Get(r, "status") as string == "SUCCESS" ? new Reply { Answer = Part(r, "structured_output") } : new Reply { Problem = Get(r, "error") as string };
        }

        // ---- running a program ------------------------------------------------------------

        static string ShapeFile(string shape)
        {
            var file = Path.Combine(folder, "answer-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(file, shape);
            return file;
        }

        /// <summary>Puts quotes around an argument the way Windows programs take them apart again.</summary>
        static string Quote(string a)
        {
            if (a != "" && !Regex.IsMatch(a, "[\\s\"&|<>^]")) return a;
            return "\"" + Regex.Replace(Regex.Replace(a, @"(\\*)""", @"$1$1\"""), @"(\\+)$", "$1$1") + "\"";
        }

        int Run(string file, string[] args, string input, int most, CancellationToken stop, out string output, out string errors)
        {
            var line = string.Join(" ", args.Select(Quote));
            bool script = file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);        // how npm installs programs
            var info = new ProcessStartInfo(script ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : file, script ? "/d /s /c \"\"" + file + "\" " + line + "\"" : line)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var group = new Group())
            using (var p = new Process { StartInfo = info })
            try
            {
                stop.ThrowIfCancellationRequested();
                try { p.Start(); }
                catch (Win32Exception) { throw new AiError(Name + " couldn't be started. Open it once yourself, then try again."); }
                group.Add(p);
                Listener said = new Listener(p.StandardOutput.BaseStream), complained = new Listener(p.StandardError.BaseStream);
                var to = p.StandardInput.BaseStream;
                new Thread(() =>                                // on its own, because an app that hangs doesn't take the question
                {
                    var bytes = new UTF8Encoding(false).GetBytes(input);
                    try { using (to) to.Write(bytes, 0, bytes.Length); }
                    catch (Exception) { }                       // it gave up before reading it all; its output says why
                }) { IsBackground = true }.Start();

                var clock = Stopwatch.StartNew();
                while (!p.WaitForExit(50))
                {
                    if (!stop.IsCancellationRequested && clock.ElapsedMilliseconds < most) continue;
                    group.End();
                    stop.ThrowIfCancellationRequested();
                    throw new AiError(Name + " took too long. Open it once to check that it's signed in, then try again.");
                }
                output = said.Heard(1500);
                errors = complained.Heard(500);
                return p.ExitCode;
            }
            catch (OperationCanceledException) { throw new AiError("Stopped."); }
        }

        /// <summary>Keeps what a program writes, so that it never has to wait for us.</summary>
        class Listener
        {
            readonly MemoryStream heard = new MemoryStream();
            readonly Thread thread;
            public Listener(Stream from)
            {
                thread = new Thread(() =>
                {
                    var some = new byte[8192];
                    try { for (int n; (n = from.Read(some, 0, some.Length)) > 0;) lock (heard) heard.Write(some, 0, n); }
                    catch (Exception) { }                       // closed, because it was stopped
                }) { IsBackground = true };
                thread.Start();
            }
            /// <summary>Everything so far. Waits a little for the end, but a helper the program left running may keep that away.</summary>
            public string Heard(int wait) { thread.Join(wait); lock (heard) return Encoding.UTF8.GetString(heard.ToArray()); }
        }

        /// <summary>A program and everything it starts, so that Stop really stops all of it.</summary>
        class Group : IDisposable
        {
            readonly IntPtr job = CreateJobObject(IntPtr.Zero, null);
            public void Add(Process p) { try { AssignProcessToJobObject(job, p.Handle); } catch (InvalidOperationException) { } }
            public void End() { TerminateJobObject(job, 1); }
            public void Dispose() { Native.CloseHandle(job); }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
            [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
            [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint code);
        }
    }
}
