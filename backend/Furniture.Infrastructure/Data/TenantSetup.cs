using Furniture.Domain.Common;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;

namespace Furniture.Infrastructure.Data;

/// <summary>
/// The rows every new tenant needs before it can be used: its settings row and its number
/// counters (C-00001, INV-000001…, each business starting at 1). Required configuration, not demo data.
/// </summary>
public static class TenantSetup
{
    public static IReadOnlyList<DocumentCounter> DefaultCounters(Guid tenantId) =>
    [
        new() { TenantId = tenantId, DocumentType = DocumentType.Customer, Prefix = "C-", NextNumber = 1, PadLength = 5 },
        new() { TenantId = tenantId, DocumentType = DocumentType.SaleInvoice, Prefix = "INV-", NextNumber = 1, PadLength = 6 },
        new() { TenantId = tenantId, DocumentType = DocumentType.PaymentReceipt, Prefix = "RCPT-", NextNumber = 1, PadLength = 6 },
        new() { TenantId = tenantId, DocumentType = DocumentType.LedgerAdjustment, Prefix = "ADJ-", NextNumber = 1, PadLength = 6 },
        new() { TenantId = tenantId, DocumentType = DocumentType.Quotation, Prefix = "QT-", NextNumber = 1, PadLength = 6 }
    ];

    /// <summary>Adds the tenant with its settings and counters to the context (the caller saves).</summary>
    public static Tenant AddTenant(AppDbContext db, string code, string name)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Code = code, Name = name, IsActive = true };
        db.Tenants.Add(tenant);
        db.BusinessSettings.Add(new BusinessSettings
        {
            TenantId = tenant.Id,
            BusinessName = name,
            CurrencyCode = Money.CurrencyCode,
            AllowNegativeStock = false,
            AllowAdvancePayments = true,
            TaxEnabled = false
        });
        db.DocumentCounters.AddRange(DefaultCounters(tenant.Id));
        return tenant;
    }
}
