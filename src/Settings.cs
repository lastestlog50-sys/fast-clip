using System.Text.Json;

namespace FastClip;

public sealed class AppSettings
{
    // Win32 modifier flags: ALT=0x1, CTRL=0x2, SHIFT=0x4, WIN=0x8
    public uint Modifiers { get; set; } = 0;
    public int Key { get; set; } = (int)Keys.F9;
    public int Fps { get; set; } = 30;

    private static string SettingsPath =>
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null && loaded.Key != 0)
                {
                    loaded.Fps = Math.Clamp(loaded.Fps, 10, 60);
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore malformed settings and fall back to defaults.
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Non-fatal if settings cannot be saved.
        }
    }

    public string FormatHotkey()
    {
        var parts = new List<string>();
        if ((Modifiers & 0x2) != 0) parts.Add("Ctrl");
        if ((Modifiers & 0x1) != 0) parts.Add("Alt");
        if ((Modifiers & 0x4) != 0) parts.Add("Shift");
        if ((Modifiers & 0x8) != 0) parts.Add("Win");
        parts.Add(FormatKeyName((Keys)Key));
        return string.Join(" + ", parts);
    }

    private static string FormatKeyName(Keys key)
    {
        return key switch
        {
            Keys.Oemtilde => "`",
            Keys.OemMinus => "-",
            Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[",
            Keys.OemCloseBrackets => "]",
            Keys.OemPipe => "\\",
            Keys.OemSemicolon => ";",
            Keys.OemQuotes => "'",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.OemQuestion => "/",
            Keys.D0 => "0",
            Keys.D1 => "1",
            Keys.D2 => "2",
            Keys.D3 => "3",
            Keys.D4 => "4",
            Keys.D5 => "5",
            Keys.D6 => "6",
            Keys.D7 => "7",
            Keys.D8 => "8",
            Keys.D9 => "9",
            _ => key.ToString()
        };
    }
}
