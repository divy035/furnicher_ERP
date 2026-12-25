using Furniture.Application.Common;
using Furniture.Application.DTOs.Settings;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// The business details (name, owner, mobile, address, GSTIN) printed at the top of quotations.
/// Stored in the single BusinessSettings row; the business switches (negative stock, advances, tax)
/// are deliberately NOT changed here.
/// </summary>
public sealed class BusinessProfileService(AppDbContext db, IAuditLogger audit) : IBusinessProfileService
{
    public async Task<BusinessProfileResponse> GetAsync(CancellationToken cancellationToken)
    {
        var s = await db.BusinessSettings.AsNoTracking().SingleAsync(cancellationToken);
        return ToResponse(s);
    }

    public async Task<BusinessProfileResponse> UpdateAsync(UpdateBusinessProfileRequest request, CancellationToken cancellationToken)
    {
        var s = await db.BusinessSettings.SingleAsync(cancellationToken);
        var before = Describe(s);

        s.BusinessName = TextInput.CleanLine(request.BusinessName)!;
        s.OwnerName = TextInput.CleanLine(request.OwnerName);
        s.Tagline = TextInput.CleanLine(request.Tagline);
        s.Phone = PhoneNumber.TryNormalize(request.Phone, out var phone) ? phone : null;
        s.Email = TextInput.CleanLine(request.Email)?.ToLowerInvariant();
        s.Address = TextInput.CleanMultiline(request.Address);
        s.GstNumber = BusinessProfileRules.NormalizeGst(request.GstNumber);

        audit.Add("Settings.BusinessProfileUpdated", "BusinessSettings", s.TenantId.ToString(),
            $"Before: {before} After: {Describe(s)}");
        await db.SaveChangesAsync(cancellationToken);

        return ToResponse(s);
    }

    private static string Describe(BusinessSettings s) =>
        $"'{s.BusinessName}', owner '{s.OwnerName}', tagline '{s.Tagline}', phone '{s.Phone}', email '{s.Email}', GSTIN '{s.GstNumber}'.";

    private static BusinessProfileResponse ToResponse(BusinessSettings s) =>
        new(s.BusinessName, s.OwnerName, s.Tagline, s.Phone, s.Email, s.Address, s.GstNumber, s.UpdatedAtUtc);
}
