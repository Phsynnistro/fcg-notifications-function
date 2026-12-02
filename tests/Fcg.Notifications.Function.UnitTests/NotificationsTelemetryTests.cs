using System.Diagnostics;
using Fcg.Notifications.Function.Infrastructure.Observability;

namespace Fcg.Notifications.Function.UnitTests;

public sealed class NotificationsTelemetryTests : IDisposable
{
    private readonly ActivityListener _listener = new()
    {
        ShouldListenTo = source => source.Name == NotificationsTelemetry.SourceName,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
    };

    public NotificationsTelemetryTests() => ActivitySource.AddActivityListener(_listener);

    public void Dispose() => _listener.Dispose();

    [Fact]
    public void ComTraceParent_SpanContinuaOTraceDoPublicador()
    {
        const string traceParent = "00-187d8e5936c48c31d49b27f66a9ce18e-4fa23bf624900713-01";

        using var activity = NotificationsTelemetry.StartProcess("fila", "UserCreatedEvent", Guid.NewGuid(), traceParent);

        Assert.NotNull(activity);
        Assert.Equal("187d8e5936c48c31d49b27f66a9ce18e", activity.TraceId.ToHexString());
        Assert.Equal("4fa23bf624900713", activity.ParentSpanId.ToHexString());
        Assert.Equal(ActivityKind.Consumer, activity.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("lixo")]
    public void SemTraceParentValido_AbreUmTraceNovo(string? traceParent)
    {
        using var activity = NotificationsTelemetry.StartProcess("fila", "UserCreatedEvent", null, traceParent);

        Assert.NotNull(activity);
        Assert.Equal(default, activity.ParentSpanId);
    }
}
