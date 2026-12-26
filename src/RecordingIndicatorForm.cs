using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FastClip;

public sealed class RecordingIndicatorForm : Form
{
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint LWA_ALPHA = 0x00000002;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int SWP_NOACTIVATE = 0x0010;
    private const int SWP_NOMOVE = 0x0002;
    private const int SWP_NOSIZE = 0x0001;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private readonly System.Windows.Forms.Timer _animTimer;
    private readonly Font _timerFont;
    private TimeSpan _elapsed;
    private double _phase;

    public RecordingIndicatorForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(24, 24, 27);
        _timerFont = new Font("Consolas", 9.5f, FontStyle.Bold);

        _animTimer = new System.Windows.Forms.Timer { Interval = 60 };
        _animTimer.Tick += (_, _) =>
        {
            _phase += 0.16;
            Invalidate();
        };

        UpdateLayout();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TRANSPARENT;
            return cp;
        }
    }

    private const int WS_EX_TOPMOST = 0x00000008;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Make window visible (required with WS_EX_LAYERED for click-through).
        SetLayeredWindowAttributes(Handle, 0, 235, LWA_ALPHA);
        // Hide indicator from screen capture so it doesn't appear inside the recorded clip.
        try { SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE); } catch { }
        UpdateLayout();
    }

    public void ShowIndicator()
    {
        _elapsed = TimeSpan.Zero;
        _phase = 0;
        if (!IsHandleCreated) CreateHandle();
        UpdateLayout();
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        _animTimer.Start();
        Invalidate();
    }

    public void HideIndicator()
    {
        _animTimer.Stop();
        if (IsHandleCreated)
            Hide();
    }

    public void UpdateElapsed(TimeSpan elapsed)
    {
        if (elapsed.Seconds != _elapsed.Seconds || elapsed.Minutes != _elapsed.Minutes || elapsed.Hours != _elapsed.Hours)
        {
            _elapsed = elapsed;
            Invalidate();
        }
    }

    private void UpdateLayout()
    {
        var scale = DeviceDpi / 96f;
        var w = (int)Math.Round(76 * scale);
        var h = (int)Math.Round(28 * scale);
        Size = new Size(w, h);

        using var path = CreateRoundedRect(new Rectangle(0, 0, w, h), h);
        Region?.Dispose();
        Region = new Region(path);

        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var marginX = (int)Math.Round(10 * scale);
        var marginY = (int)Math.Round(8 * scale);
        Location = new Point(wa.Right - w - marginX, wa.Bottom - h - marginY);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var scale = DeviceDpi / 96f;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);

        // Subtle dark border matching the pill contour.
        using (var path = CreateRoundedRect(rect, Height - 1))
        using (var borderPen = new Pen(Color.FromArgb(63, 63, 70), Math.Max(1f, scale)))
        {
            g.DrawPath(borderPen, path);
        }

        // Pulsing red recording dot.
        var pulse = 0.5 + 0.5 * Math.Sin(_phase);
        var dotR = (int)Math.Round(10 * scale);
        var dotX = (int)Math.Round(10 * scale);
        var dotY = (Height - dotR) / 2;

        var glowAlpha = (int)(40 + 75 * pulse);
        var glowPad = (int)Math.Round(3 * scale);
        using (var glowBrush = new SolidBrush(Color.FromArgb(glowAlpha, 239, 68, 68)))
        {
            g.FillEllipse(glowBrush, dotX - glowPad, dotY - glowPad, dotR + glowPad * 2, dotR + glowPad * 2);
        }

        var r = (int)(195 + 44 * pulse);
        var gb = (int)(42 + 26 * pulse);
        using (var dotBrush = new SolidBrush(Color.FromArgb(r, gb, gb)))
        {
            g.FillEllipse(dotBrush, dotX, dotY, dotR, dotR);
        }

        // Compact elapsed timer text.
        var text = _elapsed.TotalHours >= 1
            ? _elapsed.ToString(@"h\:mm\:ss")
            : _elapsed.ToString(@"mm\:ss");
        var textX = dotX + dotR + (int)Math.Round(7 * scale);
        var textRect = new Rectangle(textX, 0, Width - textX - (int)Math.Round(6 * scale), Height);
        TextRenderer.DrawText(
            g,
            text,
            _timerFont,
            textRect,
            Color.FromArgb(244, 244, 245),
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int diameter)
    {
        var path = new GraphicsPath();
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Stop();
            _animTimer.Dispose();
            _timerFont.Dispose();
            Region?.Dispose();
        }
        base.Dispose(disposing);
    }
}
