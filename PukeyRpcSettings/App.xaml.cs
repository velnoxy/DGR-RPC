using System;
using System.Threading;
using System.Windows;

namespace PukeyRpcSettings
{
    public partial class App : Application
    {
        private Mutex? _single;
        public static bool StartInTray { get; private set; }
        /// <summary>True when the Lua mod launched us (--mod): quit when the game closes.</summary>
        public static bool ExitWithGame { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            _single = new Mutex(true, @"Local\PukeyRpcSettings", out bool first);
            if (!first) { Shutdown(); return; } // already running (it lives in the tray)
            ExitWithGame = Array.IndexOf(e.Args, "--mod") >= 0;
            StartInTray = ExitWithGame || Array.IndexOf(e.Args, "--tray") >= 0;

            DispatcherUnhandledException += (_, ex) =>
            {
                LogError(ex.Exception);
                MessageBox.Show(ex.Exception.Message, "DGR RPC", MessageBoxButton.OK, MessageBoxImage.Warning);
                ex.Handled = true; // never crash on a UI error
            };
            base.OnStartup(e);
            try
            {
                var w = new MainWindow();
                MainWindow = w;
                if (!StartInTray) w.Show();
            }
            catch (Exception ex)
            {
                LogError(ex);
                MessageBox.Show(ex.ToString(), "DGR RPC", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        internal static void LogError(Exception ex)
        {
            try
            {
                var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PukeyRpc");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "app.log"), $"{DateTime.Now:s} {ex}\r\n");
            }
            catch { }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _single?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
