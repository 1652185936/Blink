using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle(Blink.Program.DisplayName)]
[assembly: AssemblyProduct(Blink.Program.DisplayName)]
[assembly: AssemblyDescription("Windows 桌面便签与清单")]
[assembly: AssemblyVersion("0.2.10.0")]
[assembly: AssemblyFileVersion("0.2.10.0")]
[assembly: AssemblyInformationalVersion("0.2.10")]

namespace Blink
{
    internal static class Program
    {
        internal const string DisplayName = "闪记 Blink";

        internal static string DataDirectory(string localAppData)
        {
            // Keep existing notes and attachments together without copying or moving them.
            var previous = Path.Combine(localAppData, "PocketList", "Prototype");
            return Directory.Exists(previous) ? previous : Path.Combine(localAppData, "Blink", "Notes");
        }

        [STAThread]
        private static void Main(string[] args)
        {
            bool silent = Array.IndexOf(args,"--silent") >= 0;
            // Share the single-instance event with the old executable to avoid concurrent writes.
            const string name = @"Local\PocketList.Prototype.Windows";
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name, out first))
            {
                if (!first) { if (!silent) wake.Set(); return; }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                try
                {
                    var store = new LocalStore(DataDirectory(Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData)));
                    using (var panel = new Panel(store, false))
                    {
                        var listener = ThreadPool.RegisterWaitForSingleObject(wake, (state, timeout) =>
                            app.Dispatcher.BeginInvoke(new Action(panel.Summon)), null, Timeout.Infinite, false);
                        try {
                            if (silent) {
                                app.MainWindow = panel.Window;
                                new System.Windows.Interop.WindowInteropHelper(panel.Window).EnsureHandle();
                                app.Run();
                            } else app.Run(panel.Window);
                        }
                        finally { listener.Unregister(null); }
                    }
                }
                catch (Exception e)
                {
                    MessageBox.Show(e.GetBaseException().Message, DisplayName, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
    }
}
