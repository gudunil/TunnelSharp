using System.Diagnostics;
using FluentAssertions;
using TunnelSharp.Shared.Observability;

namespace TunnelSharp.Shared.Tests.Observability;

public sealed class ActivityTracerTests
{
    private static readonly ActivityListener ActivityListener = new()
    {
        ShouldListenTo = source => source.Name == "TunnelSharp",
        SampleUsingParentId = (ref ActivityCreationOptions<string> options) => ActivitySamplingResult.AllData,
        Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllData
    };

    static ActivityTracerTests()
    {
        ActivitySource.AddActivityListener(ActivityListener);
    }

    [Fact]
    public void StartActivity_WithName_ReturnsActivity()
    {
        var activity = ActivityTracer.StartActivity("test.activity");

        activity.Should().NotBeNull();
        activity?.OperationName.Should().Be("test.activity");

        activity?.Dispose();
    }

    [Fact]
    public void StartActivity_WithKind_ReturnsActivityWithCorrectKind()
    {
        var activity = ActivityTracer.StartActivity("test.activity", ActivityKind.Client);

        activity.Should().NotBeNull();
        activity?.Kind.Should().Be(ActivityKind.Client);

        activity?.Dispose();
    }

    [Fact]
    public void StartActivity_WithTags_ReturnsActivity()
    {
        var tags = new List<KeyValuePair<string, object?>>
        {
            new("key1", "value1"),
            new("key2", 42)
        };

        var activity = ActivityTracer.StartActivity("test.activity", ActivityKind.Internal, tags);

        activity.Should().NotBeNull();

        activity?.Dispose();
    }

    [Fact]
    public void TraceConnectionEstablished_ReturnsActivity()
    {
        var activity = ActivityTracer.TraceConnectionEstablished("192.168.1.1:12345");

        activity.Should().NotBeNull();
        activity?.OperationName.Should().Be("connection.established");

        activity?.Dispose();
    }

    [Fact]
    public void TraceConnectionEstablished_SetsRemoteEndpointTag()
    {
        var activity = ActivityTracer.TraceConnectionEstablished("10.0.0.1:8080");

        activity.Should().NotBeNull();
        var tagValue = activity?.GetTagItem("remote.endpoint");
        tagValue.Should().Be("10.0.0.1:8080");

        activity?.Dispose();
    }

    [Fact]
    public void TraceFrameProcessing_ReturnsActivity()
    {
        var activity = ActivityTracer.TraceFrameProcessing("Data", 42);

        activity.Should().NotBeNull();
        activity?.OperationName.Should().Be("frame.process");

        activity?.Dispose();
    }

    [Fact]
    public void TraceFrameProcessing_SetsCommandAndStreamIdTags()
    {
        var activity = ActivityTracer.TraceFrameProcessing("Connect", 7);

        activity.Should().NotBeNull();
        activity?.GetTagItem("frame.command").Should().Be("Connect");
        activity?.GetTagItem("frame.stream_id").Should().Be(7u);

        activity?.Dispose();
    }

    [Fact]
    public void TraceRelay_ReturnsActivity()
    {
        var activity = ActivityTracer.TraceRelay("web-service", 1024);

        activity.Should().NotBeNull();
        activity?.OperationName.Should().Be("relay");

        activity?.Dispose();
    }

    [Fact]
    public void TraceRelay_SetsServiceAndBytesTags()
    {
        var activity = ActivityTracer.TraceRelay("game-server", 2048);

        activity.Should().NotBeNull();
        activity?.GetTagItem("relay.service").Should().Be("game-server");
        activity?.GetTagItem("relay.bytes").Should().Be(2048);

        activity?.Dispose();
    }
}
