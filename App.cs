using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Linq;
using QRCoder;
using System.Runtime.InteropServices;
class Start
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    public static byte[] Read(string name)
    {
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            byte[] b = new byte[s.Length];
            s.Read(b, 0, b.Length);
            return b;
        }
    }
    [STAThread]
    static void Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            e.Name.StartsWith("QRCoder,") ? Assembly.Load(Read("qr")) : null;
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.Run(new Snap());
    }
}
// A QR code grants write access to one clipboard item for up to 60 seconds.
class Session
{
    public string path = "/" + Convert.ToBase64String(RandomBytes(18)).Replace('+', '-').Replace('/', '_');
    public byte[] keys = RandomBytes(64);
    public string Link(string endpoint)
    {
        return endpoint + "#" + Convert.ToBase64String(keys);
    }
    public bool remote;
    public bool outbound { get; private set; }
    public bool photo { get; private set; }
    byte[] sealedItem, receipt;
    int claimed;
    byte[] Sign(byte[] data)
    {
        using (var h = new HMACSHA256(keys.Skip(32).ToArray())) return h.ComputeHash(data);
    }
    static bool Equal(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length)
            return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++)
            diff |= a[i] ^ b[i];
        return diff == 0;
    }
    // Only the explicit desktop action creates a phone-bound snapshot.
    public void Prepare(byte[] item)
    {
        if (item.Length < 2 || item.Length > 8388609)
            throw new InvalidDataException();
        photo = item[0] == 2;
        using (var aes = Aes.Create())
        {
            aes.Key = keys.Take(32).ToArray();
            aes.GenerateIV();
            using (var encrypt = aes.CreateEncryptor())
            {
                var cipher = encrypt.TransformFinalBlock(item, 0, item.Length);
                var body = aes.IV.Concat(cipher).ToArray();
                var tag = Sign(body);
                receipt = Sign(new byte[] { 3 }.Concat(tag).ToArray());
                sealedItem = body.Concat(tag).ToArray();
            }
        }
        outbound = true;
    }
    void SendItem(Stream stream, BufferedStream input, int length)
    {
        if (length != 32 || stopped || done)
        {
            Reply(stream, "400 Bad Request", new byte[0]);
            return;
        }
        var token = new byte[32];
        for (int i = 0; i < 32;)
        {
            int n = input.Read(token, i, 32 - i);
            if (n <= 0)
                return;
            i += n;
        }
        if (stopped || done || DateTime.UtcNow >= until)
            return;
        if (Equal(token, Sign(new byte[] { 2 })) && Interlocked.CompareExchange(ref claimed, 1, 0) == 0)
        {
            var item = Interlocked.Exchange(ref sealedItem, null);
            if (item != null)
                Reply(stream, "200 OK", item, "application/octet-stream");
        }
        else if (claimed == 1 && Equal(token, receipt))
        {
            done = true;
            Array.Clear(keys, 0, keys.Length);
            Reply(stream, "200 OK", new byte[0]);
        }
        else
            Reply(stream, "410 Gone", new byte[0]);
    }
    public volatile bool done;
    public volatile bool stopped;
    // The transport outlives individual QR sessions, never the window.
    public volatile Session route;
    public string publicBase;
    public volatile bool reachable;
    public byte[] CopyPending()
    {
        var packet = sealedItem;
        return packet == null || stopped || done ? null : Open(packet);
    }
    public TcpListener socket;
    public Process tunnel;
    IntPtr job;
    [DllImport("kernel32.dll")]
    static extern IntPtr CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] info, int size);
    [DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);
    public void Launch()
    {
        job = CreateJobObject(IntPtr.Zero, null);
        // Extended limit information, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE.
        var limits = new byte[IntPtr.Size == 8 ? 144 : 112];
        limits[17] = 0x20;
        if (job == IntPtr.Zero || !SetInformationJobObject(job, 9, limits, limits.Length))
            throw new Exception("无法设置进程保护");
        tunnel.Start();
        if (!AssignProcessToJobObject(job, tunnel.Handle))
            throw new Exception("无法绑定跨网组件");
    }
    public DateTime until = DateTime.UtcNow.AddSeconds(60);
    public Func<Bitmap, string, bool> deliver;
    public string url;
    int busy;
    SemaphoreSlim limit = new SemaphoreSlim(6);
    static byte[] RandomBytes(int n)
    {
        byte[] b = new byte[n];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
        return b;
    }
    public static Bitmap Code(string url, int pixels = 304)
    {
        using (var g = new QRCodeGenerator()) using (var d = g.CreateQrCode(url, QRCodeGenerator.ECCLevel.M)) using (
            var q = new QRCode(d)) return q.GetGraphic(Math.Max(2, pixels / d.ModuleMatrix.Count));
    }
    public void Listen(IPAddress ip)
    {
        socket = new TcpListener(ip, 0);
        socket.Start(8);
        url = "http://" + socket.LocalEndpoint + path;
        ThreadPool.QueueUserWorkItem(delegate {
            try
            {
                while (!stopped)
                {
                    var c = socket.AcceptTcpClient();
                    if (!limit.Wait(0))
                    {
                        c.Close();
                        continue;
                    }
                    ThreadPool.QueueUserWorkItem(delegate {
                        try
                        {
                            Serve(c);
                        }
                        catch
                        {
                        }
                        finally
                        {
                            c.Close();
                            limit.Release();
                        }
                    });
                }
            }
            catch
            {
            }
        });
    }
    public void Stop()
    {
        stopped = true;
        sealedItem = null;
        receipt = null;
        Array.Clear(keys, 0, keys.Length);
        if (socket != null)
            socket.Stop();
        if (job != IntPtr.Zero)
        {
            CloseHandle(job);
            job = IntPtr.Zero;
        }
        try
        {
            if (tunnel != null && !tunnel.HasExited)
            {
                tunnel.Kill();
                tunnel.WaitForExit(500);
            }
        }
        catch
        {
        }
    }
    static void Reply(Stream s, string status, byte[] body, string mime = "text/html; charset=utf-8")
    {
        var h = Encoding.ASCII.GetBytes(
            "HTTP/1.1 " + status +
            ("\r\nContent-Type: " + mime + "\r\nCache-Control: no-store\r\nReferrer-Policy: " +
             "no-referrer\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: default-src 'none'; style-src " +
             "'unsafe-inline'; script-src 'unsafe-inline'; img-src blob:; connect-src 'self'; base-uri " +
             "'none'\r\nConnection: close\r\nContent-Length: ") +
            body.Length + "\r\n\r\n");
        s.Write(h, 0, h.Length);
        s.Write(body, 0, body.Length);
    }
    // Verify HMAC over IV + ciphertext before attempting AES-CBC decryption.
    public byte[] Open(byte[] b)
    {
        if (b.Length < 64 || b.Length % 16 != 0)
            throw new InvalidDataException();
        using (var h = new HMACSHA256(keys.Skip(32).ToArray()))
        {
            var tag = h.ComputeHash(b, 0, b.Length - 32);
            int diff = 0;
            for (int i = 0; i < 32; i++)
                diff |= tag[i] ^ b[b.Length - 32 + i];
            if (diff != 0)
                throw new InvalidDataException();
        }
        using (var aes = Aes.Create()) using (
            var dec = aes.CreateDecryptor(keys.Take(32).ToArray(),
                                          b.Take(16).ToArray())) return dec.TransformFinalBlock(b, 16, b.Length - 48);
    }
    void Serve(TcpClient c)
    {
        c.ReceiveTimeout = 12000;
        c.SendTimeout = 4000;
        var s = c.GetStream();
        var buf = new BufferedStream(s, 8192);
        int last = 0;
        var head = new StringBuilder();
        while (last != 0x0d0a0d0a)
        {
            int x = buf.ReadByte();
            if (x < 0 || head.Length >= 16384)
                return;
            head.Append((char)x);
            last = (last << 8) | x;
        }
        string header = head.ToString();
        var req = header.Split(' ');
        var target = route;
        if (target != null)
        {
            if (stopped)
                return;
            if (req.Length >= 3 && req[0] == "GET" && req[1] == path)
            {
                Reply(s, "200 OK", Encoding.ASCII.GetBytes("ready" + path), "text/plain");
                return;
            }
            target.Dispatch(s, buf, header, req);
            return;
        }
        Dispatch(s, buf, header, req);
    }
    void Dispatch(Stream s, BufferedStream buf, string header, string[] req)
    {
        if (stopped || done || DateTime.UtcNow >= until || req.Length < 3 || req[1] != path)
        {
            Reply(s, "404 Not Found", new byte[0]);
            return;
        }
        if (req[0] == "GET")
        {
            var page = Encoding.UTF8.GetString(Start.Read(outbound ? "receive" : "phone"))
                           .Replace("/*BOX*/", remote && !outbound ? "" : Encoding.UTF8.GetString(Start.Read("box")));
            if (outbound)
                page =
                    page.Replace("/*TTL*/ 0", Math.Max(0, (int)(until - DateTime.UtcNow).TotalMilliseconds).ToString());
            Reply(s, "200 OK", Encoding.UTF8.GetBytes(page));
            return;
        }
        int n;
        var len = Regex.Match(header, @"(?im)^Content-Length:\s*(\d+)\s*$");
        if (outbound)
        {
            if (req[0] == "POST" && int.TryParse(len.Groups[1].Value, out n))
                SendItem(s, buf, n);
            else
                Reply(s, "400 Bad Request", new byte[0]);
            return;
        }
        if (req[0] != "POST" || !int.TryParse(len.Groups[1].Value, out n) || n < 64 || n % 16 != 0 || n > 8000000 ||
            Interlocked.CompareExchange(ref busy, 1, 0) != 0)
        {
            Reply(s, "400 Bad Request", new byte[0]);
            return;
        }
        try
        {
            var b = new byte[n];
            for (int i = 0; i < n;)
            {
                int r = buf.Read(b, i, n - i);
                if (r <= 0)
                    return;
                i += r;
            }
            if (done || stopped)
                return;
            byte[] ack;
            try
            {
                var receipt = new byte[33];
                receipt[0] = 1;
                Buffer.BlockCopy(b, n - 32, receipt, 1, 32);
                b = Open(b);
                using (var mac = new HMACSHA256(keys.Skip(32).ToArray())) ack =
                    Encoding.ASCII.GetBytes(Convert.ToBase64String(mac.ComputeHash(receipt)));
            }
            catch (InvalidDataException)
            {
                Reply(s, "400 Bad Request", new byte[0]);
                return;
            }
            if (stopped || DateTime.UtcNow >= until || b.Length < 2)
                return;
            if (b[0] == 1)
            {
                if (b.Length > 1048577)
                    return;
                string text = new UTF8Encoding(false, true).GetString(b, 1, b.Length - 1);
                if (text.Contains("\0"))
                    return;
                if (!deliver(null, text))
                {
                    Reply(s, "503 Busy", new byte[0]);
                    return;
                }
            }
            else
            {
                if (b[0] != 255 || b[1] != 216)
                    return;
                using (var ms = new MemoryStream(b)) using (var im = Image.FromStream(ms, false, false))
                {
                    if (im.Width > 3000 || im.Height > 3000 || stopped || DateTime.UtcNow >= until)
                        return;
                    using (var bmp = new Bitmap(im)) if (!deliver(bmp, null))
                    {
                        Reply(s, "503 Busy", new byte[0]);
                        return;
                    }
                }
            }
            done = true;
            Array.Clear(keys, 0, keys.Length);
            Reply(s, "200 OK", ack);
        }
        finally
        {
            Interlocked.Exchange(ref busy, 0);
        }
    }
}

class Snap : Form
{
    Session bridge;
    DateTime limitedUntil;
    Button share = new SendButton();
    Label name;
    ModeTabs tabs = new ModeTabs();
    System.Collections.Generic.List<IPAddress> addresses = new System.Collections.Generic.List<IPAddress>();
    LinkLabel network = new LinkLabel { LinkBehavior = LinkBehavior.NeverUnderline, LinkColor = Color.Teal,
                                        TextAlign = ContentAlignment.MiddleCenter };
    int addressIndex;
    bool NoNetwork
    {
        get {
            return !tabs.Remote && addresses.Count == 0;
        }
    }
    Label info = new Label(), clock = new Label();
    PictureBox pic = new PictureBox();
    Session current;
    DateTime finish = DateTime.MaxValue;
    System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    const string hash = "D0E5EA55D46D0D28E5B55029F5A960B08751594634EB75E43652AEEB0082BCBA";
    public Snap()
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = "SnapPaste";
        ClientSize = new Size(396, 560);
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        name = new Label { Text = "扫码发送", Font = new Font(Font.FontFamily, 19, FontStyle.Bold),
                           ForeColor = Color.FromArgb(10, 65, 68) };
        name.SetBounds(23, 17, 205, 45);
        Controls.Add(name);
        clock.SetBounds(235, 25, 134, 30);
        clock.TextAlign = ContentAlignment.TopRight;
        clock.ForeColor = Color.Teal;
        Controls.Add(clock);
        tabs.SetBounds(26, 72, 344, 46);
        tabs.Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold);
        Controls.Add(tabs);
        network.SetBounds(25, 428, 346, 28);
        network.Font = new Font(Font.FontFamily, 9f);
        network.Click += (s, e) =>
        {
            if (addresses.Count > 1 && !tabs.Remote)
            {
                addressIndex = (addressIndex + 1) % addresses.Count;
                Renew();
            }
        };
        Controls.Add(network);
        pic.SetBounds(44, 120, 308, 308);
        pic.SizeMode = PictureBoxSizeMode.CenterImage;
        Controls.Add(pic);
        info.SetBounds(26, 452, 272, 42);
        info.TextAlign = ContentAlignment.MiddleLeft;
        info.ForeColor = Color.FromArgb(64, 86, 90);
        Controls.Add(info);
        var link = new LinkLabel { Text = "刷新", LinkBehavior = LinkBehavior.NeverUnderline,
                                   TextAlign = ContentAlignment.MiddleCenter, LinkColor = Color.Teal };
        link.SetBounds(300, 452, 72, 42);
        link.Click += (s, e) => Renew();
        Controls.Add(link);
        share.SetBounds(26, 496, 344, 46);
        share.FlatStyle = FlatStyle.Flat;
        share.FlatAppearance.BorderSize = 0;
        share.BackColor = Color.FromArgb(0, 110, 92);
        share.ForeColor = Color.White;
        share.Click += (s, e) =>
        {
            if (current == null || current.done || NoNetwork)
                return;
            if (current.outbound)
            {
                ResetSession();
                return;
            }
            try
            {
                var item = Snapshot();
                try
                {
                    ResetSession(item);
                }
                finally
                {
                    Array.Clear(item, 0, item.Length);
                }
            }
            catch (InvalidDataException ex)
            {
                info.Text = ex.Message;
            }
            catch
            {
                info.Text = "剪贴板读取失败，请重试";
            }
        };
        Controls.Add(share);
        using (var g = CreateGraphics())
        {
            float dpi = g.DpiX / 96f;
            Scale(new SizeF(dpi, dpi));
        }
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(a => a.OperationalStatus == OperationalStatus.Up &&
                                 a.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                     .OrderByDescending(a => a.GetIPProperties().GatewayAddresses.Count))
            foreach (var a in nic.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                    addresses.Add(a.Address);
        tabs.Changed += () => Renew(true);
        Shown += (s, e) => ResetSession();
        FormClosed += (s, e) =>
        {
            CloseBridge();
            if (current != null)
                current.Stop();
        };
        tick.Interval = 200;
        tick.Tick += (s, e) =>
        {
            var t = current;
            if (t == null)
                return;
            if (t.done)
            {
                if (finish == DateTime.MaxValue)
                {
                    finish = DateTime.UtcNow.AddMilliseconds(1100);
                    ShowCode(null);
                    info.Text = "";
                    name.Text = t.outbound ? "已送达" : "已复制";
                    clock.Text = t.outbound ? "手机已接收" : "Ctrl + V";
                    share.Enabled = false;
                    tabs.Enabled = network.Enabled = link.Enabled = false;
                }
                if (DateTime.UtcNow >= finish)
                    Close();
                return;
            }
            int left = (int)Math.Ceiling((t.until - DateTime.UtcNow).TotalSeconds);
            clock.Text = Math.Max(0, left) + " s";
            if (left <= 0)
                Close();
        };
        tick.Start();
    }
    void ShowCode(string url)
    {
        var old = pic.Image;
        pic.Image = url == null ? null : Session.Code(url, pic.Width - 4);
        if (old != null)
            old.Dispose();
    }
    static byte[] Snapshot()
    {
        using (var buffer = new MemoryStream())
        {
            if (Clipboard.ContainsText())
            {
                var bytes = Encoding.UTF8.GetBytes(Clipboard.GetText());
                if (bytes.Length == 0 || bytes.Length > 1048576)
                    throw new InvalidDataException("请复制 1 MiB 以内的文字");
                buffer.WriteByte(1);
                buffer.Write(bytes, 0, bytes.Length);
            }
            else if (Clipboard.ContainsImage())
            {
                using (var img = Clipboard.GetImage())
                {
                    if (img == null || (long)img.Width * img.Height > 16000000)
                        throw new InvalidDataException("图片过大，请先裁剪");
                    buffer.WriteByte(2);
                    using (var png = new MemoryStream())
                    {
                        img.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                        if (png.Length > 8388608)
                            throw new InvalidDataException("图片超过 8 MiB，请先裁剪");
                        png.WriteTo(buffer);
                    }
                }
            }
            else
                throw new InvalidDataException("请先复制一段文字或图片");
            return buffer.ToArray();
        }
    }
    void Renew(bool modeChanged = false)
    {
        if (current == null || current.done)
            return;
        if (!modeChanged && current.remote && limitedUntil > DateTime.UtcNow)
        {
            info.Text = "跨网限流 (429)，请稍后重开";
            return;
        }
        byte[] saved = null;
        try
        {
            if (current.outbound)
                saved = current.CopyPending();
            if (current.outbound && saved == null && !modeChanged)
            {
                info.Text = "已领取，请返回后重新发送";
                return;
            }
            ResetSession(saved);
        }
        catch
        {
            info.Text = "请返回后重新发送";
        }
        finally
        {
            if (saved != null)
                Array.Clear(saved, 0, saved.Length);
        }
    }
    void ResetSession(byte[] item = null)
    {
        if (current != null)
            current.Stop();
        if (!tabs.Remote)
            CloseBridge();
        ShowCode(null);
        var t = current = new Session();
        if (item != null)
            t.Prepare(item);
        name.Text = t.outbound ? "扫码接收" : "扫码发送";
        share.Text = t.outbound ? "返回拍照与粘贴" : "发送电脑剪贴板到手机";
        t.deliver = (b, text) => (bool)Invoke(new Func<bool>(
            () =>
            {
                if (current != t || t.stopped || DateTime.UtcNow >= t.until)
                    return false;
                try
                {
                    var d = new DataObject();
                    if (text != null)
                        d.SetText(text, TextDataFormat.UnicodeText);
                    else
                    {
                        d.SetImage(b);
                        var png = new MemoryStream();
                        b.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                        png.Position = 0;
                        d.SetData("PNG", false, png);
                    }
                    foreach (string format in new[] { "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard",
                                                      "ExcludeClipboardContentFromMonitorProcessing" })
                        d.SetData(format, false, new MemoryStream(new byte[4]));
                    Clipboard.SetDataObject(d, true, 8, 60);
                    return true;
                }
                catch
                {
                    info.Text = "剪贴板正忙，请在手机上重试。";
                    return false;
                }
            }));
        try
        {
            network.Visible = !tabs.Remote && addresses.Count > 1;
            if (network.Visible)
                network.Text = addresses[addressIndex].ToString() + "   ·   切换网卡";
            if (NoNetwork)
            {
                info.Text = "未连接局域网";
                return;
            }
            if (!tabs.Remote)
            {
                t.Listen(addresses[addressIndex]);
                ShowCode(t.Link(t.url));
                info.Text = t.outbound ? (t.photo ? "图片 · 手机扫码查看" : "文字 · 仅限可信局域网")
                                       : "内容加密 · 仅限可信局域网";
                return;
            }
            t.remote = true;
            if (limitedUntil > DateTime.UtcNow)
            {
                info.Text = "跨网限流 (429)，请稍后重开";
                return;
            }
            info.Text = "正在连接跨网服务…";
            if (bridge != null && !bridge.stopped)
            {
                bridge.route = t;
                if (bridge.reachable)
                    DisplayRemote();
                return;
            }
            var exe = Path.Combine(Application.StartupPath, "cloudflared.exe");
            if (!File.Exists(exe))
            {
                info.Text = "缺少 cloudflared.exe";
                return;
            }
            using (var h = SHA256.Create()) using (
                var f = File.OpenRead(exe)) if (BitConverter.ToString(h.ComputeHash(f)).Replace("-", "") != hash)
            {
                info.Text = "跨网组件版本不匹配";
                return;
            }
            var b = bridge = new Session { route = t };
            b.Listen(IPAddress.Loopback);
            var p = b.tunnel = new Process();
            p.StartInfo = new ProcessStartInfo(
                exe, "tunnel --no-autoupdate --protocol http2 --url http://" +
                         b.socket.LocalEndpoint) { UseShellExecute = false, CreateNoWindow = true,
                                                   RedirectStandardError = true, RedirectStandardOutput = true };
            int limited = 0;
            DataReceivedEventHandler log = (sender, e) =>
            {
                if (b.stopped || e.Data == null)
                    return;
                if (Regex.IsMatch(e.Data, @"\b429\b|too many requests", RegexOptions.IgnoreCase))
                {
                    Interlocked.Exchange(ref limited, 1);
                    return;
                }
                var m = Regex.Match(e.Data, @"https://[a-z0-9-]+\.trycloudflare\.com\b");
                if (m.Success && Interlocked.CompareExchange(ref b.publicBase, m.Value, null) == null)
                {
                    Post(b, () => info.Text = "正在验证公网连接…");
                    ThreadPool.QueueUserWorkItem(
                        _ => CheckBridge(b));
                }
            };
            p.ErrorDataReceived += log;
            p.OutputDataReceived += log;
            b.Launch();
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
            ThreadPool.QueueUserWorkItem(
                _ =>
                {
                    try
                    {
                        p.WaitForExit();
                    }
                    catch
                    {
                        return;
                    }
                    Post(b, () =>
                            {
                                bool throttled = Interlocked.CompareExchange(ref limited, 0, 0) != 0;
                                if (throttled)
                                    limitedUntil = DateTime.UtcNow.AddMinutes(1);
                                CloseBridge();
                                ShowCode(null);
                                info.Text = throttled ? "跨网限流 (429)，请稍后重开" : "连接已断开，请刷新重试";
                            });
                });
        }
        catch (Exception)
        {
            CloseBridge();
            info.Text = "无法启动，请检查网络或组件";
        }
    }
    void CloseBridge()
    {
        var b = bridge;
        bridge = null;
        if (b != null)
            b.Stop();
    }
    void Post(Session b, Action action)
    {
        if (b.stopped)
            return;
        try
        {
            BeginInvoke(new Action(() =>
                                   {
                                       if (bridge == b && !b.stopped && !current.done)
                                           action();
                                   }));
        }
        catch (InvalidOperationException)
        {
        }
    }
    void DisplayRemote()
    {
        var t = current;
        if (t == null || !t.remote || t.stopped || t.done || DateTime.UtcNow >= t.until)
            return;
        ShowCode(t.Link(bridge.publicBase + t.path));
        info.Text = t.outbound ? (t.photo ? "图片 · 手机扫码查看" : "文字 · 手机点接收") : "跨网加密传输";
    }
    // This check uses a separate random path. No session key or clipboard data leaves the PC.
    public static bool Probe(string origin, string path)
    {
        try
        {
            var request = (HttpWebRequest)WebRequest.Create(origin + path);
            request.AllowAutoRedirect = false;
            request.Timeout = 3500;
            request.ReadWriteTimeout = 3000;
            request.KeepAlive = false;
            using (var response = (HttpWebResponse)request.GetResponse()) using (
                var reader = new StreamReader(response.GetResponseStream()))
            {
                var expected = "ready" + path;
                var data = new char[expected.Length + 1];
                return response.StatusCode == HttpStatusCode.OK &&
                       reader.ReadBlock(data, 0, data.Length) == expected.Length &&
                       new string(data, 0, expected.Length) == expected;
            }
        }
        catch (WebException e)
        {
            if (e.Response != null)
                e.Response.Close();
            return false;
        }
        catch
        {
            return false;
        }
    }
    void CheckBridge(Session b)
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
        for (int i = 0; !b.stopped; i++)
        {
            if (Probe(b.publicBase, b.path))
            {
                Post(b, () =>
                        {
                            b.reachable = true;
                            DisplayRemote();
                        });
                return;
            }
            if (i == 3)
                Post(b, () => info.Text = "公网尚未连通，正在重试…");
            Thread.Sleep(Math.Min(3000, 600 + i * 300));
        }
    }
}
