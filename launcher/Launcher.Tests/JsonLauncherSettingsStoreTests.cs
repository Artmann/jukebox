using System;
using System.Collections.Generic;
using System.IO;
using Jukebox.Launcher.Logging;
using Jukebox.Launcher.Settings;
using Xunit;

namespace Jukebox.Launcher.Tests;

public class JsonLauncherSettingsStoreTests
{
    [Fact]
    public void UsesDefaultsWhenTheFileDoesNotExist()
    {
        using var directory = new TempDirectory();

        var store = new JsonLauncherSettingsStore(SettingsPath(directory), NullLauncherLog.Instance);

        Assert.Equal(
            new LauncherSettings
            {
                AutomaticUpdates = true,
                HasOpenedBrowser = false,
                Port = 1990,
                StartAtLogin = true,
            },
            store.Current);
    }

    [Fact]
    public void SavedSettingsSurviveARestart()
    {
        using var directory = new TempDirectory();

        var settings = new LauncherSettings
        {
            AutomaticUpdates = false,
            HasOpenedBrowser = true,
            Port = 2001,
            StartAtLogin = false,
        };

        new JsonLauncherSettingsStore(SettingsPath(directory), NullLauncherLog.Instance).Save(settings);

        var reloaded = new JsonLauncherSettingsStore(SettingsPath(directory), NullLauncherLog.Instance);

        Assert.Equal(settings, reloaded.Current);
        Assert.False(File.Exists(SettingsPath(directory) + ".tmp"));
    }

    [Fact]
    public void FillsInDefaultsForSettingsMissingFromTheFile()
    {
        using var directory = new TempDirectory();

        File.WriteAllText(SettingsPath(directory), "{ \"port\": 2500 }");

        var store = new JsonLauncherSettingsStore(SettingsPath(directory), NullLauncherLog.Instance);

        Assert.Equal(LauncherSettings.Default with { Port = 2500 }, store.Current);
    }

    [Fact]
    public void FallsBackToDefaultsAndLogsWhenTheFileIsCorrupt()
    {
        using var directory = new TempDirectory();

        File.WriteAllText(SettingsPath(directory), "{ not json");

        var log = new RecordingLauncherLog();
        var store = new JsonLauncherSettingsStore(SettingsPath(directory), log);

        Assert.Equal(LauncherSettings.Default, store.Current);
        Assert.Single(log.Errors);
        Assert.Contains("Using the default settings", log.Errors[0]);
    }

    [Fact]
    public void ReplacesAnUnusablePortFromTheFileWithTheDefault()
    {
        using var directory = new TempDirectory();

        File.WriteAllText(SettingsPath(directory), "{ \"port\": 80, \"startAtLogin\": false }");

        var log = new RecordingLauncherLog();
        var store = new JsonLauncherSettingsStore(SettingsPath(directory), log);

        Assert.Equal(LauncherSettings.Default with { StartAtLogin = false }, store.Current);
        Assert.Single(log.Errors);
    }

    [Fact]
    public void RejectsSavingAnUnusablePort()
    {
        using var directory = new TempDirectory();

        var store = new JsonLauncherSettingsStore(SettingsPath(directory), NullLauncherLog.Instance);

        var error = Assert.Throws<ArgumentException>(
            () => store.Save(LauncherSettings.Default with { Port = 70000 }));

        Assert.StartsWith("The port must be a number between 1024 and 65535.", error.Message);
        Assert.Equal(LauncherSettings.Default, store.Current);
    }

    [Fact]
    public void RaisesChangedWithThePreviousAndCurrentSettings()
    {
        using var directory = new TempDirectory();

        var store = new JsonLauncherSettingsStore(SettingsPath(directory), NullLauncherLog.Instance);
        var changes = new List<(LauncherSettings Previous, LauncherSettings Current)>();

        store.Changed += (_, eventArguments) => changes.Add((eventArguments.Previous, eventArguments.Current));

        var updated = LauncherSettings.Default with { Port = 3000 };

        store.Save(updated);
        store.Save(updated);

        Assert.Equal(new[] { (LauncherSettings.Default, updated) }, changes);
    }

    [Theory]
    [InlineData("1990", null)]
    [InlineData("abc", "\"abc\" isn't a port number. Enter a number between 1024 and 65535, for example 1990.")]
    [InlineData("80", "The port must be a number between 1024 and 65535. 1990 is the default.")]
    public void ValidatesPortText(string text, string? expected)
    {
        Assert.Equal(expected, LauncherSettingsValidator.ValidatePort(text));
    }

    private static string SettingsPath(TempDirectory directory) =>
        Path.Combine(directory.Path, "launcher-settings.json");
}
