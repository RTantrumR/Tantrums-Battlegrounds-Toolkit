using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Toolkit.Standalone.Reader
{
    /// <summary>Read-only view of another process's memory. Every read fails soft (0 / null).</summary>
    internal sealed class Mem : IDisposable
    {
        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
        [DllImport("kernel32")]
        private static extern bool CloseHandle(IntPtr h);

        private const uint PROCESS_VM_READ = 0x0010, PROCESS_QUERY_INFORMATION = 0x0400;
        private readonly IntPtr _h;
        private readonly byte[] _b8 = new byte[8];
        public long Reads;      // ReadProcessMemory calls
        public long Asked;      // reads asked for: the calls there would be without a pass's pages

        public Mem(int pid)
        {
            _h = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (_h == IntPtr.Zero) throw new InvalidOperationException("OpenProcess failed, error " + Marshal.GetLastWin32Error());
        }

        public void Dispose() { CloseHandle(_h); }

        public bool TryRead(long addr, byte[] buf, int n)
        {
            if (addr < 0x10000 || addr > 0x7FFFFFFFFFFF) return false;
            Asked++;
            if (_passing && n <= SmallRead) return FromPages(addr, buf, n);
            return Direct(addr, buf, n);
        }

        private bool Direct(long addr, byte[] buf, int n)
        {
            Reads++;
            IntPtr got;
            return ReadProcessMemory(_h, (IntPtr)addr, buf, (IntPtr)n, out got) && (long)got == n;
        }

        // ── One pass's pages (Wine) ──────────────────────────────────────────────────────────────
        // Under Wine every ReadProcessMemory is a round trip to the Wine server, which does the read for us, and
        // a match is a thousand or more small reads four times a second. So there a pass (one walk, one quick
        // look) reads each 4 KB page it touches once and answers its small reads from that copy. On Windows a
        // read is a plain system call and nothing here runs. TOOLKIT_PAGED_READS=1 switches it on there, to test
        // it, and logs what a walk cost every ten seconds.
        private const int PageSize = 4096, SmallRead = 512, MaxPages = 2048, SparePages = 512;
        public static readonly string PagedSwitch = Environment.GetEnvironmentVariable("TOOLKIT_PAGED_READS");
        public static readonly bool Paged = HsbgCardLookup.Host.Wine.Running || PagedSwitch == "1";
        private readonly Dictionary<long, byte[]> _pages = new Dictionary<long, byte[]>();    // null: the page can't be read whole
        private readonly Stack<byte[]> _spare = new Stack<byte[]>();
        private bool _passing;

        /// <summary>Starts a pass: until <see cref="EndPass"/>, a page is read once and what it held then is what
        /// every small read of it gets. Keep a pass short: it must not outlive the moment it describes.</summary>
        public void BeginPass() { if (!Paged) return; DropPages(); _passing = true; }
        public void EndPass() { if (!_passing) return; _passing = false; DropPages(); }

        private void DropPages()
        {
            foreach (var p in _pages.Values) if (p != null && _spare.Count < SparePages) _spare.Push(p);
            _pages.Clear();
        }

        private bool FromPages(long addr, byte[] buf, int n)
        {
            for (int done = 0; done < n; )
            {
                long at = addr + done, start = at & ~(long)(PageSize - 1);
                int off = (int)(at - start), take = Math.Min(n - done, PageSize - off);
                byte[] page;
                if (!_pages.TryGetValue(start, out page))
                {
                    if (_pages.Count >= MaxPages) DropPages();
                    page = _spare.Count > 0 ? _spare.Pop() : new byte[PageSize];
                    if (!Direct(start, page, PageSize)) { _spare.Push(page); page = null; }
                    _pages[start] = page;
                }
                // A page that can't be read whole: the read itself is tried, as it would be without a pass.
                if (page == null) return Direct(addr, buf, n);
                Buffer.BlockCopy(page, off, buf, done, take);
                done += take;
            }
            return true;
        }

        public byte[] Bytes(long addr, int n)
        {
            if (n <= 0 || n > (64 << 20)) return null;
            var b = new byte[n];
            return TryRead(addr, b, n) ? b : null;
        }

        public long Ptr(long addr) { return TryRead(addr, _b8, 8) ? BitConverter.ToInt64(_b8, 0) : 0; }
        public int I32(long addr) { return TryRead(addr, _b8, 4) ? BitConverter.ToInt32(_b8, 0) : 0; }
        public int U16(long addr) { return TryRead(addr, _b8, 2) ? BitConverter.ToUInt16(_b8, 0) : 0; }

        /// <summary>NUL-terminated printable ASCII string, or null when the bytes are not one.</summary>
        public string CStr(long addr, int max = 200)
        {
            if (addr < 0x10000) return null;
            var sb = new StringBuilder();
            var chunk = new byte[64];
            while (sb.Length < max)
            {
                int n = (int)Math.Min(64, 4096 - (addr & 0xFFF));   // never cross a page in one read
                if (!TryRead(addr, chunk, n)) return null;
                for (int i = 0; i < n; i++)
                {
                    byte c = chunk[i];
                    if (c == 0) return sb.ToString();
                    if (c < 0x20 || c > 0x7E) return null;
                    sb.Append((char)c);
                }
                addr += n;
            }
            return null;
        }
    }
}
