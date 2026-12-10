using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AiLimits
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // One instance only: a second launch just brings the running window to front.
            using (var mutex = new Mutex(true, @"Local\AILimitsAgent", out bool first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AILimitsAgent.Show"))
            {
                if (!first) { show.Set(); return; }
                // Child programs (claude, netstat) must never be picked up from the folder the exe was
                // started in (e.g. Downloads): work from our own data folder, disable the cwd lookup.
                System.IO.Directory.CreateDirectory(Agent.Dir);
                Environment.CurrentDirectory = Agent.Dir;
                Environment.SetEnvironmentVariable("NoDefaultCurrentDirectoryInExePath", "1");
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new MainForm(args.Contains("--minimized"));
                var listener = new Thread(() =>
                {
                    while (true)
                    {
                        show.WaitOne();
                        try { form.BeginInvoke((Action)form.ShowWindow); } catch { return; }
                    }
                }) { IsBackground = true };
                listener.Start();
                Application.Run(form);
            }
        }
    }
}
