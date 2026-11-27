using Synora.Configuration;
using Synora.Models;
using Synora.Services;
using Windows.ApplicationModel;

namespace Synora.Tests.Launch;

public sealed class LaunchBehaviorAndStartupTests
{
    [Fact]
    public void ShouldLaunchHiddenToTray_EnabledAndTrayInitialized_ReturnsTrue()
    {
        var settings = new LaunchBehaviorSettings(StartWithWindows: false, StartMinimizedToTray: true, AutoStartCapture: false);
        Assert.True(LaunchBehaviorPolicy.ShouldLaunchHiddenToTray(settings, isTrayInitialized: true));
    }

    [Fact]
    public void ShouldLaunchHiddenToTray_EnabledButTrayFailed_FallsBackToVisibleWindow()
    {
        var settings = new LaunchBehaviorSettings(StartWithWindows: true, StartMinimizedToTray: true, AutoStartCapture: true);
        Assert.False(LaunchBehaviorPolicy.ShouldLaunchHiddenToTray(settings, isTrayInitialized: false));
    }

    [Fact]
    public void ShouldLaunchHiddenToTray_Disabled_ReturnsFalse()
    {
        Assert.False(LaunchBehaviorPolicy.ShouldLaunchHiddenToTray(LaunchBehaviorSettings.Default, isTrayInitialized: true));
    }

    [Theory]
    [InlineData(CaptureEngineState.Stopped, true)]
    [InlineData(CaptureEngineState.PermissionRequired, true)]
    [InlineData(CaptureEngineState.Error, true)]
    [InlineData(CaptureEngineState.Starting, false)]
    [InlineData(CaptureEngineState.Running, false)]
    public void ShouldAutoStartCapture_PreventsDuplicateStartsWhenStartingOrRunning(
        CaptureEngineState currentState,
        bool expected)
    {
        var enabledSettings = new LaunchBehaviorSettings(false, false, AutoStartCapture: true);
        Assert.Equal(expected, LaunchBehaviorPolicy.ShouldAutoStartCapture(enabledSettings, currentState));

        var disabledSettings = new LaunchBehaviorSettings(false, false, AutoStartCapture: false);
        Assert.False(LaunchBehaviorPolicy.ShouldAutoStartCapture(disabledSettings, currentState));
    }

    [Fact]
    public void WindowsStartupService_MapState_MapsAllStartupTaskStatesCorrectly()
    {
        WindowsStartupSnapshot enabled = WindowsStartupService.MapState(StartupTaskState.Enabled);
        Assert.True(enabled.IsEnabled);
        Assert.True(enabled.CanToggle);
        Assert.Equal(WindowsStartupStatus.Enabled, enabled.Status);

        WindowsStartupSnapshot disabled = WindowsStartupService.MapState(StartupTaskState.Disabled);
        Assert.False(disabled.IsEnabled);
        Assert.True(disabled.CanToggle);
        Assert.Equal(WindowsStartupStatus.Disabled, disabled.Status);

        WindowsStartupSnapshot byUser = WindowsStartupService.MapState(StartupTaskState.DisabledByUser);
        Assert.False(byUser.IsEnabled);
        Assert.True(byUser.CanToggle);
        Assert.Equal(WindowsStartupStatus.DisabledByUser, byUser.Status);

        WindowsStartupSnapshot byPolicy = WindowsStartupService.MapState(StartupTaskState.DisabledByPolicy);
        Assert.False(byPolicy.IsEnabled);
        Assert.False(byPolicy.CanToggle);
        Assert.Equal(WindowsStartupStatus.DisabledByPolicy, byPolicy.Status);

        WindowsStartupSnapshot enabledByPolicy = WindowsStartupService.MapState(StartupTaskState.EnabledByPolicy);
        Assert.True(enabledByPolicy.IsEnabled);
        Assert.False(enabledByPolicy.CanToggle);
        Assert.Equal(WindowsStartupStatus.EnabledByPolicy, enabledByPolicy.Status);
    }
}
