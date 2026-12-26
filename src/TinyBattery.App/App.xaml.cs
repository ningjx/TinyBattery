using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TinyBattery.App.Hosting;
using TinyBattery.App.Views;

namespace TinyBattery.App;

public partial class App : Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (IconExport.TryRun(e.Args))
        {
            Shutdown();
            return;
        }

        var restartArgs = e.Args.ToList();
        var previousProcessId = RestartArguments.ExtractWaitForProcessId(restartArgs);
        if (previousProcessId is int processId)
        {
            WaitForPreviousInstanceExit(processId);
        }

        var hostArgs = restartArgs
            .Where(arg => !string.Equals(
                arg,
                "--background",
                StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var builder = Host.CreateApplicationBuilder(hostArgs);
        builder.Services.AddTinyBatteryApp();
        builder.Services.AddSingleton<IAppRestartService>(provider =>
            new AppRestartService(
                restartArgs,
                provider.GetRequiredService<ILogger<AppRestartService>>()));
        _host = builder.Build();
        await _host.StartAsync();

        if (restartArgs.Any(arg => string.Equals(
                arg,
                RestartArguments.SettingsOption,
                StringComparison.OrdinalIgnoreCase)))
        {
            var settings = _host.Services.GetRequiredService<SettingsWindow>();
            settings.Show();
            settings.Activate();
        }
    }

    private static void WaitForPreviousInstanceExit(int processId)
    {
        try
        {
            using var previous = Process.GetProcessById(processId);
            using var current = Process.GetCurrentProcess();
            if (!string.Equals(
                    previous.ProcessName,
                    current.ProcessName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            previous.WaitForExit((int)TimeSpan.FromSeconds(15).TotalMilliseconds);
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidOperationException
                or Win32Exception)
        {
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
            _host = null;
        }

        base.OnExit(e);
    }
}
