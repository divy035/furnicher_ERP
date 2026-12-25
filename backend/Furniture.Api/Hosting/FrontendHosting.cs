using Microsoft.AspNetCore.StaticFiles;

namespace Furniture.Api.Hosting;

/// <summary>
/// Production hosting of the web app: the API server ALSO serves the built React app
/// (the files that "npm run build" puts in the "wwwroot" folder), so the website and the API
/// are ONE site on ONE address. That is what lets the HttpOnly, SameSite=Strict login cookie work
/// and is why no CORS is needed.
///
/// It only switches on when wwwroot/index.html exists (a published release has it; a plain
/// "dotnet run" during development does not — there the Vite dev server serves the web app).
///
/// How a browser URL is answered:
///   /api/...            → the API (never the web app; unknown API URLs stay 401/404 problem details)
///   /assets/app-3f2a.js → a real file; the name contains a content hash, so it is cached for a year
///   /customers, /login  → no file extension = a page of the React app → index.html (never cached),
///                         then React Router shows the right page
///   /missing.png        → has an extension but no file → 404 (not index.html)
/// All of this runs BEFORE authentication, so the login page itself can open without being logged in
/// (the data is still protected: every /api call checks the token).
/// </summary>
internal static class FrontendHosting
{
    private const string IndexFile = "index.html";

    public static bool IsAvailable(IWebHostEnvironment environment) =>
        environment.WebRootFileProvider.GetFileInfo(IndexFile).Exists;

    public static void UseFrontend(this WebApplication app)
    {
        // A page URL (no file extension, not /api) is answered with index.html.
        app.Use((context, next) =>
        {
            if (IsPageRequest(context.Request))
            {
                context.Request.Path = "/" + IndexFile;
            }
            return next();
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                headers.CacheControl = context.Context.Request.Path.StartsWithSegments("/assets")
                    ? "public, max-age=31536000, immutable" // file name changes whenever the content changes
                    : "no-cache";                           // index.html etc.: always re-check, so a new release shows up at once
            }
        });
    }

    internal static bool IsPageRequest(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var path = request.Path;
        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/swagger"))
        {
            return false;
        }

        return !Path.HasExtension(path.Value);
    }
}
