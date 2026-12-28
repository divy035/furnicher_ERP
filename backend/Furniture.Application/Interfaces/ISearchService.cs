using Furniture.Application.DTOs.Search;

namespace Furniture.Application.Interfaces;

/// <summary>The header search: customers, items, invoices, receipts and quotations of the logged-in business.</summary>
public interface ISearchService
{
    Task<SearchResponse> SearchAsync(SearchQuery query, CancellationToken cancellationToken);
}
