using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle(Blink.Program.DisplayName)]
[assembly: AssemblyProduct(Blink.Program.DisplayName)]
[assembly: AssemblyDescription("Windows 桌面便签与清单")]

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
        private static void Main()
        {
            // Share the single-instance event with the old executable to avoid concurrent writes.
            const string name = @"Local\PocketList.Prototype.Windows";
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name, out first))
            {
                if (!first) { wake.Set(); return; }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                try
                {
                    var store = new LocalStore(DataDirectory(Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData)));
                    using (var panel = new Panel(store, false))
                    {
                        var listener = ThreadPool.RegisterWaitForSingleObject(wake, (state, timeout) =>
                            app.Dispatcher.BeginInvoke(new Action(panel.Summon)), null, Timeout.Infinite, false);
                        try { app.Run(panel.Window); }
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
