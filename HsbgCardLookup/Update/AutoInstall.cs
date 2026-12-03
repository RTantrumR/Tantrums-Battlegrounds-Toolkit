using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace HsbgCardLookup.Update
{
    /// <summary>
    /// Installs a newer release by itself (owner, 2026-11-30; laptop test passed the same day): downloads the
    /// release's Setup.exe — the same file a browser gets, so the same hash Defender has already seen — into
    /// %TEMP%, checks it against the SHA-256 digest GitHub publishes for the asset, and runs it silently. The
    /// Setup closes every running copy of the toolkit through its quit event, replaces the files, and keeps
    /// the player's choices (start with Windows from the Run value, match data from the config). A silent
    /// Setup starts nothing afterwards, so the Setup is started by cmd.exe, which then starts the toolkit
    /// again (the watcher when it starts with Windows; it shows the "Updated from X to Y" notice).
    /// Only an installed copy updates itself: a dev build in a work folder never installs a release over
    /// the real install.
    /// </summary>
    internal static class AutoInstall
    {
        public static Action<string> Log;

        private const string AppId = "{9B1E4C7A-5D62-4F0B-8E3C-2A7F6D9C1B45}";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "TantrumsBattlegroundsToolkit";

        private static int _busy;
        private static string _failedVersion;     // a version whose download or check failed: not tried again this run

        /// <summary>A release is installed by itself only once it has been out this long (owner, 2026-11-30):
        /// by then browsers have downloaded the same Setup and Defender knows its hash. Until then nobody is told
        /// about it either, except by "Check for updates".</summary>
        public static readonly TimeSpan Delay = TimeSpan.FromHours(24);

        /// <summary>A version whose Setup was started but is still offered afterwards is not started again
        /// before this much time has passed.</summary>
        public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(12);

        private static readonly System.Collections.Generic.HashSet<string> _saidWait = new System.Collections.Generic.HashSet<string>();

        private static void Say(string s) { try { Log?.Invoke("[update] " + s); } catch { } }

        /// <summary>This copy can install that version by itself: the installed copy, a Setup with a digest,
        /// and no failed try at that version this run. When false, the player has to be told instead.</summary>
        public static bool Handles(UpdateNotice n)
        {
            string exe;
            return n != null && n.AvailableForDownload && !string.IsNullOrEmpty(n.SetupUrl) && !string.IsNullOrEmpty(n.SetupSha256)
                && n.AvailableVersion != _failedVersion && IsInstalledCopy(out exe);
        }

        /// <summary>The time left before that release may be installed by itself (zero once it may).</summary>
        public static TimeSpan WaitLeft(UpdateNotice n)
        {
            if (n?.PublishedUtc == null) return TimeSpan.Zero;
            var left = n.PublishedUtc.Value + Delay - DateTime.UtcNow;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }

        /// <summary>The running exe is the installed copy: the Setup's own folder (its uninstall entry), or
        /// the default install folder.</summary>
        public static bool IsInstalledCopy(out string exe)
        {
            exe = null;
            try
            {
                exe = Process.GetCurrentProcess().MainModule.FileName;
                string dir = Norm(Path.GetDirectoryName(exe));
                string def = Norm(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TantrumsBattlegroundsToolkit"));
                if (string.Equals(dir, def, StringComparison.OrdinalIgnoreCase)) return true;
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    var loc = k?.GetValue("InstallLocation") as string;
                    return !string.IsNullOrEmpty(loc) && string.Equals(dir, Norm(loc), StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        private static string Norm(string p) => Path.GetFullPath(p).TrimEnd('\\', '/');

        /// <summary>
        /// Downloads, checks and starts the Setup of the version the notice offers. Returns true once the
        /// Setup has been started (the toolkit is about to be closed by it). False: not now (in a match, a
        /// dev build, no digest, a failed download): the normal notice stays.
        /// </summary>
        /// <param name="inMatch">Asked before starting, and again after the download.</param>
        /// <param name="starting">Called on the caller's thread just before the Setup starts (the corner notice).</param>
        public static async Task<bool> TryAsync(UpdateNotice n, Func<bool> inMatch, Action<string> starting)
        {
            if (n == null || !n.AvailableForDownload || string.IsNullOrEmpty(n.SetupUrl)) return false;
            if (n.AvailableVersion == _failedVersion) return false;
            if (string.IsNullOrEmpty(n.SetupSha256)) { Say("v" + n.AvailableVersion + ": the release publishes no digest; not installing it by itself"); return false; }
            string exe;
            if (!IsInstalledCopy(out exe)) { Say("not the installed copy (" + exe + "); not installing by itself"); return false; }
            var left = WaitLeft(n);
            if (left > TimeSpan.Zero)
            {
                lock (_saidWait)
                    if (_saidWait.Add(n.AvailableVersion))
                        Say("v" + n.AvailableVersion + " came out " + n.PublishedUtc.Value.ToString("u") + "; installs itself from " + (n.PublishedUtc.Value + Delay).ToString("u"));
                return false;
            }
            if (inMatch()) { Say("v" + n.AvailableVersion + " waits: a match is on"); return false; }
            if (Interlocked.Exchange(ref _busy, 1) == 1) return false;
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "TantrumsBattlegroundsToolkit-update");
                Directory.CreateDirectory(dir);
                string name = Path.GetFileName(new Uri(n.SetupUrl).AbsolutePath);
                if (string.IsNullOrEmpty(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = "Setup.exe";
                string file = Path.Combine(dir, name);

                if (!(File.Exists(file) && Sha256(file) == n.SetupSha256))
                {
                    Say("downloading " + n.SetupUrl);
                    var sw = Stopwatch.StartNew();
                    string part = file + ".part";
                    if (!await DownloadAsync(n.SetupUrl, part).ConfigureAwait(false)) { _failedVersion = n.AvailableVersion; return false; }
                    string got = Sha256(part);
                    if (got != n.SetupSha256)
                    {
                        Say("digest mismatch: got " + got + ", GitHub says " + n.SetupSha256 + "; deleted");
                        TryDelete(part);
                        _failedVersion = n.AvailableVersion;
                        return false;
                    }
                    TryDelete(file);
                    File.Move(part, file);
                    Say("downloaded " + new FileInfo(file).Length + " bytes in " + sw.ElapsedMilliseconds + " ms, sha256 matches");
                }
                else Say("using the already downloaded " + file + " (sha256 matches)");

                // Defender may remove or lock the file right after it was written: look again.
                if (!File.Exists(file)) { Say("the downloaded Setup is gone (removed by antivirus?)"); _failedVersion = n.AvailableVersion; return false; }
                if (inMatch()) { Say("v" + n.AvailableVersion + " downloaded, waits: a match started"); return false; }

                // The Setup restarts the toolkit, which checks again at once. If that version still looks new
                // afterwards (the Setup failed, or the release carries an old version number), it would install
                // again on every start: one try per version every RetryAfter, then the player is told instead.
                string tried = Path.Combine(dir, "tried-" + n.AvailableVersion + ".txt");
                DateTime last = File.Exists(tried) ? File.GetLastWriteTimeUtc(tried) : DateTime.MinValue;
                if (DateTime.UtcNow - last < RetryAfter)
                {
                    Say("v" + n.AvailableVersion + " was already installed by itself at " + last.ToString("u") + " and is still offered; not again before " + (last + RetryAfter).ToString("u"));
                    _failedVersion = n.AvailableVersion;
                    return false;
                }

                bool autostart = false;
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) autostart = k?.GetValue(RunValue) != null; } catch { }
                string log = Path.Combine(dir, "setup-" + n.AvailableVersion + ".log");
                string setupArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=\"" + log + "\"";
                string relaunch = "start \"\" \"" + exe + "\"" + (autostart ? " --autostart" : "");
                // cmd /c "<line>": cmd drops the outer quotes and runs the line as written.
                var psi = new ProcessStartInfo("cmd.exe", "/d /c \"\"" + file + "\" " + setupArgs + " & " + relaunch + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = dir
                };
                File.WriteAllText(tried, DateTime.UtcNow.ToString("o"));
                starting?.Invoke(n.AvailableVersion);
                Process.Start(psi);
                Say("started the Setup of v" + n.AvailableVersion + " (silent; log " + log + "); then: " + relaunch);
                return true;
            }
            catch (Exception ex)
            {
                Say("failed: " + ex.GetType().Name + ": " + ex.Message);
                _failedVersion = n.AvailableVersion;
                return false;
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private static async Task<bool> DownloadAsync(string url, string file)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("TantrumsBattlegroundsToolkit");
                    using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode) { Say("download answered " + (int)resp.StatusCode); return false; }
                        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var dst = File.Create(file))
                            await src.CopyToAsync(dst).ConfigureAwait(false);
                    }
                }
                return true;
            }
            catch (Exception ex) { Say("download failed: " + ex.GetType().Name + ": " + ex.Message); TryDelete(file); return false; }
        }

        private static string Sha256(string file)
        {
            try
            {
                using (var s = File.OpenRead(file))
                using (var h = SHA256.Create())
                    return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
            }
            catch { return null; }
        }

        private static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
    }
}
