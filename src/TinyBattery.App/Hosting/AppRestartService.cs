using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace TinyBattery.App.Hosting;

public interface IAppRestartService
{
    Task RestartAsync(bool reopenSettings);
}

public sealed class AppRestartService : IAppRestartService
{
    private static readonly TimeSpan ShutdownDelay = TimeSpan.FromMilliseconds(300);

    private readonly IReadOnlyList<string> _originalArgs;
    private readonly ILogger<AppRestartService> _logger;
    private int _restarting;

    public AppRestartService(
        IReadOnlyList<string> originalArgs,
        ILogger<AppRestartService> logger)
    {
        _originalArgs = originalArgs;
        _logger = logger;
    }

    public async Task RestartAsync(bool reopenSettings)
    {
        if (Interlocked.Exchange(ref _restarting, 1) != 0)
        {
            return;
        }

        Process? replacement = null;
        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
            {
                throw new InvalidOperationException("无法确定当前程序路径。");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
            };
            foreach (var argument in RestartArguments.Build(
                         _originalArgs,
                         Environment.ProcessId,
                         reopenSettings))
            {
                startInfo.ArgumentList.Add(argument);
            }

            replacement = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动新的应用实例。");
            _logger.LogInformation(
                "Started replacement process {ProcessId}; restarting TinyBattery.",
                replacement.Id);
            await Task.Delay(ShutdownDelay).ConfigureAwait(true);

            var application = Application.Current
                ?? throw new InvalidOperationException("无法访问当前应用实例。");
            _ = application.Dispatcher.BeginInvoke(new Action(application.Shutdown));
        }
        catch (Exception exception) when (
            exception is Win32Exception
                or IOException
                or InvalidOperationException)
        {
            if (replacement is not null)
            {
                try
                {
                    if (!replacement.HasExited)
                    {
                        replacement.Kill();
                    }
                }
                catch (Exception)
                {
                }
            }

            Interlocked.Exchange(ref _restarting, 0);
            _logger.LogError(exception, "Could not restart TinyBattery.");
            throw;
        }
    }
}

public static class RestartArguments
{
    public const string SettingsOption = "--settings";
    public const string WaitForProcessOption = "--restart-pid";

    public static int? ExtractWaitForProcessId(IList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        int? processId = null;
        for (var index = 0; index < args.Count;)
        {
            if (!string.Equals(
                    args[index],
                    WaitForProcessOption,
                    StringComparison.OrdinalIgnoreCase))
            {
                index++;
                continue;
            }

            if (index + 1 < args.Count
                && int.TryParse(
                    args[index + 1],
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var parsed)
                && parsed > 0)
            {
                processId = parsed;
                args.RemoveAt(index + 1);
            }

            args.RemoveAt(index);
        }

        return processId;
    }

    public static IReadOnlyList<string> Build(
        IReadOnlyList<string> originalArgs,
        int waitForProcessId,
        bool openSettings)
    {
        ArgumentNullException.ThrowIfNull(originalArgs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(waitForProcessId);

        var result = new List<string>();
        for (var index = 0; index < originalArgs.Count; index++)
        {
            var argument = originalArgs[index];
            if (string.Equals(
                    argument,
                    WaitForProcessOption,
                    StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < originalArgs.Count
                    && int.TryParse(
                        originalArgs[index + 1],
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out _))
                {
                    index++;
                }

                continue;
            }

            if (string.Equals(
                    argument,
                    SettingsOption,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(argument);
        }

        if (openSettings)
        {
            result.Add(SettingsOption);
        }

        result.Add(WaitForProcessOption);
        result.Add(waitForProcessId.ToString(CultureInfo.InvariantCulture));
        return result;
    }
}
