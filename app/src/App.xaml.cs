using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace PRDemoViewer
{
    public partial class App : Application
    {
        // Held while the program is open: the installer and Windows' uninstaller ask for it to be closed.
        public static Mutex Running { get; private set; }

        // Arguments: a .bf2demo to select, and --data <folder> to keep the data somewhere else.
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            if (Uninstaller.Run(e.Args)) { Shutdown(); return; }
            Running = new Mutex(false, "PRDemoViewer");
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PRDemoViewer");
            string file = null;
            for (int i = 0; i < e.Args.Length; i++)
                if (e.Args[i] == "--data" && i + 1 < e.Args.Length) data = Path.GetFullPath(e.Args[++i]);
                else file = e.Args[i];
            Directory.CreateDirectory(data);
            var reports = new Reports(data);
            DispatcherUnhandledException += (sender, error) => { error.Handled = true; Fail(reports, error.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (sender, error) => { if (error.ExceptionObject is Exception x) reports.Note(x); };
            TaskScheduler.UnobservedTaskException += (sender, error) => reports.Note(error.Exception);
            MainWindow = new MainWindow(data, file, reports);
            MainWindow.Show();
        }

        bool failing;

        // An error nothing here handles: it is written down with a report, and the program closes.
        void Fail(Reports reports, Exception error)
        {
            if (failing) return;                    // another one while the first is on the screen
            failing = true;
            reports.Note(error);
            string report = reports.Create(Reports.Kind.Crash);
            if (report == null) MessageBox.Show(error.Message, "PR Demo Viewer");
            else if (new CrashWindow(Texts.ProgramFailed, report, PRDemoViewer.MainWindow.DiscordName).ShowDialog() == true) reports.Show(report);
            Shutdown(1);
        }
    }
}
