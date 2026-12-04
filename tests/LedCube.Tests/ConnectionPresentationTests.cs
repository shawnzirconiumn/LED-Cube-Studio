using LedCube.App.Presentation;
using LedCube.App.Settings;
using LedCube.App.ViewModels;
using LedCube.Audio;
using LedCube.Hardware.Transport;

namespace LedCube.Tests;

public sealed class ConnectionPresentationTests
{
    [Fact]
    public void FriendlyNamesDoNotReplaceUnderlyingIdentifiers()
    {
        var port = new SerialPortDescriptor(
            "/dev/serial/by-id/usb-1a86_USB_Serial-if00-port0",
            "usb-1a86 USB Serial-if00-port0 (stable)",
            IsStable: true);
        var source = new AudioSourceInfo(
            "alsa_output.pci-0000_09_00.6.analog-stereo.monitor",
            "alsa_output.pci-0000_09_00.6.analog-stereo.monitor (output monitor, default)",
            IsOutputMonitor: true,
            IsSystemDefault: true);

        Assert.Equal("USB Serial (stable)", FriendlyNames.SerialPort(port));
        Assert.Equal("Analog Stereo Output", FriendlyNames.AudioSource(source));
        Assert.Contains("usb-1a86", port.Path);
        Assert.StartsWith("alsa_output", source.Id);
    }

    [Fact]
    public void SerialSelectionRestoresSavedOrChoosesOnlyUnambiguousPort()
    {
        var fallback = new SerialPortDescriptor("/dev/ttyUSB0", "/dev/ttyUSB0");
        var stable = new SerialPortDescriptor("/dev/serial/by-id/cube", "Cube (stable)", true);
        var otherStable = new SerialPortDescriptor("/dev/serial/by-id/other", "Other (stable)", true);

        Assert.Same(fallback, MainWindowViewModel.SelectPreferredSerialPort([fallback], null));
        Assert.Same(stable, MainWindowViewModel.SelectPreferredSerialPort([fallback, stable], null));
        Assert.Same(otherStable,
            MainWindowViewModel.SelectPreferredSerialPort([fallback, stable, otherStable], otherStable.Path));
        Assert.Null(MainWindowViewModel.SelectPreferredSerialPort([stable, otherStable], null));
    }

    [Fact]
    public async Task ConnectReadinessGuidesSetupAndHardwareTestsDoNotRequireAudio()
    {
        await using var main = new MainWindowViewModel(
            new MemorySettingsStore(), new PendingSerialTransport(), PlatformAudioCaptureFactory.Create());
        Assert.False(main.ToggleConnectionCommand.CanExecute(null));
        Assert.Contains("Plug in", main.ConnectionHint);

        var port = new SerialPortDescriptor("test", "Test port");
        main.SerialPorts.Add(port);
        main.SelectedSerialPort = port;
        Assert.False(main.ToggleConnectionCommand.CanExecute(null));
        Assert.Contains("audio output", main.ConnectionHint);

        main.SelectedStreamMode = main.StreamModes[1];
        Assert.False(main.UsesAudio);
        Assert.True(main.ToggleConnectionCommand.CanExecute(null));

        main.SelectedStreamMode = main.StreamModes[0];
        Assert.True(main.UsesAudio);
        Assert.False(main.ToggleConnectionCommand.CanExecute(null));
        main.SelectedAudioSource = new AudioSourceInfo("test", "Test output");
        Assert.True(main.ToggleConnectionCommand.CanExecute(null));

        main.SelectedProfile = Assert.Single(main.Profiles, p => p.Id == "mono-16x16x16");
        Assert.False(main.ToggleConnectionCommand.CanExecute(null));
        Assert.Contains("does not support USB output", main.ConnectionHint);
    }

    [Fact]
    public async Task SetupLocksDuringConnectionAndFailureLeavesAVisibleRetry()
    {
        var transport = new PendingSerialTransport();
        await using var main = new MainWindowViewModel(
            new MemorySettingsStore(), transport, PlatformAudioCaptureFactory.Create());
        main.SelectedSerialPort = new SerialPortDescriptor("test", "Test port");
        main.SelectedStreamMode = main.StreamModes[1];

        var connection = main.ToggleConnectionAsync();
        Assert.True(main.IsConnecting);
        Assert.False(main.IsConnectionConfigurationEnabled);
        Assert.False(main.ToggleConnectionCommand.CanExecute(null));

        transport.Open.TrySetException(new IOException("Test port is busy."));
        await connection;
        Assert.True(main.HasConnectionError);
        Assert.Equal("Test port is busy.", main.ConnectionErrorDetail);
        Assert.True(main.DeviceSetupExpanded);
        Assert.True(main.IsConnectionConfigurationEnabled);
        Assert.True(main.ToggleConnectionCommand.CanExecute(null));
    }

    private sealed class MemorySettingsStore : IApplicationSettingsStore
    {
        public Task<ApplicationSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ApplicationSettings());

        public Task SaveAsync(ApplicationSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class PendingSerialTransport : ISerialTransport
    {
        public TaskCompletionSource Open { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsOpen => false;
        public string? PortName => null;
        public Task OpenAsync(string portName, int baudRate, CancellationToken cancellationToken = default) =>
            Open.Task;
        public Task WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("This transport never opens.");
        public Task CloseAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
