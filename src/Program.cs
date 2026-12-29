namespace SshTunnel;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Single instance: a second start only shows the window of the first one.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SshTunnel.Show", out var first);
        if (!first) { show.Set(); return; }

        ApplicationConfiguration.Initialize();
        var tray = args.Contains("--tray"); // started at logon: stay silent
        if (!tray)
        {
            using var splash = new SplashForm();
            Application.Run(splash); // returns when it closes itself
        }
        var form = new MainForm(tray);
        ThreadPool.RegisterWaitForSingleObject(show,
            (_, _) => { if (form.IsHandleCreated) form.BeginInvoke(form.ShowWindow); }, null, -1, false);
        Application.Run(form);
    }
}
