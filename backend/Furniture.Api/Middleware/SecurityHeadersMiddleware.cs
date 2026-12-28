namespace Furniture.Api.Middleware;

/// <summary>
/// Adds protective response headers to every response (including errors):
///   X-Content-Type-Options: nosniff   → the browser must not guess a different content type
///   X-Frame-Options: DENY             → no other site may show this API in a frame (clickjacking)
///   Referrer-Policy: no-referrer      → URLs are never leaked to other sites
/// and, for everything under /api:
///   Content-Security-Policy           → an API response can never run scripts or load anything
///   Cache-Control: no-store           → business data is never kept in a browser or proxy cache
/// and for the web app's own pages/files (everything that is not /api and not /swagger):
///   Content-Security-Policy           → only this site's own scripts/styles may run (see PageContentSecurityPolicy)
/// Swagger (/swagger, Development only) gets neither policy, so its own scripts keep working.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    /// <summary>
    /// For the web app itself (index.html and its files, served by the API in production): only this
    /// site's own scripts, styles, images and fonts may load, and it may only talk to this site.
    /// So even if some page text were ever tricked into containing a script, the browser would not run it.
    /// "blob:" images are the business logo: the app fetches it with the access token and shows it from memory
    /// (an image can never run script, and blob: URLs can only be made by this page itself).
    /// </summary>
    internal const string PageContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; " +
        "connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";

            var path = context.Request.Path;
            if (path.StartsWithSegments("/api"))
            {
                // An endpoint may set its own (even stricter) policy, e.g. the logo file adds "sandbox".
                if (!headers.ContainsKey("Content-Security-Policy"))
                {
                    headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
                }
                if (!headers.ContainsKey("Cache-Control"))
                {
                    headers.CacheControl = "no-store";
                }
            }
            else if (!path.StartsWithSegments("/swagger"))
            {
                headers.ContentSecurityPolicy = PageContentSecurityPolicy;
            }
            return Task.CompletedTask;
        });

        return next(context);
    }
}
