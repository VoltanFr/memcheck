using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.DataContracts;

namespace MemCheck.Application;

public interface IMemCheckTelemetryClient
{
    void TrackEvent(string eventName, params (string key, string value)[] properties);
}
public sealed class MemCheckTelemetryClient : IMemCheckTelemetryClient
{
    private readonly TelemetryClient telemetryClient;

    public MemCheckTelemetryClient(TelemetryClient telemetryClient)
    {
        this.telemetryClient = telemetryClient;
    }
    public void TrackEvent(string eventName, params (string key, string value)[] properties)
    {
        var telemetry = new EventTelemetry(eventName);
        foreach (var (key, value) in properties)
            telemetry.Properties.Add(key, value);
        telemetryClient.TrackEvent(telemetry);
    }
}
