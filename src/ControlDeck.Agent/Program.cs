using ControlDeck.Agent;
using ControlDeck.Windows.Inspection;

// Runs as a Windows service when installed, or as a console app for development.
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "ControlDeck.Agent");
builder.Services.AddSingleton<SystemInspector>();
builder.Services.AddSingleton<ControlDeck.Windows.Control.ProcessStopper>();
builder.Services.AddSingleton<ControlDeck.Windows.Control.MemoryCleaner>();
builder.Services.AddSingleton<AutoBoostStore>();
builder.Services.AddSingleton<KeptSettingsStore>();
builder.Services.AddSingleton(services => new ControlDeck.Core.Firmware.KeptChoices(services.GetRequiredService<KeptSettingsStore>()));
builder.Services.AddSingleton<ControlDeck.Core.Firmware.PutBackWindow>();
if (Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
{
    // Takes the place of the lifetime AddWindowsService registered.
    builder.Services.AddSingleton<IHostLifetime, AgentLifetime>();
}

builder.Services.AddSingleton<CpuMeter>();
builder.Services.AddSingleton<BatteryMeter>();
builder.Services.AddSingleton<DriveReader>();
builder.Services.AddSingleton<DeviceInfo>();
builder.Services.AddSingleton<FirmwareMonitor>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<FirmwareMonitor>());
builder.Services.AddSingleton<FrameReader>();
builder.Services.AddSingleton(_ => new ControlDeck.Core.Performance.GameSessionStore(LagRecorder.HistoryFolder));
builder.Services.AddSingleton<LagRecorder>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<LagRecorder>());
builder.Services.AddSingleton<HistoryRecorder>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<HistoryRecorder>());
builder.Services.AddHostedService<PipeServer>();

builder.Build().Run();
