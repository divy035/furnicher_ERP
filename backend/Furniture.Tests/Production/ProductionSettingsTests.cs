using System.Net;
using Furniture.Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Furniture.Tests.Production;

/// <summary>
/// Phase 12: the production safety check and the small helpers behind production hosting.
/// These tests need no database and no web server.
/// </summary>
public sealed class ProductionSettingsTests
{
    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Furniture.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => v.Value))
            .Build();

    private static readonly (string, string?)[] GoodProduction =
    [
        ("ConnectionStrings:DefaultConnection", "Server=db01;Database=FurnitureBusiness;User Id=furniture_app;Password=x;Encrypt=True"),
        ("AllowedHosts", "khata.example.com"),
        ("Logging:LogLevel:Default", "Information")
    ];

    private static ProductionConfigurationValidator.Result Validate(IEnumerable<(string, string?)> settings, string environment = "Production") =>
        ProductionConfigurationValidator.Validate(Config(settings.ToArray()), new FakeEnvironment(environment));

    // ---------------------------------------------------------------- production safety check

    [Fact]
    public void Good_production_settings_pass_with_no_errors_and_no_warnings()
    {
        var result = Validate(GoodProduction);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Development_is_never_blocked_even_with_unfinished_settings()
    {
        var result = Validate([("AllowedHosts", "*"), ("Seed:DevelopmentData", "true")], "Development");

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("SET_VIA_ENVIRONMENT_VARIABLE_OR_SECRET_MANAGER")]
    public void A_missing_or_placeholder_connection_string_is_an_error(string? connectionString)
    {
        var result = Validate(GoodProduction.Where(s => s.Item1 != "ConnectionStrings:DefaultConnection")
            .Append(("ConnectionStrings:DefaultConnection", connectionString)));

        var error = Assert.Single(result.Errors);
        Assert.Contains("ConnectionStrings__DefaultConnection", error);
    }

    [Fact]
    public void Sample_data_switched_on_is_an_error_in_production()
    {
        var result = Validate(GoodProduction.Append(("Seed:DevelopmentData", "true")));

        var error = Assert.Single(result.Errors);
        Assert.Contains("Seed__DevelopmentData", error);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("khata.example.com;*")]
    [InlineData(" * ")]
    [InlineData("")]
    [InlineData(null)]
    public void Accepting_any_host_name_is_an_error_in_production(string? allowedHosts)
    {
        var result = Validate(GoodProduction.Where(s => s.Item1 != "AllowedHosts").Append(("AllowedHosts", allowedHosts)));

        var error = Assert.Single(result.Errors);
        Assert.Contains("AllowedHosts", error);
    }

    [Fact]
    public void Several_real_host_names_are_accepted()
    {
        var result = Validate(GoodProduction.Where(s => s.Item1 != "AllowedHosts")
            .Append(("AllowedHosts", "khata.example.com;www.khata.example.com")));

        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("Debug")]
    [InlineData("trace")]
    public void Very_detailed_logging_is_only_a_warning(string level)
    {
        var result = Validate(GoodProduction.Where(s => s.Item1 != "Logging:LogLevel:Default")
            .Append(("Logging:LogLevel:Default", level)));

        Assert.Empty(result.Errors);
        Assert.Contains(result.Warnings, w => w.Contains("Logging:LogLevel:Default"));
    }

    [Fact]
    public void LocalDb_in_production_is_only_a_warning()
    {
        var result = Validate(GoodProduction.Where(s => s.Item1 != "ConnectionStrings:DefaultConnection")
            .Append(("ConnectionStrings:DefaultConnection", "Server=(localdb)\\MSSQLLocalDB;Database=FurnitureBusiness;Trusted_Connection=True")));

        Assert.Empty(result.Errors);
        Assert.Contains(result.Warnings, w => w.Contains("LocalDB"));
    }

    [Fact]
    public void Every_problem_is_reported_at_once_so_the_owner_can_fix_them_in_one_go()
    {
        var result = Validate([("Seed:DevelopmentData", "true")]);

        Assert.Equal(3, result.Errors.Count); // connection string, sample data, allowed hosts
    }

    // ---------------------------------------------------------------- reverse proxy (optional)

    [Fact]
    public void Reverse_proxy_support_is_off_unless_switched_on()
    {
        Assert.False(ReverseProxySupport.IsEnabled(Config()));
        Assert.False(ReverseProxySupport.IsEnabled(Config(("ForwardedHeaders:Enabled", "false"))));
        Assert.True(ReverseProxySupport.IsEnabled(Config(("ForwardedHeaders:Enabled", "true"))));
    }

    private static ForwardedHeadersOptions ProxyOptions(IConfiguration config)
    {
        var services = new ServiceCollection();
        services.AddSingleton(config);
        services.AddReverseProxySupport();
        return services.BuildServiceProvider().GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
    }

    [Fact]
    public void A_proxy_address_that_is_not_an_ip_stops_the_server_from_starting()
    {
        var config = Config(("ForwardedHeaders:Enabled", "true"), ("ForwardedHeaders:KnownProxies:0", "not-an-ip"));

        var ex = Assert.Throws<InvalidOperationException>(() => ProxyOptions(config));

        Assert.Contains("not-an-ip", ex.Message);
    }

    [Fact]
    public void Forwarded_headers_stay_switched_off_unless_enabled()
    {
        var options = ProxyOptions(Config(("ForwardedHeaders:KnownProxies:0", "10.0.0.5")));

        Assert.Equal(ForwardedHeaders.None, options.ForwardedHeaders);
        Assert.DoesNotContain(IPAddress.Parse("10.0.0.5"), options.KnownProxies);
    }

    [Fact]
    public void When_enabled_only_the_listed_proxies_and_loopback_are_believed_and_only_one_hop()
    {
        var options = ProxyOptions(Config(("ForwardedHeaders:Enabled", "true"), ("ForwardedHeaders:KnownProxies:0", "10.0.0.5")));

        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
        Assert.Equal(1, options.ForwardLimit);
        Assert.Contains(IPAddress.Parse("10.0.0.5"), options.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, options.KnownProxies);
        Assert.Equal(2, options.KnownProxies.Count); // never "trust everyone"
    }

    // ---------------------------------------------------------------- which URLs are "pages of the web app"

    private static bool IsPage(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        return FrontendHosting.IsPageRequest(context.Request);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/customers")]
    [InlineData("/customers/3f2a/ledger")]
    [InlineData("/reports/sales")]
    public void Page_urls_without_a_file_extension_get_the_web_app(string path)
    {
        Assert.True(IsPage("GET", path));
        Assert.True(IsPage("HEAD", path));
    }

    [Theory]
    [InlineData("/api/v1/customers")]
    [InlineData("/api/v1/does-not-exist")]
    [InlineData("/api")]
    [InlineData("/API/v1/customers")]
    [InlineData("/swagger")]
    [InlineData("/assets/app-abc123.js")]
    [InlineData("/favicon.svg")]
    [InlineData("/robots.txt")]
    public void Api_swagger_and_file_urls_never_get_the_web_app(string path)
    {
        Assert.False(IsPage("GET", path));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public void Only_GET_and_HEAD_can_open_a_page(string method)
    {
        Assert.False(IsPage(method, "/customers"));
    }
}
