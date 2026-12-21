using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using DeadlockServerPicker.Localization;
using DeadlockServerPicker.ViewModels;
using DeadlockServerPicker.Views;

namespace DeadlockServerPicker;

public partial class App : Application
{
    /// <summary>Set right before the tray "退出" command so the main window may really close.</summary>
    public static bool AllowExit { get; private set; }

    /// <summary>True when this process is the second copy and should just hand over to the first one.</summary>
    public static bool IsSecondaryInstance { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (AppStartup.ApplyOnly)
            {
                // 没有窗口时经典桌面生命周期会立刻结束，所以先挂一个永不显示的窗口把进程留住。
                desktop.MainWindow = new Window
                {
                    Width = 1,
                    Height = 1,
                    ShowInTaskbar = false,
                    SystemDecorations = SystemDecorations.None,
                    Position = new PixelPoint(-4000, -4000),
                };

                var applyOnly = new MainWindowViewModel(applyOnly: true);
                _ = Task.Run(async () =>
                {
                    var exitCode = await applyOnly.RunApplyOnlyAsync();
                    Environment.ExitCode = exitCode;
                    Dispatcher.UIThread.Post(() =>
                    {
                        desktop.Shutdown();
                        Environment.Exit(exitCode);
                    });
                });

                base.OnFrameworkInitializationCompleted();
                return;
            }

            if (!SingleInstance.TryAcquire(ShowMainWindow))
            {
                IsSecondaryInstance = true;
                if (SingleInstance.SignalExisting())
                {
                    desktop.Shutdown();
                    base.OnFrameworkInitializationCompleted();
                    return;
                }

                desktop.MainWindow = BuildAlreadyRunningWindow();
                base.OnFrameworkInitializationCompleted();
                return;
            }

            desktop.MainWindow = new MainWindow { DataContext = new MainWindowViewModel() };
            UpdateTrayText();
            L10n.Changed += UpdateTrayText;
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The tray icon and its menu live in App.axaml, so a language switch has to rewrite them by hand.</summary>
    private void UpdateTrayText()
    {
        var icons = TrayIcon.GetIcons(this);
        if (icons is null) return;
        foreach (var icon in icons)
        {
            icon.ToolTipText = L10n.T("Deadlock 服务器选取器", "Deadlock Server Picker");
            if (icon.Menu is not { } menu || menu.Items.Count == 0) continue;
            if (menu.Items[0] is NativeMenuItem show)
                show.Header = L10n.T("显示主界面", "Show window");
            if (menu.Items[^1] is NativeMenuItem exit)
                exit.Header = L10n.T("退出", "Exit");
        }
    }

    public static void RequestExit()
    {
        AllowExit = true;
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private static void ShowMainWindow()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime lifetime) return;
            if (lifetime.MainWindow is not { } window) return;
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        });
    }

    /// <summary>Instead of exiting silently, tell the user where the hidden window went.</summary>
    private static Window BuildAlreadyRunningWindow()
    {
        var hint = L10n.T(
            "这个程序已经在后台运行了，窗口被收进了系统托盘。看右下角托盘区，双击图标就能重新打开。（以前双击没反应，就是卡在这一步。）",
            "Deadlock Server Picker is already running and its window is in the system tray. Look for the icon next to the clock and double-click it to reopen.");

        var button = new Button
        {
            Content = L10n.T("知道了", "Got it"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(18, 7),
        };

        var window = new Window
        {
            Title = L10n.T("已经在运行", "Already running"),
            Width = 470,
            Height = 210,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brush.Parse("#0E1218"),
            Content = new StackPanel
            {
                Margin = new Thickness(22),
                Spacing = 18,
                Children =
                {
                    new TextBlock
                    {
                        Text = hint,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                        Foreground = Brush.Parse("#EAF1FA"),
                    },
                    button,
                },
            },
        };

        button.Click += (_, _) => window.Close();
        return window;
    }

    private void OnTrayShow(object? sender, EventArgs e) => ShowMainWindow();

    private void OnTrayExit(object? sender, EventArgs e)
    {
        AllowExit = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }
}
