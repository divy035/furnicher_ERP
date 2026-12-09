using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;

namespace Furniture.Application.Interfaces;

/// <summary>
/// Customer (khata account) management. Balances are always calculated from ledger entries;
/// nothing here can set a balance directly.
/// </summary>
public interface ICustomerService
{
    Task<PagedResult<CustomerListItem>> ListAsync(CustomerListQuery query, CancellationToken cancellationToken);
    Task<CustomerResponse> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Creates the customer (and optional opening balance) in one database transaction.</summary>
    Task<CustomerResponse> CreateAsync(CreateCustomerRequest request, CancellationToken cancellationToken);
    Task<CustomerResponse> UpdateAsync(Guid id, UpdateCustomerRequest request, CancellationToken cancellationToken);

    /// <summary>Records the one-time opening balance for an existing customer that does not have one yet.</summary>
    Task<CustomerResponse> RecordOpeningBalanceAsync(Guid id, OpeningBalanceRequest request, CancellationToken cancellationToken);

    /// <summary>Hides the customer from the default list. Only allowed when the balance is ₹0.</summary>
    Task<CustomerResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken);
    Task<CustomerResponse> ActivateAsync(Guid id, CancellationToken cancellationToken);
}
