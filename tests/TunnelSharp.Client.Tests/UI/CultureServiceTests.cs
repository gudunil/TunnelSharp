using System.Globalization;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using NSubstitute;
using TunnelSharp.Client.UI.Services;
using Xunit;

namespace TunnelSharp.Client.Tests.UI;

public class CultureServiceTests
{
    [Fact]
    public void CurrentLanguage_ShouldReturnZhCn_WhenCultureIsZhCn()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("zh-CN");

            var service = CreateCultureService();
            service.CurrentLanguage.Should().Be("中文");
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Fact]
    public void CurrentLanguage_ShouldReturnEnglish_WhenCultureIsEnUs()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");

            var service = CreateCultureService();
            service.CurrentLanguage.Should().Be("English");
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Fact]
    public void IsRtl_ShouldReturnFalse_ForZhCn()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("zh-CN");

            var service = CreateCultureService();
            service.IsRtl.Should().BeFalse();
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Fact]
    public void IsRtl_ShouldReturnFalse_ForEnUs()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");

            var service = CreateCultureService();
            service.IsRtl.Should().BeFalse();
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    private static CultureService CreateCultureService()
    {
        var js = Substitute.For<IJSRuntime>();
        var nav = Substitute.For<NavigationManager>();
        return new CultureService(js, nav);
    }
}
