namespace Furniture.Api.Middleware;

/// <summary>
/// Adds protective response headers to every response (including errors):
///   X-Content-Type-Options: nosniff   → the browser must not guess a different content type
///   X-Frame-Options: DENY             → no other site may show this API in a frame (clickjacking)
///   Referrer-Policy: no-referrer      → URLs are never leaked to other sites
/// and, for everything under /api:
///   Content-Security-Policy           → an API response can never run scripts or load anything
///   Cache-Control: no-store           → business data is never kept in a browser or proxy cache
/// Swagger (/swagger, Development only) is not under /api, so its own scripts keep working.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";

            if (context.Request.Path.StartsWithSegments("/api"))
            {
                headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
                if (!headers.ContainsKey("Cache-Control"))
                {
                    headers.CacheControl = "no-store";
                }
            }
            return Task.CompletedTask;
        });

        return next(context);
    }
}
