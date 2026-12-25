using Furniture.Application.Interfaces;

namespace Furniture.Infrastructure.Data;

/// <summary>
/// Holds the current request's tenant (one instance per request). Filled in by the JWT validation
/// (from the signed "tenant_id" claim), or by the login/refresh code once the user is known.
/// <see cref="AppDbContext"/> reads it in every query, so it is the single switch that decides
/// which business's data is visible.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }
    public string? TenantCode { get; private set; }

    public void Set(Guid? tenantId, string? tenantCode)
    {
        TenantId = tenantId;
        TenantCode = tenantId is null ? null : tenantCode;
    }
}
