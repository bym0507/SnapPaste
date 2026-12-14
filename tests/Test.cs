using System;
using System.Reflection;
using System.Net;
using System.Drawing;
class Test
{
    static void Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            e.Name.StartsWith("QRCoder,") ? Assembly.Load(Start.Read("qr")) : null;
        foreach (bool text in new[] { false, true })
            foreach (bool r in new[] { false, true })
            {
                var t = new Session { remote = r };
                t.deliver = (b, v) => text ? v == "手写 π🥰\nhttps://example.com"
                                           : b.Width == 321 && b.Height == 430 && b.GetPixel(3, 3).R > 210;
                t.Listen(IPAddress.Loopback);
                var link = t.Link(r ? "https://demo-check-trial-here.trycloudflare.com" + t.path : t.url);
                Session.Code(link).Save("work/q" + r + ".png", System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine(t.url + " " + link);
                Console.ReadLine();
                t.Stop();
            }
    }
}
