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
    public volatile bool done;
    public volatile bool stopped;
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
    static void Reply(Stream s, string status, byte[] body)
    {
        var h = Encoding.ASCII.GetBytes(
            "HTTP/1.1 " + status +
            ("\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: " +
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
        if (stopped || done || DateTime.UtcNow >= until || req.Length < 3 || req[1] != path)
        {
            Reply(s, "404 Not Found", new byte[0]);
            return;
        }
        if (req[0] == "GET")
        {
            var page = Encoding.UTF8.GetString(Start.Read("phone"))
                           .Replace("/*BOX*/", remote ? "" : Encoding.UTF8.GetString(Start.Read("box")));
            Reply(s, "200 OK", Encoding.UTF8.GetBytes(page));
            return;
        }
        int n;
        var len = Regex.Match(header, @"(?im)^Content-Length:\s*(\d+)\s*$");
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
    ComboBox list = new ComboBox();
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
        ClientSize = new Size(380, 472);
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        var name = new Label { Text = "扫码发送", Font = new Font(Font.FontFamily, 19, FontStyle.Bold),
                               ForeColor = Color.FromArgb(10, 65, 68) };
        name.SetBounds(22, 16, 176, 46);
        Controls.Add(name);
        clock.SetBounds(213, 25, 142, 30);
        clock.TextAlign = ContentAlignment.TopRight;
        clock.ForeColor = Color.Teal;
        Controls.Add(clock);
        list.DropDownStyle = ComboBoxStyle.DropDownList;
        list.SetBounds(26, 70, 328, 34);
        Controls.Add(list);
        pic.SetBounds(32, 104, 316, 316);
        pic.SizeMode = PictureBoxSizeMode.CenterImage;
        Controls.Add(pic);
        info.SetBounds(24, 414, 245, 52);
        info.TextAlign = ContentAlignment.MiddleLeft;
        info.ForeColor = Color.FromArgb(64, 86, 90);
        Controls.Add(info);
        var link = new LinkLabel { Text = "刷新", LinkBehavior = LinkBehavior.NeverUnderline,
                                   TextAlign = ContentAlignment.MiddleCenter, LinkColor = Color.Teal };
        link.SetBounds(289, 418, 70, 44);
        link.Click += (s, e) => ResetSession();
        Controls.Add(link);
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
                    list.Items.Add("局域网加密    " + a.Address);
        list.Items.Add("跨网传输    Cloudflare");
        list.SelectedIndexChanged += (s, e) => ResetSession();
        Shown += (s, e) =>
        {
            if (list.Items.Count > 1)
                list.SelectedIndex = 0;
            else
            {
                ResetSession();
                info.Text = "无局域网，可选择跨网传输";
            }
        };
        FormClosed += (s, e) =>
        {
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
                    name.Text = "已复制";
                    clock.Text = "Ctrl + V";
                    list.Enabled = link.Enabled = false;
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
    void ResetSession()
    {
        if (current != null)
            current.Stop();
        ShowCode(null);
        var t = current = new Session();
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
            if (list.SelectedIndex < 0)
                return;
            if (list.SelectedIndex < list.Items.Count - 1)
            {
                t.Listen(IPAddress.Parse(list.Text.Split(' ').Last()));
                ShowCode(t.Link(t.url));
                info.Text = "内容加密 · 仅限可信局域网";
                return;
            }
            string exe = Path.Combine(Application.StartupPath, "cloudflared.exe");
            if (!File.Exists(exe))
            {
                info.Text = "请把 cloudflared.exe 放在随手拍程序旁边。";
                return;
            }
            using (var h = SHA256.Create()) using (
                var f = File.OpenRead(exe)) if (BitConverter.ToString(h.ComputeHash(f)).Replace("-", "") != hash)
            {
                info.Text = "跨网组件校验失败，请使用随附版本。";
                return;
            }
            t.remote = true;
            t.Listen(IPAddress.Loopback);
            info.Text = "正在连接…";
            var p = t.tunnel = new Process();
            p.StartInfo = new ProcessStartInfo(
                exe, "tunnel --no-autoupdate --protocol http2 --url http://" +
                         t.socket.LocalEndpoint) { UseShellExecute = false, CreateNoWindow = true,
                                                   RedirectStandardError = true, RedirectStandardOutput = true };
            bool shown = false;
            DataReceivedEventHandler log = (sender, e) =>
            {
                if (e.Data == null || t.stopped)
                    return;
                var m = Regex.Match(e.Data, @"https://[a-z0-9-]+\.trycloudflare\.com\b");
                if (m.Success)
                    try
                    {
                        BeginInvoke(new Action(() =>
                                               {
                                                   if (current == t && !shown && !t.stopped)
                                                   {
                                                       shown = true;
                                                       ShowCode(t.Link(m.Value + t.path));
                                                       info.Text = "跨网加密传输";
                                                   }
                                               }));
                    }
                    catch
                    {
                    }
            };
            p.ErrorDataReceived += log;
            p.OutputDataReceived += log;
            p.EnableRaisingEvents = true;
            p.Exited += (s, e) =>
            {
                try
                {
                    BeginInvoke(new Action(() =>
                                           {
                                               if (current == t && !t.stopped && !t.done)
                                               {
                                                   ShowCode(null);
                                                   info.Text = "跨网连接已断开，请刷新或改用局域网。";
                                               }
                                           }));
                }
                catch
                {
                }
            };
            t.Launch();
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
        }
        catch (Exception ex)
        {
            t.Stop();
            info.Text = "无法启动连接，请刷新或切换网络。\n" + ex.Message;
        }
    }
}
