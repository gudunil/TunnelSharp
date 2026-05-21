using Bunit;
using FluentAssertions;
using TunnelSharp.Client.UI.Components;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Client.Tests.UI;

public class ComponentsTests : BunitContext
{
    #region ConfigValidationBadge Tests

    [Fact]
    public void ConfigValidationBadge_WhenValid_RendersSuccessBadge()
    {
        var cut = Render<ConfigValidationBadge>(parameters => parameters
            .Add(p => p.IsValid, true));

        cut.Find(".badge.bg-success").TextContent.Should().Contain("Valid");
        cut.FindAll(".badge.bg-danger").Count.Should().Be(0);
    }

    [Fact]
    public void ConfigValidationBadge_WhenInvalidWithError_RendersErrorBadgeWithMessage()
    {
        var errorMessage = "Port must be between 1 and 65535";

        var cut = Render<ConfigValidationBadge>(parameters => parameters
            .Add(p => p.IsValid, false)
            .Add(p => p.ErrorMessage, errorMessage));

        cut.Find(".badge.bg-danger").TextContent.Should().Contain("Invalid");
        cut.Find(".text-danger").TextContent.Should().Be(errorMessage);
    }

    [Fact]
    public void ConfigValidationBadge_WhenInvalidWithoutError_RendersOnlyErrorBadge()
    {
        var cut = Render<ConfigValidationBadge>(parameters => parameters
            .Add(p => p.IsValid, false)
            .Add(p => p.ErrorMessage, (string?)null));

        cut.Find(".badge.bg-danger").TextContent.Should().Contain("Invalid");
        cut.Markup.Should().NotContain("text-danger");
    }

    #endregion

    #region ServerStatusIndicator Tests

    [Theory]
    [InlineData(ServerConnectionState.Disconnected, "#6c757d", "Disconnected")]
    [InlineData(ServerConnectionState.Connecting, "#ffc107", "Connecting...")]
    [InlineData(ServerConnectionState.Connected, "#198754", "Connected")]
    [InlineData(ServerConnectionState.Reconnecting, "#0dcaf0", "Reconnecting...")]
    [InlineData(ServerConnectionState.Failed, "#dc3545", "Failed")]
    public void ServerStatusIndicator_RendersCorrectState(ServerConnectionState state, string expectedColor, string expectedText)
    {
        var cut = Render<ServerStatusIndicator>(parameters => parameters
            .Add(p => p.State, state));

        var dot = cut.Find(".status-dot");
        var textColor = dot.GetAttribute("style");
        textColor.Should().Contain(expectedColor);

        cut.Find(".status-text").TextContent.Should().Be(expectedText);
    }

    [Fact]
    public void ServerStatusIndicator_ConnectingState_HasPulseAnimation()
    {
        var cut = Render<ServerStatusIndicator>(parameters => parameters
            .Add(p => p.State, ServerConnectionState.Connecting));

        var dot = cut.Find(".status-dot");
        dot.GetAttribute("style").Should().Contain("animation");
    }

    [Fact]
    public void ServerStatusIndicator_ReconnectingState_HasPulseAnimation()
    {
        var cut = Render<ServerStatusIndicator>(parameters => parameters
            .Add(p => p.State, ServerConnectionState.Reconnecting));

        var dot = cut.Find(".status-dot");
        dot.GetAttribute("style").Should().Contain("animation");
    }

    #endregion

    #region HealthGauge Tests

    [Fact]
    public void HealthGauge_Healthy_RendersGreenBarWithFullProgress()
    {
        var cut = Render<HealthGauge>(parameters => parameters
            .Add(p => p.LatencyMs, 45.2)
            .Add(p => p.PacketLoss, 0.0)
            .Add(p => p.Status, HealthStatus.Healthy));

        var progressBar = cut.Find(".progress-bar");
        progressBar.GetAttribute("style").Should().Contain("width: 100%");
        progressBar.GetAttribute("style").Should().Contain("#198754");
        cut.Markup.Should().Contain("45.2 ms");
        cut.Markup.Should().Contain("0.0%");
    }

    [Fact]
    public void HealthGauge_Warning_RendersYellowBarWith75Progress()
    {
        var cut = Render<HealthGauge>(parameters => parameters
            .Add(p => p.Status, HealthStatus.Warning));

        var progressBar = cut.Find(".progress-bar");
        progressBar.GetAttribute("style").Should().Contain("width: 75%");
        cut.Find(".badge").TextContent.Should().Be("Warning");
    }

    [Fact]
    public void HealthGauge_Degraded_RendersOrangeBarWith50Progress()
    {
        var cut = Render<HealthGauge>(parameters => parameters
            .Add(p => p.Status, HealthStatus.Degraded));

        var progressBar = cut.Find(".progress-bar");
        progressBar.GetAttribute("style").Should().Contain("width: 50%");
        progressBar.GetAttribute("style").Should().Contain("#fd7e14");
    }

    [Fact]
    public void HealthGauge_Critical_RendersRedBarWith25Progress()
    {
        var cut = Render<HealthGauge>(parameters => parameters
            .Add(p => p.Status, HealthStatus.Critical));

        var progressBar = cut.Find(".progress-bar");
        progressBar.GetAttribute("style").Should().Contain("width: 25%");
        progressBar.GetAttribute("style").Should().Contain("#dc3545");
    }

    [Fact]
    public void HealthGauge_Unknown_RendersGrayBarWithZeroProgress()
    {
        var cut = Render<HealthGauge>(parameters => parameters
            .Add(p => p.Status, HealthStatus.Unknown));

        var progressBar = cut.Find(".progress-bar");
        progressBar.GetAttribute("style").Should().Contain("width: 0%");
    }

    [Fact]
    public void HealthGauge_DisplaysLatencyAndPacketLoss()
    {
        var cut = Render<HealthGauge>(parameters => parameters
            .Add(p => p.LatencyMs, 123.45)
            .Add(p => p.PacketLoss, 0.05)
            .Add(p => p.Status, HealthStatus.Healthy));

        cut.Markup.Should().Contain("123.5 ms");
        cut.Markup.Should().Contain("5.0%");
    }

    #endregion

    #region LatencyChart Tests

    [Fact]
    public void LatencyChart_WithHistory_RendersBarsForEachValue()
    {
        var history = new[] { 10.0, 20.0, 30.0, 40.0, 50.0 };

        var cut = Render<LatencyChart>(parameters => parameters
            .Add(p => p.LatencyHistory, history));

        cut.FindAll(".chart-bar").Count.Should().Be(5);
    }

    [Fact]
    public void LatencyChart_EmptyHistory_RendersNoBars()
    {
        var cut = Render<LatencyChart>(parameters => parameters
            .Add(p => p.LatencyHistory, Array.Empty<double>()));

        cut.FindAll(".chart-bar").Count.Should().Be(0);
    }

    [Fact]
    public void LatencyChart_RendersLatestLatency()
    {
        var history = new[] { 100.0, 150.0, 200.0 };

        var cut = Render<LatencyChart>(parameters => parameters
            .Add(p => p.LatencyHistory, history));

        cut.Markup.Should().Contain("Latest:");
    }

    #endregion

    #region ConfigDiffViewer Tests

    [Fact]
    public void ConfigDiffViewer_WithDiff_RendersAdditionsInGreen()
    {
        var diff = "+ server.port = 8080\n- server.port = 7000";

        var cut = Render<ConfigDiffViewer>(parameters => parameters
            .Add(p => p.Diff, diff));

        var lines = cut.FindAll(".diff-line");
        lines.Should().HaveCount(2);

        var firstLine = lines[0].GetAttribute("style");
        firstLine.Should().Contain("#198754");

        var secondLine = lines[1].GetAttribute("style");
        secondLine.Should().Contain("#dc3545");
    }

    [Fact]
    public void ConfigDiffViewer_WithNoDiff_RendersNoChangesMessage()
    {
        var cut = Render<ConfigDiffViewer>(parameters => parameters
            .Add(p => p.Diff, (string?)null));

        cut.Markup.Should().Contain("No changes to display");
    }

    [Fact]
    public void ConfigDiffViewer_WithEmptyDiff_RendersNoChangesMessage()
    {
        var cut = Render<ConfigDiffViewer>(parameters => parameters
            .Add(p => p.Diff, string.Empty));

        cut.Markup.Should().Contain("No changes to display");
    }

    #endregion
}
