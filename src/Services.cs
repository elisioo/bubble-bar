using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Media.Control;

namespace BubbleBar
{
    /// <summary>Default speaker: volume, mute and the live output level that drives the equalizer.</summary>
    class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr n);
            int UnregisterControlChangeNotify(IntPtr n);
            int GetChannelCount(out uint c);
            int SetMasterVolumeLevel(float db, IntPtr ctx);
            int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
            int GetMasterVolumeLevel(out float db);
            int GetMasterVolumeLevelScalar(out float v);
            int SetChannelVolumeLevel(uint c, float db, IntPtr ctx);
            int SetChannelVolumeLevelScalar(uint c, float v, IntPtr ctx);
            int GetChannelVolumeLevel(uint c, out float db);
            int GetChannelVolumeLevelScalar(uint c, out float v);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation { int GetPeakValue(out float v); }

        IAudioEndpointVolume volume;
        IAudioMeterInformation meter;

        /// <summary>Re-reads the default device, so plugging in headphones is picked up.</summary>
        public void Reconnect()
        {
            volume = null; meter = null;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return;
                object o;
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0) volume = (IAudioEndpointVolume)o;
                iid = typeof(IAudioMeterInformation).GUID;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0) meter = (IAudioMeterInformation)o;
            }
            catch (COMException) { }
        }

        /// <summary>0–1, or null without a speaker.</summary>
        public float? Volume
        {
            get { try { float v = 0; if (volume == null) return null; volume.GetMasterVolumeLevelScalar(out v); return v; } catch (COMException) { return null; } }
            set { try { if (volume != null && value.HasValue) volume.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(1, value.Value)), IntPtr.Zero); } catch (COMException) { } }
        }
        public bool Muted
        {
            get { try { bool m = false; if (volume != null) volume.GetMute(out m); return m; } catch (COMException) { return false; } }
            set { try { if (volume != null) volume.SetMute(value, IntPtr.Zero); } catch (COMException) { } }
        }
        public float Peak { get { try { float v = 0; if (meter != null) meter.GetPeakValue(out v); return v; } catch (COMException) { return 0; } } }
    }

    /// <summary>
    /// Lets "await" work on Windows Runtime calls. The stock helper library for this
    /// needs a separate SDK download, and this is all the bar uses of it.
    /// </summary>
    static class WinRtAwait
    {
        public static System.Runtime.CompilerServices.TaskAwaiter<T> GetAwaiter<T>(this Windows.Foundation.IAsyncOperation<T> op)
        {
            var done = new TaskCompletionSource<T>();
            op.Completed = (o, status) =>
            {
                if (status == Windows.Foundation.AsyncStatus.Completed) done.TrySetResult(o.GetResults());
                else if (status == Windows.Foundation.AsyncStatus.Canceled) done.TrySetCanceled();
                else done.TrySetException(o.ErrorCode ?? new COMException());
            };
            return done.Task.GetAwaiter();
        }
    }

    enum Link { None, Wifi, Wired }

    class StatsSample
    {
        public Link Link;
        public double Down, Up;          // bytes per second
        public double MemoryPercent, MemoryUsedGb, MemoryTotalGb;
        public int Battery = -1;         // -1 = no battery
        public bool Charging, MicInUse, CameraInUse;
    }

    /// <summary>Network, memory, battery and privacy indicators. Call from one background thread at a time.</summary>
    class Stats
    {
        NetworkInterface nic;
        DateTime nicChecked = DateTime.MinValue, last;
        long lastIn = -1, lastOut;

        public StatsSample Read()
        {
            var s = new StatsSample();
            ReadNetwork(s);

            var m = new Native.MEMORYSTATUSEX();
            Native.GlobalMemoryStatusEx(m);
            const double GB = 1024.0 * 1024 * 1024;
            s.MemoryTotalGb = m.ullTotalPhys / GB;
            s.MemoryUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / GB;
            s.MemoryPercent = 100 * s.MemoryUsedGb / s.MemoryTotalGb;

            Native.SYSTEM_POWER_STATUS p;
            if (Native.GetSystemPowerStatus(out p) && (p.BatteryFlag & 128) == 0 && p.BatteryLifePercent <= 100)
            {
                s.Battery = p.BatteryLifePercent;
                s.Charging = p.ACLineStatus == 1;
            }
            s.MicInUse = InUse("microphone");
            s.CameraInUse = InUse("webcam");
            return s;
        }

        void ReadNetwork(StatsSample s)
        {
            try
            {
                var now = DateTime.UtcNow;
                if ((now - nicChecked).TotalSeconds > 5)
                {
                    // Only the adapter that reaches the internet, so WSL and Docker adapters don't count twice.
                    var found = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                        n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                        && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.ToString() != "0.0.0.0"));
                    if (found == null || nic == null || found.Id != nic.Id) lastIn = -1;
                    nic = found;
                    nicChecked = now;
                }
                if (nic == null) return;
                s.Link = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? Link.Wifi : Link.Wired;
                var st = nic.GetIPStatistics();
                double dt = (now - last).TotalSeconds;
                if (lastIn >= 0 && dt > 0.1)
                {
                    s.Down = Math.Max(0, (st.BytesReceived - lastIn) / dt);
                    s.Up = Math.Max(0, (st.BytesSent - lastOut) / dt);
                }
                lastIn = st.BytesReceived; lastOut = st.BytesSent; last = now;
            }
            catch (NetworkInformationException) { nic = null; nicChecked = DateTime.MinValue; }
        }

        /// <summary>Same record Windows uses for its own mic/camera privacy icons.</summary>
        static bool InUse(string device)
        {
            using (var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + device))
            {
                if (root == null) return false;
                if (AnyActive(root)) return true;
                using (var np = root.OpenSubKey("NonPackaged")) return np != null && AnyActive(np);
            }
        }
        static bool AnyActive(RegistryKey k)
        {
            foreach (var name in k.GetSubKeyNames())
                using (var sub = k.OpenSubKey(name))
                {
                    var start = sub == null ? null : sub.GetValue("LastUsedTimeStart") as long?;
                    var stop = sub == null ? null : sub.GetValue("LastUsedTimeStop") as long?;
                    if (start > 0 && stop == 0) return true;
                }
            return false;
        }

        public static string Speed(double b)
        {
            if (b < 1024 * 1000) return (b / 1024).ToString("0") + " KB/s";
            return (b / 1024 / 1024).ToString("0.0") + " MB/s";
        }
    }

    /// <summary>Whatever is playing (Spotify, a browser tab, ...) through Windows' own media controls.</summary>
    class Media
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        GlobalSystemMediaTransportControlsSession session;
        string trackKey;
        int artRetries;
        bool busy;

        public string Title, Artist, SourceId;
        public BitmapSource Art;
        public bool Playing, Available;
        public event Action Changed;

        public async Task Poll()
        {
            if (busy) return;
            busy = true;
            try
            {
                if (manager == null) manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                session = manager.GetCurrentSession();
                if (session == null) { Set(false, null, null, null, false); trackKey = null; Art = null; return; }

                var playing = session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var p = await session.TryGetMediaPropertiesAsync();
                if (p == null || string.IsNullOrEmpty(p.Title)) { Set(false, null, null, null, false); return; }

                var key = session.SourceAppUserModelId + "|" + p.Title + "|" + p.Artist;
                // Players publish the title before the cover, so read the cover a few more times.
                if (key != trackKey) { trackKey = key; artRetries = 4; }
                if (artRetries > 0)
                {
                    artRetries--;
                    var art = await LoadArt(p);
                    if (art != null || artRetries == 0) { Art = art; if (Changed != null) Changed(); }
                }
                Set(true, p.Title, p.Artist, session.SourceAppUserModelId, playing);
            }
            // The player can close between any two calls above; the next poll starts clean.
            catch (Exception) { manager = null; }
            finally { busy = false; }
        }

        void Set(bool available, string title, string artist, string source, bool playing)
        {
            bool diff = Available != available || Title != title || Artist != artist || SourceId != source || Playing != playing;
            Available = available; Title = title; Artist = artist; SourceId = source; Playing = playing;
            if (diff && Changed != null) Changed();
        }

        static async Task<BitmapSource> LoadArt(GlobalSystemMediaTransportControlsSessionMediaProperties p)
        {
            if (p.Thumbnail == null) return null;
            try
            {
                using (var ras = await p.Thumbnail.OpenReadAsync())
                using (var reader = new Windows.Storage.Streams.DataReader(ras))
                {
                    var bytes = new byte[ras.Size];
                    if (bytes.Length == 0) return null;
                    await reader.LoadAsync((uint)bytes.Length);
                    reader.ReadBytes(bytes);
                    var ms = new MemoryStream(bytes);
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.DecodePixelWidth = 96;
                    img.StreamSource = ms;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
            }
            catch (Exception) { return null; } // unreadable cover: show the placeholder
        }

        public async void PlayPause() { await Send(s => s.TryTogglePlayPauseAsync()); }
        public async void Next() { await Send(s => s.TrySkipNextAsync()); }
        public async void Previous() { await Send(s => s.TrySkipPreviousAsync()); }

        async Task Send(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> cmd)
        {
            if (session == null) return;
            try { await cmd(session); await Task.Delay(150); await Poll(); }
            catch (Exception) { } // player went away
        }
    }
}
