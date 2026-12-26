namespace FastClip;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, "FastClip_SingleInstance_Mutex", out var isNew);
        if (!isNew)
        {
            MessageBox.Show(
                "Fast Clip уже запущен (проверьте значок в трее).",
                "Fast Clip",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
