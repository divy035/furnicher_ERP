namespace Furniture.Application.DTOs.Settings;

/// <summary>
/// The business details printed at the top of quotations (and later invoices/receipts).
/// Everyone who is logged in can read it; only an Admin can change it.
/// </summary>
public sealed record BusinessProfileResponse(
    string BusinessName,
    string? OwnerName,
    string? Tagline,
    string? Phone,
    string? Email,
    string? Address,
    string? GstNumber,
    DateTime? UpdatedAtUtc);

/// <summary>Change the business details (Admin only). Phone is stored in a standard form (e.g. 9898417939).</summary>
public sealed record UpdateBusinessProfileRequest(
    string BusinessName,
    string? OwnerName,
    string? Tagline,
    string? Phone,
    string? Email,
    string? Address,
    string? GstNumber);
