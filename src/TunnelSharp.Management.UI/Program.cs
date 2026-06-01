using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Localization;
using TunnelSharp.Management.UI.Components;
using TunnelSharp.Management.UI.Services;
using TunnelSharp.Shared.UI.Services;
using TunnelSharp.Shared.Config;

var builder = WebApplication.CreateBuilder(args);

// 1. 解析 --config 参数（与 CLI 的 tunnel server --config 对称）
var configIndex = Array.IndexOf(args, "--config");
if (configIndex < 0 || configIndex + 1 >= args.Length)
{
    Console.Error.WriteLine("Usage: tunnel-server-ui --config <path-to-toml>");
    return;
}

var configPath = Path.GetFullPath(args[configIndex + 1]);
if (!File.Exists(configPath))
{
    // 尝试相对于解决方案根目录解析
    var slnRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    var altPath = Path.Combine(slnRoot, args[configIndex + 1]);
    if (File.Exists(altPath))
        configPath = altPath;
    else
    {
        Console.Error.WriteLine($"Config file not found: {configPath}");
        return;
    }
}

// 2. 从 TOML 加载配置（复用 Shared 的 TomlConfigProvider，与 CLI 相同）
var tomlProvider = new TomlConfigProvider();
var serverConfig = tomlProvider.LoadServerConfig(configPath);

// 3. 配置 Kestrel 监听 Ui.BindAddr:BindPort
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(
        IPAddress.Parse(serverConfig.Server.Ui.BindAddr),
        serverConfig.Server.Ui.BindPort);
});

// 4. 注册 Blazor Server
builder.Services.AddLocalization();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();


// 5. 注册服务（全部 Singleton）
builder.Services.AddSingleton(serverConfig);
builder.Services.AddSingleton(serverConfig.Server);
builder.Services.AddSingleton(tomlProvider);
builder.Services.AddSingleton(sp => new ConfigService(tomlProvider, serverConfig, configPath));
builder.Services.AddSingleton<ActivityLogService>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<ServerHostService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ServerHostService>());
builder.Services.AddSingleton<DashboardService>();
builder.Services.AddSingleton<ClientSessionService>();
builder.Services.AddScoped<CultureService>();

// 6. 配置 Cookie 认证
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
        options.ExpireTimeSpan = TimeSpan.FromHours(24);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.IsEssential = true;
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

var app = builder.Build();

var supportedCultures = new[] { "zh-CN", "en-US" };
var localizationOptions = new RequestLocalizationOptions()
    .SetDefaultCulture("zh-CN")
    .AddSupportedCultures(supportedCultures)
    .AddSupportedUICultures(supportedCultures);
app.UseRequestLocalization(localizationOptions);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();
app.MapStaticAssets();

app.UseAuthentication();
app.UseAuthorization();

// 8. 登录/登出端点（Blazor Server 组件无法直接操作 HttpContext，通过 minimal API 处理）
app.MapPost("/api/login", async (HttpContext http, AuthService auth) =>
{
    var form = await http.Request.ReadFormAsync();
    var username = form["username"].ToString();
    var password = form["password"].ToString();

    if (!auth.ValidateCredentials(username, password))
    {
        http.Response.Redirect("/login?error=1");
        return;
    }

    var claims = new[] { new Claim(ClaimTypes.Name, username) };
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    var principal = new ClaimsPrincipal(identity);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
        new AuthenticationProperties { IsPersistent = true });

    http.Response.Redirect("/");
}).DisableAntiforgery();

app.MapGet("/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    http.Response.Redirect("/login");
});

app.MapGet("/api/set-culture", (HttpContext http, string culture, string? returnUrl) =>
{
    if (!supportedCultures.Contains(culture, StringComparer.OrdinalIgnoreCase))
        return Results.BadRequest("Unsupported culture");

    // Validate returnUrl is a safe local path to prevent open redirect attacks.
    // Reject protocol-relative URLs (//evil.com) and other non-local paths.
    if (string.IsNullOrEmpty(returnUrl)
        || !returnUrl.StartsWith('/')
        || returnUrl.StartsWith("//")
        || returnUrl.StartsWith("/\\"))
    {
        returnUrl = "/";
    }

    var cookieValue = CookieRequestCultureProvider.MakeCookieValue(
        new RequestCulture(culture, culture));
    http.Response.Cookies.Append(
        CookieRequestCultureProvider.DefaultCookieName,
        cookieValue,
        new CookieOptions { Path = "/", MaxAge = TimeSpan.FromDays(365), SameSite = SameSiteMode.Lax });
    return Results.LocalRedirect(returnUrl);
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
