using System;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using WindowsLive.Models;

namespace WindowsLive.Services;

public enum StartupStateKind
{
    Enabled,
    Disabled,
    DisabledByUser,
    DisabledByPolicy,
    EnabledByPolicy,
    Unavailable
}

public readonly record struct StartupStatus(
    StartupStateKind Kind,
    bool IsEnabled,
    bool CanToggle,
    string? Message = null);

/// <summary>Manages Windows sign-in startup via the MSIX Windows.ApplicationModel.StartupTask API.</summary>
public static class AutoStartService
{
    public const string StartupTaskId = "WindowsLiveStartupTask";

    public static Action<string>? Log { get; set; }
    public static string? LastError { get; private set; }

    public static async Task<StartupStatus> GetStatusAsync()
    {
        if (!PackageIdentityHelper.IsPackaged)
        {
            LastError = null;
            return new StartupStatus(
                StartupStateKind.Unavailable,
                false,
                false,
                "Windows Startup Task control requires the MSIX installation.");
        }

        try
        {
            StartupTask startupTask = await StartupTask.GetAsync(StartupTaskId);
            LastError = null;
            return MapState(startupTask.State);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log?.Invoke($"AutoStartService.GetStatusAsync error: {ex.Message}");
            return new StartupStatus(
                StartupStateKind.Unavailable,
                false,
                false,
                $"Could not read Windows startup status: {ex.Message}");
        }
    }

    public static async Task<StartupStatus> SetEnabledAsync(bool enable)
    {
        if (!PackageIdentityHelper.IsPackaged)
        {
            LastError = "StartupTask requires the packaged MSIX application.";
            return new StartupStatus(StartupStateKind.Unavailable, false, false, LastError);
        }

        try
        {
            StartupTask startupTask = await StartupTask.GetAsync(StartupTaskId);
            StartupTaskState state = startupTask.State;

            if (enable)
            {
                if (state == StartupTaskState.Disabled)
                {
                    state = await startupTask.RequestEnableAsync();
                    Log?.Invoke($"AutoStartService: RequestEnableAsync -> {state}");
                }
                else
                {
                    Log?.Invoke($"AutoStartService: Enable skipped; current state is {state}");
                }
            }
            else
            {
                if (state == StartupTaskState.Enabled)
                {
                    startupTask.Disable();
                    StartupTask refreshed = await StartupTask.GetAsync(StartupTaskId);
                    state = refreshed.State;
                    Log?.Invoke($"AutoStartService: Disable -> {state}");
                }
                else
                {
                    Log?.Invoke($"AutoStartService: Disable skipped; current state is {state}");
                }
            }

            LastError = null;
            return MapState(state);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log?.Invoke($"AutoStartService.SetEnabledAsync({enable}) error: {ex.Message}");
            return new StartupStatus(
                StartupStateKind.Unavailable,
                false,
                false,
                ex.Message);
        }
    }

    private static StartupStatus MapState(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => new StartupStatus(
            StartupStateKind.Enabled,
            IsEnabled: true,
            CanToggle: true),
        StartupTaskState.Disabled => new StartupStatus(
            StartupStateKind.Disabled,
            IsEnabled: false,
            CanToggle: true),
        StartupTaskState.DisabledByUser => new StartupStatus(
            StartupStateKind.DisabledByUser,
            IsEnabled: false,
            CanToggle: true,
            Message: "Startup was disabled in Windows Settings or Task Manager. Turn it back on in Settings > Apps > Startup."),
        StartupTaskState.DisabledByPolicy => new StartupStatus(
            StartupStateKind.DisabledByPolicy,
            IsEnabled: false,
            CanToggle: false,
            Message: "Disabled by your organization's Windows startup policy."),
        StartupTaskState.EnabledByPolicy => new StartupStatus(
            StartupStateKind.EnabledByPolicy,
            IsEnabled: true,
            CanToggle: false,
            Message: "Enabled and managed by your organization's Windows startup policy."),
        _ => new StartupStatus(
            StartupStateKind.Unavailable,
            IsEnabled: false,
            CanToggle: false)
    };
}
