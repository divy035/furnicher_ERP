namespace Furniture.Application.DTOs.Common;

/// <summary>One page of a longer list, plus what the UI needs to draw page buttons.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public enum SortDirection
{
    Asc,
    Desc
}

/// <summary>
/// "Search by" for invoices and receipts: everywhere (default), the document number (for a receipt also its
/// reference number), or the customer's name, code or phone.
/// </summary>
public enum DocumentSearchField { All, Number, CustomerName, CustomerCode, Phone }
