using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Payments;

namespace Furniture.Application.Interfaces;

/// <summary>
/// Customer payments. Recording one saves the payment and the customer's ledger credit in ONE
/// database transaction. A payment is reversed (with a reason and a reversing ledger entry), never deleted.
/// </summary>
public interface IPaymentService
{
    Task<PagedResult<PaymentListItem>> ListAsync(PaymentListQuery query, CancellationToken cancellationToken);
    Task<PaymentResponse> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<CreatePaymentResult> CreateAsync(CreatePaymentRequest request, CancellationToken cancellationToken);
    Task<PaymentResponse> ReverseAsync(Guid id, ReversePaymentRequest request, CancellationToken cancellationToken);
}
