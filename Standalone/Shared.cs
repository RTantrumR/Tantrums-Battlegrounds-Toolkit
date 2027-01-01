using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using HsbgCardLookup.Config;
using HsbgCardLookup.Localization;

namespace Toolkit.Standalone
{
    /// <summary>
    /// What both of the exe's modes need, with no WPF in sight (the idle watcher must stay small):
    /// names shared with the Setup wizard, the data folder, the log, autostart, and the checks for
    /// Hearthstone, the toolkit and the HDT plugin.
    /// </summary>
    internal static class Shared
    {
        // Names the Setup wizard uses too — change them in both places.
        public const string ToolkitMutex = "TantrumsBattlegroundsToolkit.Standalone";
        public const string WatcherMutex = "TantrumsBattlegroundsToolkit.Watcher";
        public const string QuitEvent = "TantrumsBattlegroundsToolkit.Quit";      // Setup sets it: every instance exits
        public const string WatcherQuitEvent = "TantrumsBattlegroundsToolkit.WatcherQuit";   // the toolkit's Exit sets it: the watcher exits too
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunValue = "TantrumsBattlegroundsToolkit";
        public const string DataFolderName = "TantrumsBattlegroundsToolkit";

        public static string ExePath => System.Reflection.Assembly.GetEntryAssembly().Location;
        public static string ExeDir => AppDomain.CurrentDomain.BaseDirectory;

        // The Setup wizard's names too.
        public const string UserDataName = "userdata";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{9B1E4C7A-5D62-4F0B-8E3C-2A7F6D9C1B45}_is1";

        /// <summary>Where versions up to 1.2.1 kept the data, and where a build with no userdata folder
        /// next to it (a dev build in its bin folder) still does.</summary>
        public static string RoamingDataDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), DataFolderName);

        /// <summary>Settings, log, caches and match records: the userdata folder next to the exe when there
        /// is one (the Setup makes it; a copied folder brings its own), so the whole toolkit is one folder.</summary>
        public static string DataDir
        {
            get
            {
                string local = Path.Combine(ExeDir, UserDataName);
                return Directory.Exists(local) ? local : RoamingDataDir;
            }
        }

        /// <summary>This exe runs from the folder the Setup installed it to (its uninstall entry).</summary>
        public static bool IsInstalledCopy()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    var loc = k?.GetValue("InstallLocation") as string;
                    return !string.IsNullOrEmpty(loc) && SamePath(loc, ExeDir);
                }
            }
            catch { return false; }
        }

        /// <summary>A full path with no trailing slash; a drive's root keeps its own ("C:" alone would mean
        /// the drive's current folder).</summary>
        public static string NormPath(string p)
        {
            string t = Path.GetFullPath(p).TrimEnd('\\', '/');
            return t.Length == 2 && t[1] == ':' ? t + "\\" : t;
        }
        public static bool SamePath(string a, string b) => string.Equals(NormPath(a), NormPath(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>Moves a folder: a rename on the same drive, else a full copy and only then the delete,
        /// so a failure half way leaves the source whole.</summary>
        public static void MoveTree(string from, string to)
        {
            if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase)
                && !Directory.Exists(to))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(NormPath(to)));
                Directory.Move(from, to);
                return;
            }
            CopyTree(from, to, null);
            // The copy is whole, so the move has happened: a file of the source that will not go (locked,
            // read-only) must not send the caller back to a source that is by then half deleted.
            try { Directory.Delete(from, true); } catch { }
        }

        /// <summary>Copies a folder's files and subfolders, replacing what is there; <paramref name="skipTop"/>
        /// names one top-level entry to leave out.</summary>
        public static void CopyTree(string from, string to, string skipTop)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from))
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from))
            {
                string name = Path.GetFileName(d);
                if (skipTop != null && string.Equals(name, skipTop, StringComparison.OrdinalIgnoreCase)) continue;
                CopyTree(d, Path.Combine(to, name), null);
            }
        }

        /// <summary>The installed copy's first start with a userdata folder: everything an older version kept
        /// in %APPDATA% moves in next to the exe (nothing already there is replaced), and the old folder goes.</summary>
        private static void TakeRoamingData()
        {
            string to = Path.Combine(ExeDir, UserDataName), from = RoamingDataDir;
            if (!Directory.Exists(to) || !Directory.Exists(from) || File.Exists(Path.Combine(to, "config.xml")) || !IsInstalledCopy()) return;
            // The watcher and the toolkit may start together: one of them moves, the other waits.
            using (var gate = new Mutex(false, "TantrumsBattlegroundsToolkit.DataMove"))
            {
                try { gate.WaitOne(); } catch (AbandonedMutexException) { }
                try
                {
                    if (!Directory.Exists(from) || File.Exists(Path.Combine(to, "config.xml"))) return;
                    int moved = 0, left = 0;
                    // config.xml goes last: it is what marks the move as done, so a start that was cut short
                    // (killed, a full disk) takes the rest over at the next one.
                    foreach (var entry in Directory.GetFileSystemEntries(from)
                        .OrderBy(e => string.Equals(Path.GetFileName(e), "config.xml", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
                    {
                        string name = Path.GetFileName(entry), dst = Path.Combine(to, name);
                        try
                        {
                            // The old version's uninstaller: the Setup has written a new one into the program folder.
                            if (name.Equals("uninstall", StringComparison.OrdinalIgnoreCase)) { Directory.Delete(entry, true); continue; }
                            if (File.Exists(dst) || Directory.Exists(dst)) { left++; continue; }
                            if (Directory.Exists(entry)) MoveTree(entry, dst);
                            else { File.Copy(entry, dst); File.Delete(entry); }
                            moved++;
                        }
                        catch { left++; }
                    }
                    if (left == 0) try { Directory.Delete(from, false); } catch { }
                    Log("moved " + moved + " entries of data from " + from + " into " + to + (left > 0 ? " (" + left + " stayed behind)" : ""));
                }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static readonly object LogLock = new object();
        public static string LogTag = "";

        private static bool _logChecked;
        private const long LogLimit = 5L * 1024 * 1024;

        public static void Log(string line)
        {
            lock (LogLock)
                try
                {
                    Directory.CreateDirectory(DataDir);
                    string path = Path.Combine(DataDir, "standalone.log");
                    // Once per run: past 5 MB the log becomes standalone.old.log (replacing the older one) and
                    // starts again, so it never grows without end.
                    if (!_logChecked)
                    {
                        _logChecked = true;
                        try
                        {
                            var fi = new FileInfo(path);
                            if (fi.Exists && fi.Length > LogLimit)
                            {
                                string old = Path.Combine(DataDir, "standalone.old.log");
                                if (File.Exists(old)) File.Delete(old);
                                File.Move(path, old);
                            }
                        }
                        catch { }
                    }
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + LogTag + line + Environment.NewLine);
                }
                catch { }
        }

        /// <summary>Point the toolkit at the standalone's own data folder; on its first run there, take
        /// the HDT plugin's settings and caches along once (nothing that is already there is replaced).</summary>
        public static void UseOwnDataFolder()
        {
            try { TakeRoamingData(); } catch { }
            PluginConfig.DataDirOverride = DataDir;
            try
            {
                string from = PluginConfig.PluginDataDir;
                if (File.Exists(Path.Combine(DataDir, "config.xml")) || !Directory.Exists(from)) return;
                int files = 0;
                foreach (var src in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                {
                    string rel = src.Substring(from.Length).TrimStart('\\');
                    if (rel.StartsWith(@"uninstall\", StringComparison.OrdinalIgnoreCase)
                        || rel.Equals("spike.log", StringComparison.OrdinalIgnoreCase)
                        || rel.Equals("setup-language.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    string dst = Path.Combine(DataDir, rel);
                    if (File.Exists(dst)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(src, dst);
                    files++;
                }
                Log("first run: copied " + files + " files from the HDT plugin's folder " + from);
            }
            catch (Exception ex) { Log("copy from the HDT plugin's folder failed: " + ex.Message); }
        }

        /// <summary>
        /// A few of the plugin's texts for the watcher's tray, in the configured language, else English,
        /// else the key. Read straight out of <c>data\ui\&lt;lang&gt;.json</c> without Json.NET or the plugin's
        /// string layer: loading all 13 catalogs through them cost the idle watcher ~3 MB.
        /// </summary>
        public static Dictionary<string, string> TrayStrings(string language, params string[] keys)
        {
            var found = new Dictionary<string, string>();
            foreach (var lang in new[] { language, Locales.English })
            {
                if (string.IsNullOrEmpty(lang) || found.Count == keys.Length) continue;
                string json;
                try { json = File.ReadAllText(Path.Combine(ExeDir, "data", "ui", lang + ".json")); }
                catch { continue; }
                foreach (var key in keys)
                {
                    if (found.ContainsKey(key)) continue;
                    var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                    if (m.Success) found[key] = JsonUnescape(m.Groups[1].Value);
                }
            }
            foreach (var key in keys) if (!found.ContainsKey(key)) found[key] = key;
            return found;
        }

        private static string JsonUnescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char e = s[++i];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        int code;
                        if (i + 4 < s.Length && int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        { sb.Append((char)code); i += 4; }
                        else sb.Append('u');
                        break;
                    default: sb.Append(e); break;     // \" \\ \/
                }
            }
            return sb.ToString();
        }

        /// <summary>config.xml's Language ("" when unset or unreadable), read as text.</summary>
        /// <summary>The toolkit installed here is newer than the one that last ran (config.xml's
        /// LastRunVersion; the toolkit stores its own at every start). Read from the files alone, so the
        /// watcher loads neither the settings nor the toolkit's DLL.</summary>
        public static bool UpdatedSinceLastRun()
        {
            try
            {
                var m = System.Text.RegularExpressions.Regex.Match(
                    File.ReadAllText(Path.Combine(DataDir, "config.xml")), "<LastRunVersion>([^<]*)</LastRunVersion>");
                Version last, now;
                if (!m.Success || !Version.TryParse(m.Groups[1].Value.Trim().TrimStart('v', 'V'), out last)) return false;
                var v = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(ExeDir, "HsbgCardLookup.dll")).Version;
                now = new Version(v.Major, v.Minor, v.Build);   // three parts, as the toolkit stores it
                return last < now;
            }
            catch { return false; }
        }

        public static string ConfiguredLanguage()
        {
            try
            {
                var m = System.Text.RegularExpressions.Regex.Match(
                    File.ReadAllText(Path.Combine(DataDir, "config.xml")), "<Language>([^<]*)</Language>");
                return m.Success ? m.Groups[1].Value.Trim() : "";
            }
            catch { return ""; }
        }

        [System.Runtime.InteropServices.DllImport("kernel32")]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

        /// <summary>After work the process no longer needs the memory of (start-up, a finished match):
        /// collect, compact the large-object heap once, and hand the pages back to Windows.</summary>
        public static void TrimMemory()
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GivePagesBack();
        }

        /// <summary>Hands the pages of this process back to Windows; those in use are there again at the next touch.</summary>
        public static void GivePagesBack()
        {
            try { SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1)); } catch { }
        }
        [System.Runtime.InteropServices.DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();

        /// <summary>The player is in one of this process's windows (the overlay is never in front).</summary>
        public static bool OwnWindowInFront()
        {
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }
        [System.Runtime.InteropServices.DllImport("user32")]
        private static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

        public static bool HearthstoneRunning() => HsWindow.Find() != IntPtr.Zero;

        // ── is an exe running? (Toolhelp: processes only — no per-thread data, unlike Process.GetProcessesByName)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr h);

        /// <summary>The id of a running process with this exe name (e.g. "HearthstoneDeckTracker.exe"), else 0.</summary>
        public static int ProcessId(string exeName)
        {
            IntPtr snap = CreateToolhelp32Snapshot(0x2 /* TH32CS_SNAPPROCESS */, 0);
            if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return 0;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    if (string.Equals(e.szExeFile, exeName, StringComparison.OrdinalIgnoreCase)) return (int)e.th32ProcessID;
                return 0;
            }
            finally { CloseHandle(snap); }
        }

        public static bool Exists(string mutexName)
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(mutexName, out m)) return false;
            m.Dispose();
            return true;
        }

        // ── autostart ────────────────────────────────────────────────────────────────────────────
        public static bool StartsWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k?.GetValue(RunValue) != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunValue, "\"" + ExePath + "\" --autostart");
                    else if (k.GetValue(RunValue) != null) k.DeleteValue(RunValue);
                }
                Log("start with Windows: " + value);
            }
        }

        // ── the HDT plugin, for the both-running warning ─────────────────────────────────────────
        /// <summary>HDT is running and has this toolkit's plugin switched on (its plugins.xml).</summary>
        public static bool HdtPluginActive()
        {
            if (ProcessId("HearthstoneDeckTracker.exe") == 0) return false;
            try
            {
                string xml = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "HearthstoneDeckTracker", "plugins.xml");
                if (!File.Exists(xml)) return false;
                return XDocument.Load(xml).Descendants("PluginSettings").Any(p =>
                    ((string)p.Element("FileName") ?? "").IndexOf("HsbgCardLookup", StringComparison.OrdinalIgnoreCase) >= 0
                    && (string)p.Element("IsEnabled") == "true");
            }
            catch { return false; }
        }

        /// <summary>The Setup wizard's "close down" signal, opened (or made) and reset for this run.</summary>
        public static EventWaitHandle OpenQuitSignal()
        {
            var e = new EventWaitHandle(false, EventResetMode.ManualReset, QuitEvent);
            e.Reset();
            return e;
        }

        /// <summary>The player chose Exit: the watcher must not bring the toolkit back when Hearthstone next
        /// starts. Nothing happens when no watcher runs; the next sign-in starts it again.</summary>
        public static void CloseWatcher()
        {
            EventWaitHandle e;
            if (!EventWaitHandle.TryOpenExisting(WatcherQuitEvent, out e)) return;
            using (e) e.Set();
        }

        public static System.Drawing.Icon TrayIcon()
        {
            try { return new System.Drawing.Icon(Path.Combine(ExeDir, "toolkit.ico"), System.Windows.Forms.SystemInformation.SmallIconSize); }
            catch { return System.Drawing.SystemIcons.Application; }
        }
    }
}
