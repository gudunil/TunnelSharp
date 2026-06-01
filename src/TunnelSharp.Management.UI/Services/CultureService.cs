using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace TunnelSharp.Management.UI.Services;

public sealed class CultureService
{
    private readonly IJSRuntime _js;
    private readonly NavigationManager _nav;

    public CultureService(IJSRuntime js, NavigationManager nav)
    {
        _js = js;
        _nav = nav;
    }

    public CultureInfo CurrentCulture => CultureInfo.CurrentUICulture;

    public string CurrentLanguage => CurrentCulture.Name switch
    {
        "zh-CN" => "中文",
        "en-US" => "English",
        _ => CurrentCulture.Name
    };

    public bool IsRtl => CurrentCulture.TextInfo.IsRightToLeft;

    public async Task SetCultureAsync(string culture)
    {
        if (CultureInfo.CurrentUICulture.Name == culture)
            return;

        var cultureCookie = Microsoft.AspNetCore.Localization.CookieRequestCultureProvider
            .MakeCookieValue(new Microsoft.AspNetCore.Localization.RequestCulture(culture));
        await _js.InvokeVoidAsync("setCultureCookieAndReload", cultureCookie);
    }
}
