using System;
using System.Runtime.InteropServices;

namespace HsbgCardLookup.Host
{
    /// <summary>Whether the toolkit runs under Wine or Proton (on Linux, in the game's prefix). Every
    /// Wine-only path checks this, so on Windows none of them runs.</summary>
    public static class Wine
    {
        private static bool? _running;

        public static bool Running
        {
            get
            {
                if (_running == null) _running = Detect();
                return _running.Value;
            }
        }

        // Wine's ntdll exports wine_get_version; Windows' never does. Only the registry or files would say
        // more, and both can be left over on a Windows PC, where a wrong yes would change the overlay. The
        // wine-staging option that hid the export has been switched off since staging 5.11 (WineHQ bug
        // 49486); a build that still hides it runs as on Windows.
        private static bool Detect()
        {
            try
            {
                var ntdll = GetModuleHandle("ntdll.dll");
                return ntdll != IntPtr.Zero && GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero;
            }
            catch { return false; }
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    }
}
