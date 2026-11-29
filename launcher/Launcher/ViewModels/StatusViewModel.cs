using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Jukebox.Launcher.Network;
using Jukebox.Launcher.Server;
using Jukebox.Launcher.Settings;
using Jukebox.Launcher.Tray;
using Jukebox.Launcher.Updates;
using QRCoder;

namespace Jukebox.Launcher.ViewModels;

public sealed class StatusViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly StatusSources sources;

    private string addressMessage = string.Empty;
    private bool automaticUpdates;
    private string detail = string.Empty;
    private string headline = string.Empty;
    private string lanAddress = string.Empty;
    private Bitmap? lanQrCode;
    private bool lanQrCodeCreated;
    private string lastChecked;
    private string launcherLatest;
    private string portText;
    private string serverInstalled;
    private string serverLatest;
    private string settingsMessage = string.Empty;
    private bool startAtLogin;
    private string status;

    public StatusViewModel(string launcherInstalled)
        : this(launcherInstalled, StatusSources.None)
    {
    }

    public StatusViewModel(string launcherInstalled, StatusSources sources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launcherInstalled);
        ArgumentNullException.ThrowIfNull(sources);

        LauncherInstalled = launcherInstalled;
        this.sources = sources;

        var settings = sources.Settings?.Current ?? LauncherSettings.Default;

        automaticUpdates = settings.AutomaticUpdates;
        lastChecked = FormatLastChecked(sources.StatusBus?.LastCheckedAt, sources.Now());
        launcherLatest = FormatLauncherLatest(sources.SelfUpdater?.ReadyVersion);
        portText = settings.Port.ToString();
        serverInstalled = FormatServerInstalled(sources.ServerInstallation?.GetInstalled());
        serverLatest = FormatServerLatest(sources.StatusBus?.LatestServer);
        startAtLogin = settings.StartAtLogin;
        status = sources.StatusBus?.Status ?? string.Empty;

        RefreshAddresses();
        RefreshServerState();

        CheckForUpdatesCommand = new RelayCommand(() => _ = sources.Actions?.CheckForUpdates());
        CopyLanAddressCommand = new RelayCommand(() => CopyAddress(LanAddress));
        CopyLocalAddressCommand = new RelayCommand(() => CopyAddress(LocalAddress));
        OpenJukeboxCommand = new RelayCommand(() => sources.Actions?.OpenJukebox());
        OpenLogsCommand = new RelayCommand(() => sources.Actions?.OpenLogsFolder());
        RestartServerCommand = new RelayCommand(() => _ = sources.Actions?.RestartServer());
        RestartToUpdateCommand = new RelayCommand(() => sources.Actions?.RestartToUpdate());
        SavePortCommand = new RelayCommand(SavePort);

        if (sources.StatusBus is not null)
        {
            sources.StatusBus.LatestServerChanged += OnLatestServerChanged;
            sources.StatusBus.StatusChanged += OnStatusChanged;
        }

        if (sources.ProcessManager is not null)
        {
            sources.ProcessManager.StateChanged += OnServerStateChanged;
        }

        if (sources.SelfUpdater is not null)
        {
            sources.SelfUpdater.ReadyVersionChanged += OnReadyVersionChanged;
        }

        if (sources.Settings is not null)
        {
            sources.Settings.Changed += OnSettingsChanged;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string AddressMessage => addressMessage;

    public bool AutomaticUpdates
    {
        get => automaticUpdates;
        set
        {
            if (automaticUpdates == value)
            {
                return;
            }

            automaticUpdates = value;
            RaisePropertyChanged();
            SaveSettings(settings => settings with { AutomaticUpdates = value });
        }
    }

    public RelayCommand CheckForUpdatesCommand { get; }

    public RelayCommand CopyLanAddressCommand { get; }

    public RelayCommand CopyLocalAddressCommand { get; }

    public string Detail => detail;

    public bool HasDetail => detail.Length > 0;

    public bool HasLanAddress => lanAddress.Length > 0;

    public bool HasLauncherUpdate => launcherLatest.Length > 0;

    public string Headline => headline;

    public string LanAddress => lanAddress;

    // Created on first use, because a bitmap needs Avalonia's renderer and
    // plain unit tests of this view model run without one.
    public Bitmap? LanQrCode
    {
        get
        {
            if (!lanQrCodeCreated)
            {
                lanQrCode = CreateQrCode(lanAddress);
                lanQrCodeCreated = true;
            }

            return lanQrCode;
        }
    }

    public string LastCheckedDisplay => lastChecked;

    public string LauncherInstalled { get; }

    public string LauncherInstalledDisplay => $"Launcher {LauncherInstalled}";

    public string LauncherLatestDisplay => launcherLatest;

    public string LocalAddress => ServerAddresses.Local(Port);

    public RelayCommand OpenJukeboxCommand { get; }

    public RelayCommand OpenLogsCommand { get; }

    public string PortText
    {
        get => portText;
        set
        {
            if (portText == value)
            {
                return;
            }

            portText = value;
            RaisePropertyChanged();
            SetSettingsMessage(string.Empty);
        }
    }

    public RelayCommand RestartServerCommand { get; }

    public RelayCommand RestartToUpdateCommand { get; }

    public RelayCommand SavePortCommand { get; }

    public string ServerInstalledDisplay => serverInstalled;

    public string ServerLatestDisplay => serverLatest;

    public string SettingsMessage => settingsMessage;

    public bool StartAtLogin
    {
        get => startAtLogin;
        set
        {
            if (startAtLogin == value)
            {
                return;
            }

            startAtLogin = value;
            RaisePropertyChanged();
            SaveSettings(settings => settings with { StartAtLogin = value });
        }
    }

    public string StatusDisplay => status;

    private int Port => sources.Settings?.Current.Port ?? LauncherSettings.Default.Port;

    public void Dispose()
    {
        if (sources.StatusBus is not null)
        {
            sources.StatusBus.LatestServerChanged -= OnLatestServerChanged;
            sources.StatusBus.StatusChanged -= OnStatusChanged;
        }

        if (sources.ProcessManager is not null)
        {
            sources.ProcessManager.StateChanged -= OnServerStateChanged;
        }

        if (sources.SelfUpdater is not null)
        {
            sources.SelfUpdater.ReadyVersionChanged -= OnReadyVersionChanged;
        }

        if (sources.Settings is not null)
        {
            sources.Settings.Changed -= OnSettingsChanged;
        }

        lanQrCode?.Dispose();
    }

    private static Bitmap? CreateQrCode(string address)
    {
        if (address.Length == 0)
        {
            return null;
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(address, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);

        return new Bitmap(new MemoryStream(png));
    }

    private static string FormatLastChecked(DateTimeOffset? checkedAt, DateTimeOffset now)
    {
        if (checkedAt is null)
        {
            return "Not checked for updates yet";
        }

        var local = checkedAt.Value.ToLocalTime();
        var day = local.Date == now.ToLocalTime().Date ? "today" : $"on {local:d MMM}";

        return $"Last checked for updates {day} at {local:HH:mm}";
    }

    private static string FormatLauncherLatest(string? readyVersion)
    {
        return readyVersion is null ? string.Empty : $"update {readyVersion} ready";
    }

    private static string FormatServerInstalled(InstalledServer? installed)
    {
        return installed is null ? "Server not installed" : $"Server {installed.Version}";
    }

    private static string FormatServerLatest(LatestRelease? latest)
    {
        return latest is null ? string.Empty : $"latest {latest.Version}";
    }

    private static void RunOnUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();

            return;
        }

        Dispatcher.UIThread.Post(action);
    }

    private void CopyAddress(string address)
    {
        if (address.Length == 0 || sources.Actions is null)
        {
            return;
        }

        var message = sources.Actions.CopyText(address)
            ? $"Copied {address}."
            : "Couldn't copy the address. Select it and copy it yourself.";

        addressMessage = message;
        RaisePropertyChanged(nameof(AddressMessage));
    }

    private void OnLatestServerChanged(object? sender, LatestServerChangedEventArgs eventArguments)
    {
        var formatted = FormatServerLatest(eventArguments.Latest);

        RunOnUiThread(() =>
        {
            serverLatest = formatted;
            RaisePropertyChanged(nameof(ServerLatestDisplay));
        });
    }

    private void OnReadyVersionChanged(object? sender, EventArgs eventArguments)
    {
        var formatted = FormatLauncherLatest(sources.SelfUpdater?.ReadyVersion);

        RunOnUiThread(() =>
        {
            launcherLatest = formatted;
            RaisePropertyChanged(nameof(HasLauncherUpdate));
            RaisePropertyChanged(nameof(LauncherLatestDisplay));
        });
    }

    private void OnServerStateChanged(object? sender, ServerProcessStateChangedEventArgs eventArguments)
    {
        RunOnUiThread(() =>
        {
            RefreshServerState();

            // A new install or update finishes with a restart, which is when
            // the installed version changes.
            serverInstalled = FormatServerInstalled(sources.ServerInstallation?.GetInstalled());
            RaisePropertyChanged(nameof(ServerInstalledDisplay));
        });
    }

    private void OnSettingsChanged(object? sender, LauncherSettingsChangedEventArgs eventArguments)
    {
        var settings = eventArguments.Current;

        RunOnUiThread(() =>
        {
            if (automaticUpdates != settings.AutomaticUpdates)
            {
                automaticUpdates = settings.AutomaticUpdates;
                RaisePropertyChanged(nameof(AutomaticUpdates));
            }

            if (startAtLogin != settings.StartAtLogin)
            {
                startAtLogin = settings.StartAtLogin;
                RaisePropertyChanged(nameof(StartAtLogin));
            }

            if (eventArguments.Previous.Port != settings.Port)
            {
                RefreshAddresses();
                RefreshServerState();
            }
        });
    }

    private void OnStatusChanged(object? sender, UpdateStatusChangedEventArgs eventArguments)
    {
        var newStatus = eventArguments.Status;
        var newLastChecked = FormatLastChecked(sources.StatusBus?.LastCheckedAt, sources.Now());

        RunOnUiThread(() =>
        {
            status = newStatus;
            lastChecked = newLastChecked;
            RaisePropertyChanged(nameof(StatusDisplay));
            RaisePropertyChanged(nameof(LastCheckedDisplay));
        });
    }

    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void RefreshAddresses()
    {
        var address = sources.LanAddresses?.FindAddress();

        lanAddress = address is null ? string.Empty : ServerAddresses.Lan(address, Port);
        lanQrCode?.Dispose();
        lanQrCode = null;
        lanQrCodeCreated = false;

        RaisePropertyChanged(nameof(HasLanAddress));
        RaisePropertyChanged(nameof(LanAddress));
        RaisePropertyChanged(nameof(LanQrCode));
        RaisePropertyChanged(nameof(LocalAddress));
    }

    private void RefreshServerState()
    {
        var manager = sources.ProcessManager;

        if (manager is null)
        {
            return;
        }

        var trayStatus = TrayStatus.From(manager.State, manager.StateDetail, Port);

        headline = trayStatus.Headline;
        detail = trayStatus.Detail;

        RaisePropertyChanged(nameof(Detail));
        RaisePropertyChanged(nameof(HasDetail));
        RaisePropertyChanged(nameof(Headline));
    }

    private void SavePort()
    {
        var error = LauncherSettingsValidator.ValidatePort(portText.Trim());

        if (error is not null)
        {
            SetSettingsMessage(error);

            return;
        }

        var port = int.Parse(portText.Trim());

        if (sources.Settings is null || sources.Settings.Current.Port == port)
        {
            SetSettingsMessage($"Jukebox already uses port {port}.");

            return;
        }

        if (SaveSettings(settings => settings with { Port = port }))
        {
            SetSettingsMessage($"Saved. Jukebox is restarting on port {port}.");
        }
    }

    private bool SaveSettings(Func<LauncherSettings, LauncherSettings> change)
    {
        if (sources.Settings is null)
        {
            return false;
        }

        try
        {
            sources.Settings.Save(change(sources.Settings.Current));

            return true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            SetSettingsMessage(
                $"Couldn't save the settings: {error.Message} "
                + "Check that you can write to the Jukebox folder, then try again.");

            return false;
        }
    }

    private void SetSettingsMessage(string message)
    {
        if (settingsMessage == message)
        {
            return;
        }

        settingsMessage = message;
        RaisePropertyChanged(nameof(SettingsMessage));
    }
}
