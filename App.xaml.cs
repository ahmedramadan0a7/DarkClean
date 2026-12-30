using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace DarkClean;

public partial class App : Application
{
    public bool IsExplicitShutdownRequested { get; private set; }

    public void RequestShutdown()
    {
        IsExplicitShutdownRequested = true;
        Shutdown();
    }

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrashLog("AppDomain unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrashLog("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("WPF dispatcher exception", e.Exception);
        MessageBox.Show(
            "DarkClean caught an unexpected interface error. The details were saved to the log file:\n\n" + GetLogPath() +
            "\n\n" + e.Exception.Message,
            "DarkClean — Interface error", MessageBoxButton.OK, MessageBoxImage.Error);
        // Keep the application open so the user can return to another page or share the log.
        e.Handled = true;
    }

    private static string GetLogPath()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkClean", "logs");
        return Path.Combine(folder, "application-errors.log");
    }

    private static void WriteCrashLog(string title, Exception? exception)
    {
        try
        {
            var path = GetLogPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path,
                $"[{DateTimeOffset.Now:O}] {title}{Environment.NewLine}{exception}{Environment.NewLine}{new string('-', 72)}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch
        {
            // Logging must never become another source of application failure.
        }
    }
}
