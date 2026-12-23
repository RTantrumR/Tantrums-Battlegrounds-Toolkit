using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HsbgCardLookup.Host
{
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

        private static bool Detect()
        {
            try
            {
                var ntdll = GetModuleHandle("ntdll.dll");
                if (ntdll != IntPtr.Zero && GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero) return true;
            }
            catch { }
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Wine")) return key != null;
            }
            catch { return false; }
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    }
}
