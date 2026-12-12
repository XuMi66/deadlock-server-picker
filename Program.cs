using System;
using System.Threading.Tasks;
using Avalonia;
using DeadlockServerPicker.Services;

namespace DeadlockServerPicker;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppStartup.Parse(args);

        // 第一现场证据：没有这一行，用户报“双击没反应”就完全查不到东西。
        try
        {
            Log.Init(AppPaths.DataDirectory);
            Log.Info("Main enter, pid=" + Environment.ProcessId + ", args=[" + string.Join(" ", args) + "]");
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Log.Error("Unobserved task exception", e.Exception);
                e.SetObserved();
            };
        }
        catch
        {
            // logging must never block startup
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
