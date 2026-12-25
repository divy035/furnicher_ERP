using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Settings;

namespace Furniture.Application.Interfaces;

/// <summary>
/// Quotations (estimates). They never touch the customer khata or stock, so they can be edited.
/// The server calculates every Sq. Ft., amount and total.
/// </summary>
public interface IQuotationService
{
    Task<PagedResult<QuotationListItem>> ListAsync(QuotationListQuery query, CancellationToken cancellationToken);
    Task<QuotationResponse> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<QuotationResponse> CreateAsync(SaveQuotationRequest request, CancellationToken cancellationToken);
    Task<QuotationResponse> UpdateAsync(Guid id, SaveQuotationRequest request, CancellationToken cancellationToken);
}

/// <summary>The business details printed on documents.</summary>
public interface IBusinessProfileService
{
    Task<BusinessProfileResponse> GetAsync(CancellationToken cancellationToken);
    Task<BusinessProfileResponse> UpdateAsync(UpdateBusinessProfileRequest request, CancellationToken cancellationToken);
}
