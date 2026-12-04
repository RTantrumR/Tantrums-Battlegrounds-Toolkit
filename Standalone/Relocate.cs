using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace Toolkit.Standalone
{
    /// <summary>
    /// "Move the toolkit" (Settings → App &amp; updates): the whole folder, data included, goes to another place.
    /// The running copy only copies its program files there and starts the new copy with --moved-from; that
    /// one closes every running copy through the Setup's quit event, takes the data folder over, points the
    /// uninstall entry, the Start menu and desktop shortcuts and the start-with-Windows value at itself and
    /// removes the old folder. Until the data has moved nothing in the old folder is touched, so a failure
    /// leaves the toolkit where it was (the old copy is started again).
    /// </summary>
    internal static class Relocate
    {
        /// <summary>The folder a pick in the folder dialog means: the pick itself when it already carries the
        /// toolkit's name, else a subfolder with that name. Never a folder of the player's own, even an empty
        /// one: a later move and the uninstaller remove the toolkit's folder with everything in it.</summary>
        public static string TargetFor(string picked)
        {
            picked = Shared.NormPath(picked);
            if (string.Equals(Path.GetFileName(picked), Shared.DataFolderName, StringComparison.OrdinalIgnoreCase)) return picked;
            return Path.Combine(picked, Shared.DataFolderName);
        }

        /// <summary>Copies the program to <paramref name="picked"/> and starts it there to finish the move.
        /// Null when that copy has been started (this one is about to be closed by it); else why not:
        /// "same", "inside", "notempty", or the error's own words.</summary>
        public static string Begin(string picked)
        {
            try
            {
                string from = Shared.NormPath(Shared.ExeDir), to = TargetFor(picked);
                if (Shared.SamePath(from, to)) return "same";
                if ((to + "\\").StartsWith(from + "\\", StringComparison.OrdinalIgnoreCase)) return "inside";
                if (Directory.Exists(to) && Directory.GetFileSystemEntries(to).Length > 0) return "notempty";
                Shared.Log("moving the toolkit from " + from + " to " + to);
                Shared.CopyTree(from, to, Shared.UserDataName);
                Process.Start(new ProcessStartInfo(Path.Combine(to, Path.GetFileName(Shared.ExePath)), "--moved-from \"" + from + "\"")
                { UseShellExecute = false, WorkingDirectory = to });
                return null;
            }
            catch (Exception ex)
            {
                Shared.Log("moving the toolkit failed: " + ex);
                return ex.Message;
            }
        }

        /// <summary>In the new copy: close the old ones, take the data, repoint Windows, remove the old folder.
        /// False: the move did not happen and the old copy has been started again.</summary>
        public static bool Finish(string oldDir)
        {
            string here = Shared.NormPath(Shared.ExeDir);
            oldDir = Shared.NormPath(oldDir);
            string oldExe = Path.Combine(oldDir, Path.GetFileName(Shared.ExePath));
            bool watcherWas = Shared.Exists(Shared.WatcherMutex);
            try
            {
                // No log line before the data folder is here: the log lives in it.
                using (var quit = new EventWaitHandle(false, EventResetMode.ManualReset, Shared.QuitEvent))
                {
                    quit.Set();
                    for (int i = 0; i < 60 && (Shared.Exists(Shared.ToolkitMutex) || Shared.Exists(Shared.WatcherMutex)); i++) Thread.Sleep(250);
                    quit.Reset();
                }
                if (Shared.Exists(Shared.ToolkitMutex) || Shared.Exists(Shared.WatcherMutex))
                    throw new IOException("the running toolkit did not close");

                string oldData = Path.Combine(oldDir, Shared.UserDataName);
                if (Directory.Exists(oldData)) Shared.MoveTree(oldData, Path.Combine(here, Shared.UserDataName));
            }
            catch (Exception ex)
            {
                try { Process.Start(oldExe, (watcherWas ? "--autostart " : "") + "--move-failed \"" + ex.Message.Replace('"', '\'') + "\""); } catch { }
                return false;
            }

            Shared.Log("moved here from " + oldDir);
            try { RepointRegistry(oldDir, here); } catch (Exception ex) { Shared.Log("move: registry: " + ex.Message); }
            foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
                try { RepointShortcut(Path.Combine(Environment.GetFolderPath(folder), HsbgCardLookup.ToolkitApp.DisplayName + ".lnk"), oldDir, here); }
                catch (Exception ex) { Shared.Log("move: shortcut: " + ex.Message); }
            // The old copies have only just exited: their files can stay locked for a moment.
            for (int i = 0; i < 20; i++)
            {
                try { if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true); break; }
                catch (Exception ex) { if (i == 19) Shared.Log("move: the old folder could not be removed: " + ex.Message); else Thread.Sleep(250); }
            }
            if (watcherWas) try { Process.Start(Shared.ExePath, "--autostart"); } catch { }
            return true;
        }

        // The Setup's uninstall entry (install folder, uninstaller, icon) and the start-with-Windows value.
        private static void RepointRegistry(string oldDir, string newDir)
        {
            foreach (var key in new[] { Shared.UninstallKey, Shared.RunKey })
                using (var k = Registry.CurrentUser.OpenSubKey(key, true))
                {
                    if (k == null) continue;
                    foreach (var name in k.GetValueNames())
                    {
                        if (key == Shared.RunKey && name != Shared.RunValue) continue;
                        if (k.GetValueKind(name) != RegistryValueKind.String) continue;
                        string v = (string)k.GetValue(name), n = ReplacePath(v, oldDir, newDir);
                        if (n != v) k.SetValue(name, n);
                    }
                }
        }

        private static string ReplacePath(string s, string oldDir, string newDir)
        {
            int at = 0;
            while ((at = s.IndexOf(oldDir, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                // The folder itself, not another one whose name starts the same ("D:\Toolkit2").
                int end = at + oldDir.Length;
                if (end < s.Length && s[end] != '\\' && s[end] != '/' && s[end] != '"' && s[end] != ',') { at = end; continue; }
                s = s.Substring(0, at) + newDir + s.Substring(end);
                at += newDir.Length;
            }
            return s;
        }

        // Through Windows' own shortcut object (WScript.Shell), late-bound: no reference, nothing loaded at other times.
        private static void RepointShortcut(string lnk, string oldDir, string newDir)
        {
            if (!File.Exists(lnk)) return;
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            object sc = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            Type t = sc.GetType();
            string target = (string)t.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null);
            if (target == null || target.IndexOf(oldDir, StringComparison.OrdinalIgnoreCase) < 0) return;
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { ReplacePath(target, oldDir, newDir) });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { newDir });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
    }
}
