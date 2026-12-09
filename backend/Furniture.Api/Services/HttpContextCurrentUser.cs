using Furniture.Application.Interfaces;
using Furniture.Infrastructure.Identity;

namespace Furniture.Api.Services;

/// <summary>Reads the logged-in user (from the validated JWT) and client IP from the current HTTP request.</summary>
internal sealed class HttpContextCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private HttpContext? Context => httpContextAccessor.HttpContext;

    public Guid? UserId =>
        Guid.TryParse(Context?.User.FindFirst(TokenService.ClaimNames.UserId)?.Value, out var id) ? id : null;

    public string? UserName =>
        Context?.User.Identity?.IsAuthenticated == true ? Context.User.Identity.Name : null;

    public string? IpAddress => Context?.Connection.RemoteIpAddress?.ToString();

    public bool IsAdmin => Context?.User.IsInRole(Application.Common.Roles.Admin) == true;
}
