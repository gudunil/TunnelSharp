using System.Collections;
using System.Reflection;
using System.Resources;
using FluentAssertions;
using TunnelSharp.Client.UI.Services;
using Xunit;

namespace TunnelSharp.Client.Tests.UI;

public class I18nResourceConsistencyTests
{
    [Theory]
    [InlineData("TunnelSharp.Client.UI.Resources.Pages.Home")]
    [InlineData("TunnelSharp.Client.UI.Resources.Pages.Login")]
    [InlineData("TunnelSharp.Client.UI.Resources.Pages.ConfigEditor")]
    [InlineData("TunnelSharp.Client.UI.Resources.Pages.ServicePage")]
    [InlineData("TunnelSharp.Client.UI.Resources.Pages.ServerListPage")]
    [InlineData("TunnelSharp.Client.UI.Resources.Pages.ServerDetailPage")]
    [InlineData("TunnelSharp.Client.UI.Resources.Components.NavMenu")]
    [InlineData("TunnelSharp.Client.UI.Resources.Components.MainLayout")]
    [InlineData("TunnelSharp.Client.UI.Resources.Components.ServerStatusIndicator")]
    [InlineData("TunnelSharp.Client.UI.Resources.Components.HealthGauge")]
    [InlineData("TunnelSharp.Client.UI.Resources.Components.LatencyChart")]
    [InlineData("TunnelSharp.Client.UI.Resources.Shared")]
    public void ResourceKeys_ShouldBeConsistent_BetweenZhCnAndEnUs(string baseName)
    {
        var assembly = typeof(CultureService).Assembly;

        var zhCnKeys = GetResourceKeys(assembly, baseName, "zh-CN");
        var enUsKeys = GetResourceKeys(assembly, baseName, "en-US");

        zhCnKeys.Should().NotBeEmpty($"zh-CN resources for {baseName} should exist");
        enUsKeys.Should().NotBeEmpty($"en-US resources for {baseName} should exist");

        var missingInEnUs = zhCnKeys.Except(enUsKeys).ToList();
        var missingInZhCn = enUsKeys.Except(zhCnKeys).ToList();

        missingInEnUs.Should().BeEmpty($"these keys exist in zh-CN but missing in en-US for {baseName}: {string.Join(", ", missingInEnUs)}");
        missingInZhCn.Should().BeEmpty($"these keys exist in en-US but missing in zh-CN for {baseName}: {string.Join(", ", missingInZhCn)}");
    }

    private static HashSet<string> GetResourceKeys(Assembly assembly, string baseName, string culture)
    {
        var assemblyDir = Path.GetDirectoryName(assembly.Location)!;
        var satellitePath = Path.Combine(assemblyDir, culture, $"{assembly.GetName().Name}.resources.dll");
        if (!File.Exists(satellitePath))
            return [];

        var satelliteAssembly = Assembly.LoadFrom(satellitePath);
        var resourceName = $"{baseName}.{culture}.resources";

        using var stream = satelliteAssembly.GetManifestResourceStream(resourceName);
        if (stream == null)
            return [];

        var keys = new HashSet<string>();
        using var reader = new ResourceReader(stream);
        foreach (DictionaryEntry entry in reader)
        {
            keys.Add((string)entry.Key);
        }
        return keys;
    }
}
