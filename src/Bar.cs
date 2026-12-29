using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace BubbleBar
{
    /// <summary>The transparent strip along the bottom of the screen that holds the bubbles.</summary>
    class Bar : Window
    {
        double Zoom { get { return Math.Max(0.7, Math.Min(1.3, cfg.scale)); } }
        double WindowHeight { get { return 74 * Zoom; } }   // taller than the bubbles: room for shadows and icons that lift on hover
        double Reserved { get { return 56 * Zoom; } }       // kept free of maximized windows

        readonly int originalTaskbar;
        readonly Audio audio = new Audio();
        readonly Media media = new Media();
        readonly Stats stats = new Stats();
        readonly Notes notes = new Notes();
        Chat chat;
        readonly DispatcherTimer tick, soon;
        readonly FileSystemWatcher watcher;
        readonly Native.WinEventProc hookProc;   // held so the callback is never garbage collected
        readonly IntPtr[] hooks = new IntPtr[2];

        Config cfg;
        Theme theme;
        Dock dock; StatusBubble status; MediaBubble mediaBubble; NetworkBubble network; MemoryBubble memory; NotesBubble notesBubble;
        Backdrop water;
        FloatingVerse verse;
        StatsSample lastSample;
        IntPtr hwnd, active;
        uint taskbarCreated, appbarMsg;
        bool appbar, statsBusy, fullscreen, restored;
        int ticks;
        string savedText;

        public Bar(int originalTaskbarState)
        {
            originalTaskbar = originalTaskbarState;
            Title = "Bubble bar";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            ToolTipService.SetInitialShowDelay(this, 350);
            cfg = BubbleBar.Config.Load() ?? new Config();
            Tidy(cfg);
            Place();
            savedText = ReadConfigText();
            audio.Reconnect();
            notes.Changed += () => { if (notesBubble != null) notesBubble.Update(); UpdateToasts(); };
            Build();

            hookProc = (hook, ev, h, obj, child, thread, time) => RefreshSoon();
            tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            tick.Tick += (s, e) => OnTick();
            soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            soon.Tick += (s, e) => { soon.Stop(); RefreshWindows(); };

            watcher = new FileSystemWatcher(Path.GetDirectoryName(BubbleBar.Config.FilePath), Path.GetFileName(BubbleBar.Config.FilePath));
            watcher.Changed += (s, e) => Dispatcher.BeginInvoke(new Action(ReloadConfig), DispatcherPriority.Background);
            MouseRightButtonUp += (s, e) => OpenMenu(BarMenu(), this);
        }

        // ---- building ----------------------------------------------------------

        static void Tidy(Config c) { if (c.design != "classic" && c.design != "waterline") c.design = "droplets"; }

        void Build()
        {
            if (mediaBubble != null) mediaBubble.Dispose();
            if (water != null) { water.Dispose(); water = null; }
            status = null; mediaBubble = null; network = null; memory = null; notesBubble = null;

            When.Clock24 = cfg.clock24h;
            Ai.On = cfg.aiHelp; Ai.Service = cfg.aiService; Ai.Model = cfg.aiModel; Ai.About = cfg.aiAbout;
            var t = theme = new Theme(cfg);
            Resources = t.MenuStyles();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 60 };
            if (cfg.showStatus) row.Children.Add((status = new StatusBubble(t, cfg, audio, OpenTray)).Root);
            if (cfg.showMedia) row.Children.Add((mediaBubble = new MediaBubble(t, media, audio, () => dock.ActivateBySource(media.SourceId), cfg.design == "classic")).Root);
            row.Children.Add((dock = new Dock(t, cfg, this, lastSample == null)).Root);
            if (cfg.showNetwork) row.Children.Add((network = new NetworkBubble(t)).Root);
            if (cfg.showMemory) row.Children.Add((memory = new MemoryBubble(t)).Root);
            if (cfg.showNotes) row.Children.Add((notesBubble = new NotesBubble(t, notes, ToggleBoard, cfg.design == "classic")).Root);

            row.LayoutTransform = new ScaleTransform(Zoom, Zoom);
            // Shrinks the whole bar when many apps are open, instead of running off the screen.
            var view = new Viewbox
            {
                Child = row, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0, 12, 0)
            };
            var all = new Grid();
            bool fresh = lastSample == null;
            if (cfg.design == "waterline") water = new Waterline(t, Blobs, Sound, fresh, cfg.iconSize);
            else if (cfg.design == "droplets") water = new Droplets(t, Blobs, Sound, fresh);
            if (water != null) all.Children.Add(water);
            all.Children.Add(view);
            if (water != null && water.Front != null) all.Children.Add(water.Front);
            Content = all;
            if (lastSample != null) ApplySample();
            UpdatePace();
        }

        IEnumerable<Blob> Blobs()
        {
            foreach (var e in new[] { status == null ? null : status.Root, mediaBubble == null ? null : mediaBubble.Root,
                                      network == null ? null : network.Root, memory == null ? null : memory.Root })
                if (e != null) yield return new Blob { El = e };
            if (notesBubble != null) yield return new Blob { El = notesBubble.Root, Open = notesBubble.Flip };
            foreach (var b in dock.Blobs()) yield return b;
        }

        /// <summary>How strongly the music moves the bar. Compared with the recent loudest moment, so quiet songs count too.</summary>
        double Sound()
        {
            if (!cfg.showMedia || !media.Playing || calm) return 0;
            if (mediaBubble != null) mediaBubble.Beat();   // the small bars move in the same frame as the water, so the screen is drawn once, not twice
            double raw = audio.Peak;
            loudest = Math.Max(0.01, Math.Max(raw, loudest * 0.995));
            return Math.Max(0.02, raw / loudest);
        }
        double loudest;

        // ---- saving power ----------------------------------------------------------

        bool calm;                      // music does not move the bar
        bool screenOff, locked;
        IntPtr screenNotice;

        static bool OnBattery()
        {
            Native.SYSTEM_POWER_STATUS p;
            return Native.GetSystemPowerStatus(out p) && (p.ACLineStatus == 0 || p.SystemStatusFlag == 1);   // 1 = Windows' own energy saver is on
        }

        /// <summary>Slows down on battery, and stops completely while nobody can see the bar.</summary>
        void UpdatePace()
        {
            bool unseen = screenOff || locked, saving = cfg.moveWithMusic != "always" && OnBattery();
            calm = saving || unseen || fullscreen || cfg.moveWithMusic == "never";
            if (mediaBubble != null) mediaBubble.Calm = calm;
            var pace = TimeSpan.FromSeconds(saving ? 2 : 1);
            if (tick == null || hwnd == IntPtr.Zero || restored) return;
            if (tick.Interval != pace) tick.Interval = pace;
            if (unseen) tick.Stop();
            else if (!tick.IsEnabled) { tick.Start(); OnTick(); }
        }

        void OnPowerMessage(int msg, int what, IntPtr data)
        {
            if (msg == Native.WM_WTSSESSION_CHANGE) { if (what == 7) locked = true; else if (what == 8) locked = false; else return; }
            else if (what == 0x8013) screenOff = ((Native.POWERBROADCAST_SETTING)Marshal.PtrToStructure(data, typeof(Native.POWERBROADCAST_SETTING))).Data == 0;
            else if (what != 0x0A && what != 0x12) return;      // plugged in or unplugged, or back from sleep
            UpdatePace();
        }

        static string ReadConfigText() { try { return File.ReadAllText(BubbleBar.Config.FilePath); } catch (IOException) { return null; } }

        void ReloadConfig()
        {
            var text = ReadConfigText();
            if (text == null || text == savedText) return;
            var c = BubbleBar.Config.Load();
            if (c == null) return;          // half-typed file: keep the current look
            savedText = text;
            Tidy(c);
            cfg = c;
            Redraw();
        }

        void Redraw()
        {
            Build();
            Place();
            ApplyTaskbar();
            ApplyAutostart();
            RefreshWindows();
            UpdateVerse(true);
            if (board != null) { if (cfg.showNotes) { board.Restyle(theme); PlaceBoard(); } else board.Close(); }
            if (toasts != null) toasts.Restyle(theme);
            UpdateToasts();
        }

        public Config Config { get { return cfg; } }
        public void SaveConfig() { cfg.Save(); savedText = ReadConfigText(); }
        /// <summary>Saves and shows changes made by the settings window.</summary>
        public void ApplySettings() { SaveConfig(); Redraw(); }

        // ---- window and screen space --------------------------------------------

        void Place()
        {
            Width = SystemParameters.PrimaryScreenWidth;
            Height = WindowHeight;
            Left = 0;
            Top = SystemParameters.PrimaryScreenHeight - WindowHeight - (cfg.hideWindowsTaskbar ? 0 : 48);   // sit above the real taskbar
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
            taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
            appbarMsg = Native.RegisterWindowMessage("BubbleBar.AppBar");
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);

            ApplyTaskbar();
            ApplyAutostart();
            hooks[0] = Native.SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, hookProc, 0, 0, 0);   // another window became active
            hooks[1] = Native.SetWinEventHook(0x0016, 0x0017, IntPtr.Zero, hookProc, 0, 0, 0);   // minimized or restored
            watcher.EnableRaisingEvents = true;
            RefreshWindows();
            OnTick();
            tick.Start();
            var screen = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");      // screen on, dimmed or off
            screenNotice = Native.RegisterPowerSettingNotification(hwnd, ref screen, 0);
            Native.WTSRegisterSessionNotification(hwnd, 0);
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == (int)taskbarCreated) { appbar = false; ApplyTaskbar(); }                 // Explorer restarted
            else if (msg == Native.WM_POWERBROADCAST || msg == Native.WM_WTSSESSION_CHANGE) OnPowerMessage(msg, w.ToInt32(), l);
            else if (msg == Native.WM_DISPLAYCHANGE) Dispatcher.BeginInvoke(new Action(() => { Place(); ReserveSpace(); PlaceBoard(); if (toasts != null) PlaceToasts(); }), DispatcherPriority.Background);
            else if (msg == (int)appbarMsg && w.ToInt32() == Native.ABN_POSCHANGED) ReserveSpace();
            return IntPtr.Zero;
        }

        void ApplyTaskbar()
        {
            if (cfg.hideWindowsTaskbar) { WindowsTaskbar.Hide(); ReserveSpace(); }
            else { ReleaseSpace(); WindowsTaskbar.Restore(originalTaskbar); }
        }

        Native.APPBARDATA AppBar()
        {
            return new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = hwnd, uCallbackMessage = appbarMsg, uEdge = Native.ABE_BOTTOM };
        }

        void ReserveSpace()
        {
            if (!cfg.hideWindowsTaskbar) return;
            var d = AppBar();
            if (!appbar) appbar = Native.SHAppBarMessage(Native.ABM_NEW, ref d) != IntPtr.Zero;
            int w = Native.GetSystemMetrics(0), h = Native.GetSystemMetrics(1);
            double px = h / SystemParameters.PrimaryScreenHeight;
            d.rc = new Native.RECT { Left = 0, Right = w, Bottom = h, Top = h - (int)Math.Round(Reserved * px) };
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref d);
        }

        void ReleaseSpace()
        {
            if (!appbar) return;
            var d = AppBar();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref d);
            appbar = false;
        }

        public void RestoreTaskbar()
        {
            if (restored) return;
            restored = true;
            tick.Stop();
            ReleaseSpace();
            WindowsTaskbar.Restore(originalTaskbar);
            WindowsTaskbar.ForgetOriginal();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            foreach (var h in hooks) Native.UnhookWinEvent(h);
            tick.Stop();
            if (screenNotice != IntPtr.Zero) Native.UnregisterPowerSettingNotification(screenNotice);
            Native.WTSUnRegisterSessionNotification(hwnd);
            CloseVerse();
            if (notes.Now != null) notes.Save();        // the last minute of work
            watcher.Dispose();
            RestoreTaskbar();
            base.OnClosing(e);
        }

        // ---- live updates --------------------------------------------------------

        void OnTick()
        {
            ticks++;
            UpdatePace();
            if (ticks % 5 == 0) audio.Reconnect();
            if (status != null) { status.UpdateClock(); status.UpdateVolume(); }
            if (cfg.showMedia) { var _ = media.Poll(); if (media.Playing && !calm && water != null) water.Wake(); }
            UpdateVerse(false);
            if (notes.NewDay())
            {
                if (notesBubble != null) notesBubble.Update();
                if (board != null) board.Restyle(theme);
            }
            if (notes.Tick()) hops = 12;
            if (notesBubble != null)
            {
                notesBubble.Update();
                // A reminder hops for the better part of a minute. After that its words stay on the bar until they are clicked.
                if (notes.Alerts.Count == 0) hops = 0;
                else if (hops > 0 && !fullscreen && ticks % 3 == 0) { hops--; notesBubble.Hop(); }
            }
            if (board != null) board.Tick();
            RefreshWindows();
            // Explorer sometimes shows its taskbar again by itself.
            if (cfg.hideWindowsTaskbar && !TrayPopup.Busy) { WindowsTaskbar.Hide(); if (!appbar) ReserveSpace(); }
            if (!statsBusy) ReadStats();
        }

        async void ReadStats()
        {
            statsBusy = true;
            try { lastSample = await Task.Run(() => stats.Read()); ApplySample(); }
            catch (Exception) { }   // right after sign-in some of this is not ready yet; the next second tries again
            finally { statsBusy = false; }
        }

        void ApplySample()
        {
            if (status != null) status.Update(lastSample);
            if (network != null) network.Update(lastSample);
            if (memory != null) memory.Update(lastSample);
        }

        public void RefreshSoon() { soon.Stop(); soon.Start(); }

        void RefreshWindows()
        {
            var fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && !WindowList.IsOwn(fg)) active = Native.IsIconic(fg) ? IntPtr.Zero : fg;
            dock.Refresh(WindowList.Get(), active);
            if (water != null) water.Sync();

            bool full = WindowList.IsFullscreen(fg, Native.GetSystemMetrics(0), Native.GetSystemMetrics(1));
            if (full != fullscreen)
            {
                fullscreen = full;
                Visibility = full ? Visibility.Hidden : Visibility.Visible;
                if (verse != null) verse.Visibility = Visibility;
                if (board != null) board.Visibility = Visibility;
                UpdateToasts();
                UpdatePace();
            }
            if (!full) Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        // ---- verse of the day ------------------------------------------------------

        static string Today { get { return DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); } }

        /// <summary>Shows today's verse unless it was already closed today, and swaps it when the date changes.</summary>
        void UpdateVerse(bool restyle)
        {
            if (!cfg.showVerse) { CloseVerse(); return; }
            if (verse == null) { if (cfg.verseClosed != Today && !fullscreen) ShowVerse(); }
            else if (restyle || verse.Day != DateTime.Now.Date) FillVerse();
        }

        void ShowVerse()
        {
            if (verse != null) return;
            verse = new FloatingVerse(this, () => { cfg.verseClosed = Today; SaveConfig(); CloseVerse(); });
            FillVerse();
            verse.Show();
        }

        void FillVerse()
        {
            var day = DateTime.Now.Date;
            verse.Fill(theme, Verse.For(day), day);
            if (verse.IsLoaded) verse.Center();
        }

        void CloseVerse() { if (verse == null) return; var v = verse; verse = null; v.Close(); }

        // ---- today's board ----------------------------------------------------------

        Board board;
        int hops;
        DateTime boardClosed;

        /// <summary>A note that has just come due must be on the board when it opens, whichever project was open.</summary>
        void ShowDue()
        {
            if (!notes.Alerts.Exists(n => !notes.InView(n))) return;
            if (board != null) board.SwitchTo(""); else notes.Project = "";
        }

        void ToggleBoard()
        {
            if (board == null) ShowDue();
            notes.Seen();
            if (board != null) { board.Close(); return; }
            if ((DateTime.UtcNow - boardClosed).TotalMilliseconds < 250) return;    // this same click has just closed it
            if (chat == null) chat = new Chat(notes);
            chat.Connect = () => OpenSettings("AI");
            board = new Board(theme, notes, chat) { Owner = this };
            board.Closed += (s, e) =>
            {
                board = null; boardClosed = DateTime.UtcNow;
                Dispatcher.BeginInvoke(new Action(GiveFocusBack), DispatcherPriority.Background);
            };
            PlaceBoard();
            board.Show();
            board.Activate();
        }

        Toasts toasts;

        /// <summary>Shows a card for every note that has come due. They wait while an app is full screen.</summary>
        void UpdateToasts()
        {
            if (hwnd == IntPtr.Zero || restored) return;
            heard.RemoveAll(n => !notes.Alerts.Contains(n));        // one that was put off makes a sound again next time
            bool wanted = cfg.showNotes && !fullscreen && notes.Alerts.Count > 0;
            if (toasts == null)
            {
                if (!wanted) return;
                var mine = toasts = new Toasts(theme, notes, OpenBoard, () => { if (board != null) board.Redraw(); }) { Owner = this };
                mine.Closed += (s, e) => { if (toasts == mine) toasts = null; if (!restored && notes.Alerts.Count > 0) Dispatcher.BeginInvoke(new Action(UpdateToasts), DispatcherPriority.Background); };
                PlaceToasts();
                mine.Show();
                mine.Sync();
                Announce();
                return;
            }
            if (toasts.Visibility == Visibility.Visible == fullscreen) toasts.Visibility = fullscreen ? Visibility.Hidden : Visibility.Visible;
            if (cfg.showNotes) { PlaceToasts(); toasts.Sync(); } else toasts.Close();
            if (wanted) Announce();
        }

        readonly List<Note> heard = new List<Note>();

        /// <summary>One sound for the notes that have just come due, however many there are.</summary>
        void Announce()
        {
            if (notes.Alerts.Exists(n => !heard.Contains(n))) Sounds.Play(cfg.reminderSound);
            heard.Clear();
            heard.AddRange(notes.Alerts);
        }

        void PlaceToasts()
        {
            double bottom = Top + WindowHeight - Reserved - 6;
            // An open board in that corner stays free: the cards come in at the top instead.
            bool taken = board != null && board.Left + board.ActualWidth > SystemParameters.PrimaryScreenWidth - 420 && board.Top + board.ActualHeight > bottom - 220;
            toasts.Place(taken ? 14 : bottom, taken);
        }

        void OpenBoard() { if (board == null) ToggleBoard(); else { ShowDue(); board.Activate(); notes.Seen(); } }

        void PlaceBoard()
        {
            if (board == null || notesBubble == null) return;
            UpdateLayout();
            var middle = notesBubble.Root.TransformToAncestor(this).Transform(new Point(notesBubble.Root.ActualWidth / 2, 0)).X;
            board.Place(Left + middle, Top + WindowHeight - Reserved - 6);
        }

        // ---- menus ----------------------------------------------------------------

        public static void Add(ContextMenu m, string text, Action act, bool isChecked = false)
        {
            var i = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = isChecked };
            i.Click += (s, e) => act();
            m.Items.Add(i);
        }

        public void OpenMenu(ContextMenu m, FrameworkElement over)
        {
            m.Resources = Resources;
            m.PlacementTarget = over;
            m.Placement = over == this ? PlacementMode.MousePoint : PlacementMode.Top;
            // Menus only close on an outside click if this program has focus. Focus must be taken before
            // opening: taking it afterwards makes WPF close the menu straight away.
            Native.SetForegroundWindow(hwnd);
            m.Closed += (s, e) => Dispatcher.BeginInvoke(new Action(GiveFocusBack), DispatcherPriority.Background);
            m.IsOpen = true;
        }

        /// <summary>Returns the keyboard to the app the user was in, unless they have already moved on.</summary>
        void GiveFocusBack()
        {
            if (Native.GetForegroundWindow() == hwnd && active != IntPtr.Zero && !Native.IsIconic(active)) Native.SetForegroundWindow(active);
        }

        async void OpenTray(FrameworkElement arrow)
        {
            TrayPopup.Bar = hwnd;
            if (TrayPopup.IsOpen) { await System.Threading.Tasks.Task.Run(() => TrayPopup.Close()); return; }   // second click closes it
            var p = arrow.PointToScreen(new Point(arrow.ActualWidth / 2, 0));
            await TrayPopup.Open((int)p.X, (int)p.Y - 12, Native.GetSystemMetrics(0), cfg.hideWindowsTaskbar, active);
        }

        SettingsWindow settings;
        void OpenSettings() { OpenSettings(null); }
        void OpenSettings(string page)
        {
            if (settings == null)
            {
                settings = new SettingsWindow(this);
                settings.Closed += (s, e) => settings = null;
                settings.Show();
            }
            if (page != null) settings.Open(page);
            settings.Activate();
        }

        ContextMenu BarMenu()
        {
            var m = new ContextMenu();
            Add(m, "Customize bubble bar", OpenSettings);
            if (cfg.showNotes) Add(m, "Find tasks in a conversation", () => { OpenBoard(); if (board != null) board.OpenChat(); });
            if (cfg.showVerse && verse == null) Add(m, "Read today's verse again", ShowVerse);
            m.Items.Add(new Separator());
            Add(m, "Show Windows taskbar", () => { cfg.hideWindowsTaskbar = !cfg.hideWindowsTaskbar; ApplySettings(); }, !cfg.hideWindowsTaskbar);
            Add(m, "Start with Windows", () => { cfg.startWithWindows = !cfg.startWithWindows; SaveConfig(); ApplyAutostart(); }, cfg.startWithWindows);
            Add(m, "Task Manager", OpenTaskManager);
            m.Items.Add(new Separator());
            Add(m, "Quit bubble bar", Close);
            return m;
        }

        /// <summary>Makes Windows start the bar at sign-in, or not, to match the setting.</summary>
        void ApplyAutostart()
        {
            bool on = cfg.startWithWindows;
            if (autostart == on) return;
            autostart = on;
            Task.Run(() => Startup.Apply(on));
        }
        bool? autostart;

        public static void OpenTaskManager()
        {
            try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); }
            catch (Win32Exception) { } // permission prompt was declined
        }

        public static string AppName(AppWindow w)
        {
            try
            {
                var d = w.Exe == null ? null : FileVersionInfo.GetVersionInfo(w.Exe).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d;
            }
            catch (FileNotFoundException) { }
            return w.Title;
        }
    }
}
