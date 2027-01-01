using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace HsbgCardLookup.Net
{
    /// <summary>One panel's picture and its place, in the frame's units.</summary>
    public sealed class StreamPanel
    {
        public string Id;
        public int Version;
        public double X, Y, W, H;
        public byte[] Png;
    }

    /// <summary>Everything the viewers see at a moment. Not changed once published.</summary>
    public sealed class StreamFrame
    {
        public double Width, Height;
        public List<StreamPanel> Panels = new List<StreamPanel>();
        internal int Number;
    }

    /// <summary>
    /// The page OBS opens as a Browser Source, and the panels' pictures behind it: a few lines of HTTP on the loopback
    /// address, so nothing outside this PC can reach it and Windows asks for no permission.
    ///
    /// A web page the player has open could still try the port through their browser. It gets nothing: a request must name
    /// this PC as its host (a site's own name pointed at 127.0.0.1 does not), no answer may be read or shown by another site
    /// (Cross-Origin-Resource-Policy), only GET is answered, and only these three kinds of address exist.
    /// </summary>
    public sealed class StreamServer : IDisposable
    {
        private const int MaxClients = 16, MaxHead = 8192, IdleMs = 15000;
        private static readonly TimeSpan WatchedFor = TimeSpan.FromSeconds(4);

        private readonly TcpListener _listener;
        private readonly int _port;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private StreamFrame _frame;         // the one on show; null = nothing. Under _gate
        // The ones before it: a page told of a picture may ask for it after the next one has taken its place.
        private readonly Queue<StreamFrame> _before = new Queue<StreamFrame>();
        private const int Before = 20;
        private readonly HashSet<TcpClient> _clients = new HashSet<TcpClient>();
        private readonly string _run = Guid.NewGuid().ToString("N").Substring(0, 8);     // a restarted toolkit's pictures are not the old ones
        private volatile bool _closed;
        private long _lastAsked;            // ticks of the last page's question
        private volatile int _pageHeight = 1080;
        private int _number;

        /// <summary>A page is open and asking.</summary>
        public bool Watched => DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAsked) < WatchedFor.Ticks;
        /// <summary>That page's height in pixels.</summary>
        public int PageHeight => _pageHeight;

        /// <summary>Throws when the port is taken.</summary>
        public static StreamServer Start(int port, Action<string> log) => new StreamServer(port, log);

        private StreamServer(int port, Action<string> log)
        {
            _port = port; _log = log;
            _listener = new TcpListener(IPAddress.Loopback, port);
            _listener.ExclusiveAddressUse = true;       // no other program can sit on the same port beside it
            _listener.Start();
            new Thread(Accept) { IsBackground = true, Name = "stream" }.Start();
            _log?.Invoke("[stream] on at port " + port);
        }

        public void Publish(StreamFrame frame)
        {
            lock (_gate)
            {
                if (_frame != null) _before.Enqueue(_frame);
                while (_before.Count > Before) _before.Dequeue();
                frame.Number = ++_number; _frame = frame;
            }
        }

        /// <summary>Nothing to show until the next frame.</summary>
        public void Clear() { lock (_gate) { _frame = null; _before.Clear(); } }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { _listener.Stop(); } catch { }
            lock (_gate) { foreach (var c in _clients) try { c.Close(); } catch { } }
            _log?.Invoke("[stream] off");
        }

        private void Accept()
        {
            while (!_closed)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch { if (_closed) return; Thread.Sleep(200); continue; }
                bool room;
                lock (_gate) { room = !_closed && _clients.Count < MaxClients; if (room) _clients.Add(client); }
                if (!room) { client.Close(); continue; }
                new Thread(() => Serve(client)) { IsBackground = true, Name = "stream page" }.Start();
            }
        }

        // One connection, for as long as the page keeps it.
        private void Serve(TcpClient client)
        {
            try
            {
                client.NoDelay = true; client.ReceiveTimeout = IdleMs; client.SendTimeout = IdleMs;
                using (var net = client.GetStream())
                {
                    var buffer = new byte[MaxHead];
                    int held = 0;
                    while (!_closed)
                    {
                        int end;
                        while ((end = HeadEnd(buffer, held)) < 0)
                        {
                            if (held == buffer.Length) return;
                            int n = net.Read(buffer, held, buffer.Length - held);
                            if (n <= 0) return;
                            held += n;
                        }
                        string head = Encoding.ASCII.GetString(buffer, 0, end);
                        Buffer.BlockCopy(buffer, end, buffer, 0, held -= end);
                        if (!Answer(net, head)) return;
                    }
                }
            }
            catch { }       // the page went away
            finally { lock (_gate) _clients.Remove(client); try { client.Close(); } catch { } }
        }

        private static int HeadEnd(byte[] b, int n)
        {
            for (int i = 3; i < n; i++) if (b[i] == '\n' && b[i - 1] == '\r' && b[i - 2] == '\n' && b[i - 3] == '\r') return i + 1;
            return -1;
        }

        // False: the connection is done with.
        private bool Answer(Stream net, string head)
        {
            string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None), first = lines[0].Split(' ');
            var hosts = lines.Skip(1).Where(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).Select(l => l.Substring(5).Trim()).ToList();
            string p = ":" + _port.ToString(CultureInfo.InvariantCulture);
            if (first.Length != 3 || first[0] != "GET") { Send(net, "405 Method Not Allowed", "text/plain", new byte[0], false); return false; }
            if (hosts.Count != 1 || (!hosts[0].Equals("localhost" + p, StringComparison.OrdinalIgnoreCase) && hosts[0] != "127.0.0.1" + p)) { Send(net, "403 Forbidden", "text/plain", new byte[0], false); return false; }

            string path = first[1], query = "";
            int q = path.IndexOf('?');
            if (q >= 0) { query = path.Substring(q + 1); path = path.Substring(0, q); }
            if (path == "/") { Send(net, "200 OK", "text/html; charset=utf-8", PageBytes, false); return true; }
            if (path == "/state")
            {
                int h;
                if (query.StartsWith("h=", StringComparison.Ordinal) && int.TryParse(query.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out h) && h > 0) _pageHeight = Math.Min(h, 4320);
                Interlocked.Exchange(ref _lastAsked, DateTime.UtcNow.Ticks);
                StreamFrame now;
                lock (_gate) now = _frame;
                Send(net, "200 OK", "application/json", Encoding.UTF8.GetBytes(State(now)), false);
                return true;
            }
            byte[] png = null;
            lock (_gate) png = (_frame?.Panels ?? new List<StreamPanel>()).Concat(_before.SelectMany(b => b.Panels)).FirstOrDefault(x => path == Address(x))?.Png;
            if (png == null) { Send(net, "404 Not Found", "text/plain", new byte[0], false); return true; }
            Send(net, "200 OK", "image/png", png, true);
            return true;
        }

        private string Address(StreamPanel p) => "/p/" + _run + "/" + p.Id + "-" + p.Version.ToString(CultureInfo.InvariantCulture) + ".png";

        private string State(StreamFrame f)
        {
            Func<double, string> n = v => v.ToString("0.##", CultureInfo.InvariantCulture);
            if (f == null) return "{\"n\":\"" + _run + "-0\",\"w\":1920,\"h\":1080,\"p\":[]}";
            return "{\"n\":\"" + _run + "-" + f.Number.ToString(CultureInfo.InvariantCulture) + "\",\"w\":" + n(f.Width) + ",\"h\":" + n(f.Height) + ",\"p\":["
                + string.Join(",", f.Panels.Select(p => "{\"id\":\"" + p.Id + "\",\"src\":\"" + Address(p) + "\",\"x\":" + n(p.X) + ",\"y\":" + n(p.Y) + ",\"w\":" + n(p.W) + ",\"h\":" + n(p.H) + "}")) + "]}";
        }

        private static void Send(Stream net, string status, string type, byte[] body, bool keep)
        {
            var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length.ToString(CultureInfo.InvariantCulture)
                + "\r\nCache-Control: " + (keep ? "private, max-age=3600, immutable" : "no-store")
                + "\r\nCross-Origin-Resource-Policy: same-origin\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n\r\n");
            var all = new byte[head.Length + body.Length];
            Buffer.BlockCopy(head, 0, all, 0, head.Length);
            Buffer.BlockCopy(body, 0, all, head.Length, body.Length);
            net.Write(all, 0, all.Length);
        }

        // A see-through page the size of the source, with the game's area fitted into its middle. A changed panel's new picture is
        // loaded before it takes the old one's place, so nothing blinks. With the toolkit closed the panels go after
        // a few seconds and come back with it.
        private static readonly byte[] PageBytes = Encoding.UTF8.GetBytes(@"<!DOCTYPE html>
<html><head><meta charset=""utf-8""><title>Tantrum's BG Toolkit - Stream layout</title>
<style>html,body{margin:0;height:100%;overflow:hidden;background:transparent}#g{position:absolute;transform-origin:0 0}#g img{position:absolute;display:block}</style></head>
<body><div id=""g""></div><script>
const g=document.getElementById('g'),on={};let last='',size=[1920,1080],misses=0;
function fit(){const k=Math.min(innerWidth/size[0],innerHeight/size[1]);g.style.width=size[0]+'px';g.style.height=size[1]+'px';
 g.style.transform='translate('+(innerWidth-size[0]*k)/2+'px,'+(innerHeight-size[1]*k)/2+'px) scale('+k+')';}
addEventListener('resize',fit);fit();
function clear(){for(const id in on){on[id].remove();delete on[id];}last='';}
async function show(s){size=[s.w,s.h];fit();
 const next=await Promise.all(s.p.map(async(p,z)=>{let i=on[p.id];
  if(!i||i.dataset.src!==p.src){i=new Image();i.dataset.src=p.src;i.src=p.src;await i.decode();}
  return[p,i,z];}));
 for(const id in on)if(!s.p.some(p=>p.id===id)){on[id].remove();delete on[id];}
 for(const[p,i,z]of next){Object.assign(i.style,{left:p.x+'px',top:p.y+'px',width:p.w+'px',height:p.h+'px',zIndex:z});
  if(on[p.id]!==i){if(on[p.id])on[p.id].replaceWith(i);else g.appendChild(i);on[p.id]=i;}}}
async function ask(){try{const s=await(await fetch('/state?h='+Math.round(innerHeight*devicePixelRatio))).json();misses=0;if(s.n!==last){await show(s);last=s.n;}}
 catch(e){if(++misses===12)clear();}setTimeout(ask,250);}
ask();
</script></body></html>");
    }
}
