using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Furniture.Api.Hosting;

/// <summary>
/// OPTIONAL, off by default. Only needed when a reverse proxy (IIS, nginx, a load balancer...) sits in
/// front of this server and does the HTTPS part. Then every request arrives from the proxy's address,
/// and without this the login rate limit would treat ALL users as one single IP address.
///
///   ForwardedHeaders__Enabled=true
///   ForwardedHeaders__KnownProxies__0=10.0.0.5      (the proxy's address; loopback 127.0.0.1/::1 is always trusted)
///
/// Only headers sent by a KNOWN proxy are believed; a visitor cannot fake "X-Forwarded-For" themselves.
/// Never trust all proxies (that would let anyone choose their own IP and dodge the rate limit).
///
/// The settings are read when the server starts (not while services are registered), so they always see
/// the final configuration: appsettings, environment variables and so on.
/// </summary>
internal static class ReverseProxySupport
{
    public const string SectionName = "ForwardedHeaders";

    public static bool IsEnabled(IConfiguration configuration) =>
        configuration.GetValue($"{SectionName}:Enabled", false);

    public static IServiceCollection AddReverseProxySupport(this IServiceCollection services)
    {
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                if (!IsEnabled(configuration))
                {
                    return;
                }

                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1; // believe only the proxy right in front of us
                foreach (var proxy in configuration.GetSection($"{SectionName}:KnownProxies").Get<string[]>() ?? [])
                {
                    if (!IPAddress.TryParse(proxy, out var address))
                    {
                        throw new InvalidOperationException(
                            $"{SectionName}:KnownProxies contains '{proxy}', which is not a valid IP address.");
                    }
                    options.KnownProxies.Add(address);
                }
            });
        return services;
    }
}
