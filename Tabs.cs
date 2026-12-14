using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Windows.Forms;

sealed class ModeTabs : Control
{
    public bool Remote { get; private set; }
    public event Action Changed;
    readonly Timer timer = new Timer { Interval = 15 };
    readonly Stopwatch watch = new Stopwatch();
    float start, position;

    public ModeTabs()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = "传输方式";
        AccessibleRole = AccessibleRole.PageTabList;
        timer.Tick += (s, e) =>
        {
            double t = Math.Min(1, watch.Elapsed.TotalMilliseconds / 185.0);
            position = start + ((Remote ? 1f : 0f) - start) * (float)(1 - Math.Pow(1 - t, 3));
            if (t >= 1)
                timer.Stop();
            Invalidate();
        };
    }
    public void SelectMode(bool remote)
    {
        if (remote == Remote)
            return;
        Remote = remote;
        AccessibleDescription = Remote ? "跨网" : "局域网";
        start = position;
        watch.Restart();
        timer.Start();
        if (Changed != null)
            Changed();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Focus();
            SelectMode(e.X >= Width / 2);
        }
    }
    protected override bool IsInputKey(Keys k)
    {
        return k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Space)
        {
            SelectMode(e.KeyCode == Keys.Space ? !Remote : e.KeyCode == Keys.Right);
            e.Handled = true;
        }
        else
            base.OnKeyDown(e);
    }
    public static void Fill(Graphics g, Color color, float x, float y, float w, float h, float r)
    {
        using (var path = new GraphicsPath()) using (var brush = new SolidBrush(color))
        {
            float d = 2 * r;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(brush, path);
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float pad = Height * 0.085f;
        Fill(g, Color.FromArgb(235, 241, 241), 0, 0, Width - 1, Height - 1, Height * .30f);
        Fill(g, Color.FromArgb(0, 106, 93), pad + position * (Width / 2f - pad), pad, Width / 2f - pad - 1,
             Height - 2 * pad - 1, Height * .23f);
        for (int i = 0; i < 2; i++)
        {
            var color = Math.Abs(position - i) < .5 ? Color.White : Color.FromArgb(47, 74, 77);
            var rect = new Rectangle(i * Width / 2, 0, Width / 2, Height - 1);
            TextRenderer.DrawText(g, i == 0 ? "局域网" : "跨网", Font, rect, color,
                                  TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                      TextFormatFlags.NoPadding);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            timer.Dispose();
        base.Dispose(disposing);
    }
}
sealed class SendButton : Button
{
    bool hover;
    public SendButton()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e)
    {
        hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }
    protected override void OnMouseLeave(EventArgs e)
    {
        hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent.BackColor);
        ModeTabs.Fill(g, Enabled ? (hover ? Color.FromArgb(0, 90, 80) : BackColor) : Color.Gray, 0, 0, Width - 1,
                      Height - 1, Height * .26f);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, ForeColor,
                              TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -6, -6), Color.White, BackColor);
    }
}
