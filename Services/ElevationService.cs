using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading.Tasks;
using DeadlockServerPicker.Localization;

namespace DeadlockServerPicker.Services;

/// <summary>
/// The app itself starts unelevated. When the user applies firewall rules we relaunch
/// our own exe with "runas" and let that short-lived process do the work.
/// </summary>
public static class ElevationService
{
    public const string ApplyArgument = "--apply-only";

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static ProcessStartInfo BuildStartInfo(string arguments)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) throw new InvalidOperationException(L10n.T("无法定位当前程序的路径", "Could not locate the current program's path"));

        return new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = arguments,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
        };
    }

    /// <summary>
    /// Runs the elevated helper and waits for it. The helper reports through its exit code:
    /// 0 = applied, 2 = no node list, 3 = could not apply, 4 = unexpected error.
    /// </summary>
    public static async Task<(bool Ok, int ExitCode, string Error)> RunApplyElevatedAsync(TimeSpan timeout)
    {
        try
        {
            using var process = Process.Start(BuildStartInfo(ApplyArgument));
            if (process is null) return (false, -1, L10n.T("无法启动管理员进程", "Could not start the elevated process"));

            using var cancellation = new System.Threading.CancellationTokenSource(timeout);
            try
            {
                await process.WaitForExitAsync(cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return (false, -1, L10n.Format("管理员进程没有在 {0} 秒内完成", "The elevated process did not finish within {0} seconds", timeout.TotalSeconds.ToString("0")));
            }

            var code = process.ExitCode;
            if (code == 0) return (true, 0, string.Empty);

            return (false, code, code switch
            {
                2 => L10n.T("管理员进程没拿到节点列表（网络问题），规则没有改动", "The elevated process could not fetch the node list (network problem); rules were not changed"),
                3 => L10n.T("管理员进程没能写入防火墙规则", "The elevated process could not write the firewall rules"),
                _ => L10n.Format("管理员进程异常退出（退出码 {0}）", "The elevated process exited unexpectedly (exit code {0})", code),
            });
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            // 1223 = the user pressed "No" on the UAC prompt
            return (false, -1, exception.NativeErrorCode == 1223 ? L10n.T("你取消了管理员授权", "You cancelled the administrator prompt") : exception.Message);
        }
        catch (Exception exception)
        {
            return (false, -1, exception.Message);
        }
    }

    /// <summary>Relaunches the whole app elevated (no wait).</summary>
    public static (bool Ok, string Error) RestartElevated()
    {
        try
        {
            var process = Process.Start(BuildStartInfo(string.Empty));
            return process is null ? (false, L10n.T("无法启动管理员进程", "Could not start the elevated process")) : (true, string.Empty);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            return (false, exception.NativeErrorCode == 1223 ? L10n.T("你取消了管理员授权", "You cancelled the administrator prompt") : exception.Message);
        }
        catch (Exception exception)
        {
            return (false, exception.Message);
        }
    }
}
