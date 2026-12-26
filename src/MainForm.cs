using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FastClip;

public sealed class MainForm : Form
{
    private const int HOTKEY_ID = 0x1A2B;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly AppSettings _settings;
    private readonly Recorder _recorder;
    private readonly RecordingIndicatorForm _indicator;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayToggleItem;
    private readonly Icon _idleIcon;
    private readonly Icon _recordingIcon;
    private readonly System.Windows.Forms.Timer _durationTimer;
    private readonly Stopwatch _stopwatch = new();

    private readonly Label _statusDot;
    private readonly Label _statusLabel;
    private readonly Label _timerLabel;
    private readonly Button _hotkeyButton;
    private readonly Button _recordButton;
    private readonly Label _hintLabel;

    private bool _capturingHotkey;
    private bool _isTransitioning;
    private bool _isExiting;
    private bool _hotkeyRegistered;
    private bool _trayHintShown;
    private bool _allowShow;

    private static readonly Color BgColor = Color.FromArgb(24, 24, 27);
    private static readonly Color SurfaceColor = Color.FromArgb(39, 39, 42);
    private static readonly Color SurfaceHover = Color.FromArgb(63, 63, 70);
    private static readonly Color TextPrimary = Color.FromArgb(244, 244, 245);
    private static readonly Color TextMuted = Color.FromArgb(161, 161, 170);
    private static readonly Color AccentRed = Color.FromArgb(239, 68, 68);
    private static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);

    public MainForm()
    {
        _settings = AppSettings.Load();
        _recorder = new Recorder();
        _indicator = new RecordingIndicatorForm();

        _idleIcon = CreateTrayIcon(Color.FromArgb(113, 113, 122), Color.FromArgb(244, 244, 245));
        _recordingIcon = CreateTrayIcon(AccentRed, Color.White);

        Text = "Fast Clip";
        Icon = _idleIcon;
        BackColor = BgColor;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(340, 212);
        KeyPreview = true;

        _statusDot = new Label
        {
            Text = "●",
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = TextMuted,
            Location = new Point(18, 16),
            Size = new Size(22, 26),
            TextAlign = ContentAlignment.MiddleCenter
        };

        _statusLabel = new Label
        {
            Text = "Готово к записи",
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            Location = new Point(42, 16),
            Size = new Size(210, 26),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _timerLabel = new Label
        {
            Text = "00:00",
            Font = new Font("Consolas", 11f, FontStyle.Bold),
            ForeColor = TextMuted,
            Location = new Point(256, 17),
            Size = new Size(66, 26),
            TextAlign = ContentAlignment.MiddleRight
        };

        var hotkeyTitle = new Label
        {
            Text = "Бинд записи",
            ForeColor = TextMuted,
            Location = new Point(20, 58),
            Size = new Size(110, 32),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _hotkeyButton = CreateFlatButton(_settings.FormatHotkey(), SurfaceColor, TextPrimary);
        _hotkeyButton.Location = new Point(132, 56);
        _hotkeyButton.Size = new Size(188, 36);
        _hotkeyButton.Click += (_, _) => BeginHotkeyCapture();

        _recordButton = CreateFlatButton("Начать запись", AccentRed, Color.White);
        _recordButton.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        _recordButton.Location = new Point(20, 108);
        _recordButton.Size = new Size(300, 42);
        _recordButton.Click += async (_, _) => await ToggleRecordingAsync();

        var folderLink = new LinkLabel
        {
            Text = "Открыть папку",
            LinkColor = TextMuted,
            ActiveLinkColor = TextPrimary,
            VisitedLinkColor = TextMuted,
            Location = new Point(20, 166),
            Size = new Size(108, 22),
            TextAlign = ContentAlignment.MiddleLeft
        };
        folderLink.LinkClicked += (_, _) => OpenClipsFolder();

        _hintLabel = new Label
        {
            Text = "Видео копируется в буфер обмена",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(126, 167),
            Size = new Size(194, 22),
            TextAlign = ContentAlignment.MiddleRight
        };

        Controls.AddRange([
            _statusDot, _statusLabel, _timerLabel,
            hotkeyTitle, _hotkeyButton, _recordButton,
            folderLink, _hintLabel
        ]);

        // Tray menu & icon
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Открыть Fast Clip", null, (_, _) => RestoreFromTray());
        _trayToggleItem = new ToolStripMenuItem("Начать запись", null, async (_, _) => await ToggleRecordingAsync());
        trayMenu.Items.Add(_trayToggleItem);
        trayMenu.Items.Add("Открыть папку с клипами", null, (_, _) => OpenClipsFolder());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Выход", null, (_, _) => ExitApp());

        _trayIcon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = $"Fast Clip — {_settings.FormatHotkey()}",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        _durationTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _durationTimer.Tick += (_, _) =>
        {
            var elapsed = _stopwatch.Elapsed;
            _timerLabel.Text = elapsed.TotalHours >= 1
                ? elapsed.ToString(@"hh\:mm\:ss")
                : elapsed.ToString(@"mm\:ss");
            _indicator.UpdateElapsed(elapsed);
        };
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowShow)
        {
            if (!IsHandleCreated) CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        TryRegisterHotkey();
        if (!_allowShow)
        {
            _trayIcon.ShowBalloonTip(
                1500,
                "Fast Clip",
                $"Запущено в трее. Бинд: {_settings.FormatHotkey()}",
                ToolTipIcon.Info);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID && !_capturingHotkey)
        {
            _ = ToggleRecordingAsync();
            return;
        }
        base.WndProc(ref m);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capturingHotkey)
        {
            var keyCode = keyData & Keys.KeyCode;
            if (keyCode == Keys.Escape)
            {
                EndHotkeyCapture();
                return true;
            }

            // Wait until a non-modifier key is pressed.
            if (keyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.None)
                return true;

            uint mods = 0;
            if ((keyData & Keys.Control) != 0) mods |= MOD_CONTROL;
            if ((keyData & Keys.Alt) != 0) mods |= MOD_ALT;
            if ((keyData & Keys.Shift) != 0) mods |= MOD_SHIFT;

            _settings.Modifiers = mods;
            _settings.Key = (int)keyCode;
            _settings.Save();
            EndHotkeyCapture();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized)
            Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_isExiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _trayIcon.ShowBalloonTip(
                    2000,
                    "Fast Clip",
                    $"Свернуто в трей. Нажмите {_settings.FormatHotkey()} для записи.",
                    ToolTipIcon.Info);
            }
            return;
        }

        UnregisterCurrentHotkey();
        _durationTimer.Stop();
        _indicator.Dispose();
        _recorder.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _idleIcon.Dispose();
        _recordingIcon.Dispose();
        base.OnFormClosing(e);
    }

    private void BeginHotkeyCapture()
    {
        if (_capturingHotkey)
        {
            EndHotkeyCapture();
            return;
        }

        _capturingHotkey = true;
        UnregisterCurrentHotkey();
        _hotkeyButton.Text = "Нажмите клавишу… (Esc)";
        _hotkeyButton.BackColor = Color.FromArgb(63, 63, 70);
        _hintLabel.Text = "Любая клавиша или комбинация";
    }

    private void EndHotkeyCapture()
    {
        _capturingHotkey = false;
        _hotkeyButton.Text = _settings.FormatHotkey();
        _hotkeyButton.BackColor = SurfaceColor;
        TryRegisterHotkey();
        UpdateTrayText();
        _hintLabel.Text = _hotkeyRegistered
            ? "Видео копируется в буфер обмена"
            : "Бинд занят другой программой";
    }

    private void TryRegisterHotkey()
    {
        UnregisterCurrentHotkey();
        if (!IsHandleCreated) return;

        _hotkeyRegistered = RegisterHotKey(
            Handle,
            HOTKEY_ID,
            _settings.Modifiers | MOD_NOREPEAT,
            (uint)_settings.Key);

        if (!_hotkeyRegistered)
        {
            _statusDot.ForeColor = Color.FromArgb(245, 158, 11);
            _statusLabel.Text = "Бинд занят!";
            _hintLabel.Text = "Выберите другую клавишу";
        }
        else if (!_recorder.IsRecording)
        {
            _statusDot.ForeColor = TextMuted;
            _statusLabel.Text = "Готово к записи";
        }
    }

    private void UnregisterCurrentHotkey()
    {
        if (_hotkeyRegistered && IsHandleCreated)
        {
            UnregisterHotKey(Handle, HOTKEY_ID);
            _hotkeyRegistered = false;
        }
    }

    private async Task ToggleRecordingAsync()
    {
        if (_isTransitioning) return;
        _isTransitioning = true;
        _recordButton.Enabled = false;
        _trayToggleItem.Enabled = false;

        try
        {
            if (!_recorder.IsRecording)
            {
                var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                _recorder.Start(bounds, _settings.Fps);
                _stopwatch.Restart();
                _timerLabel.Text = "00:00";
                _timerLabel.ForeColor = AccentRed;
                _durationTimer.Start();

                SetRecordingUi(true);
                _trayIcon.ShowBalloonTip(1000, "Fast Clip", "Запись началась…", ToolTipIcon.None);
            }
            else
            {
                _durationTimer.Stop();
                _stopwatch.Stop();
                _statusLabel.Text = "Сохранение…";

                var filePath = await _recorder.StopAsync();
                var copied = CopyFileToClipboard(filePath);

                SetRecordingUi(false);

                if (copied)
                {
                    _statusDot.ForeColor = AccentGreen;
                    _statusLabel.Text = "Скопировано в буфер!";
                    _hintLabel.Text = Path.GetFileName(filePath);
                    _trayIcon.ShowBalloonTip(
                        1800,
                        "Fast Clip",
                        "Запись сохранена в буфер обмена (Ctrl+V).",
                        ToolTipIcon.Info);
                }
                else
                {
                    _statusDot.ForeColor = Color.FromArgb(245, 158, 11);
                    _statusLabel.Text = "Сохранено (ошибка буфера)";
                    _hintLabel.Text = Path.GetFileName(filePath);
                }
            }
        }
        catch (Exception ex)
        {
            _durationTimer.Stop();
            _stopwatch.Stop();
            SetRecordingUi(false);
            _statusDot.ForeColor = AccentRed;
            _statusLabel.Text = "Ошибка";
            _trayIcon.ShowBalloonTip(3000, "Fast Clip — ошибка", ex.Message, ToolTipIcon.Error);
            if (Visible)
                MessageBox.Show(this, ex.Message, "Fast Clip", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _recordButton.Enabled = true;
            _trayToggleItem.Enabled = true;
            _isTransitioning = false;
        }
    }

    private void SetRecordingUi(bool recording)
    {
        if (recording)
        {
            _statusDot.ForeColor = AccentRed;
            _statusLabel.Text = "Идёт запись…";
            _recordButton.Text = $"Остановить ({_settings.FormatHotkey()})";
            _recordButton.BackColor = SurfaceHover;
            _trayToggleItem.Text = "Остановить запись";
            _trayIcon.Icon = _recordingIcon;
            Icon = _recordingIcon;
            _indicator.ShowIndicator();
            _hintLabel.Text = "Повторное нажатие завершит запись";
        }
        else
        {
            _statusDot.ForeColor = TextMuted;
            _statusLabel.Text = "Готово к записи";
            _timerLabel.ForeColor = TextMuted;
            _recordButton.Text = "Начать запись";
            _recordButton.BackColor = AccentRed;
            _trayToggleItem.Text = "Начать запись";
            _trayIcon.Icon = _idleIcon;
            Icon = _idleIcon;
            _indicator.HideIndicator();
        }
        UpdateTrayText();
    }

    private void UpdateTrayText()
    {
        var text = _recorder.IsRecording
            ? $"Fast Clip — Запись ({_settings.FormatHotkey()})"
            : $"Fast Clip — {_settings.FormatHotkey()}";
        _trayIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    private static bool CopyFileToClipboard(string filePath)
    {
        var files = new StringCollection { filePath };
        for (var i = 0; i < 6; i++)
        {
            try
            {
                Clipboard.SetFileDropList(files);
                return true;
            }
            catch
            {
                Thread.Sleep(60);
            }
        }
        return false;
    }

    private void OpenClipsFolder()
    {
        try
        {
            Directory.CreateDirectory(_recorder.ClipsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _recorder.ClipsDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }

    private void RestoreFromTray()
    {
        _allowShow = true;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        _isExiting = true;
        Close();
    }

    private static Button CreateFlatButton(string text, Color back, Color fore)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = back,
            ForeColor = fore,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back, 0.12f);
        btn.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(back, 0.08f);
        return btn;
    }

    private static Icon CreateTrayIcon(Color bg, Color inner)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bgBrush = new SolidBrush(bg);
            g.FillEllipse(bgBrush, 2, 2, 28, 28);
            using var innerBrush = new SolidBrush(inner);
            g.FillEllipse(innerBrush, 11, 11, 10, 10);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
