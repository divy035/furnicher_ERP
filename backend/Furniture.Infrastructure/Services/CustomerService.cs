using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Customer (khata account) workflows.
///
/// Key rules:
/// - The customer code (C-00001) comes from <see cref="DocumentNumberGenerator"/>, inside the same
///   transaction as the insert, so it is unique even when many users save at once.
/// - There is NO balance column. Totals are always summed from LedgerEntries.
/// - An opening balance is a dated "OpeningBalance" ledger entry (debit = due, credit = advance),
///   recorded at most once per customer (also enforced by a unique index in the database).
/// - Customers are deactivated, never deleted, so their history stays intact.
/// - Every change is written to the audit log in the same transaction as the change itself.
/// </summary>
public sealed class CustomerService(
    AppDbContext db,
    DocumentNumberGenerator numbers,
    IAuditLogger audit) : ICustomerService
{
    private const string AuditEntity = "Customer";
    private const string OpeningBalanceIndex = "UX_LedgerEntries_OneOpeningBalancePerCustomer";

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<CustomerListItem>> ListAsync(CustomerListQuery query, CancellationToken cancellationToken)
    {
        var customers = db.Customers.AsNoTracking();

        customers = query.Status switch
        {
            CustomerStatusFilter.Active => customers.Where(c => c.IsActive),
            CustomerStatusFilter.Inactive => customers.Where(c => !c.IsActive),
            _ => customers
        };

        var term = TextInput.CleanLine(query.Search);
        if (term is not null)
        {
            // Phones are stored as digits only, so "98765 43210" must search for "9876543210".
            var digits = new string(term.Where(char.IsAsciiDigit).ToArray());
            var phoneTerm = digits.Length >= 3 ? digits : null;

            // EF Core sends "term" as a parameter and escapes LIKE wildcards (% _ [), so this is
            // safe from SQL injection and a search for "%" does not match everything.
            customers = query.SearchIn switch
            {
                CustomerSearchField.Name => customers.Where(c => c.Name.Contains(term)),
                CustomerSearchField.Code => customers.Where(c => c.Code.Contains(term)),
                // "Phone" with no digits in the text can match nothing.
                CustomerSearchField.Phone => customers.Where(c => phoneTerm != null && c.Phone.Contains(phoneTerm)),
                _ => customers.Where(c =>
                    c.Name.Contains(term) ||
                    c.Code.Contains(term) ||
                    (phoneTerm != null && c.Phone.Contains(phoneTerm))),
            };
        }

        var totalCount = await customers.CountAsync(cancellationToken);

        // Same totals rule as the khata (LedgerMath.Totals), done in SQL: entries that were
        // reversed, and the reversal entries, are left out (they cancel each other exactly).
        var rows = customers.Select(c => new
        {
            c.Id,
            c.Code,
            c.Name,
            c.Phone,
            c.IsActive,
            c.CreatedAtUtc,
            TotalCharged = c.LedgerEntries
                .Where(e => e.ReversesEntryId == null && !db.LedgerEntries.Any(r => r.ReversesEntryId == e.Id))
                .Sum(e => e.Debit),
            TotalReceived = c.LedgerEntries
                .Where(e => e.ReversesEntryId == null && !db.LedgerEntries.Any(r => r.ReversesEntryId == e.Id))
                .Sum(e => e.Credit)
        });

        var desc = query.SortDirection == SortDirection.Desc;
        // Code is always the final tie-breaker so paging is stable (no row appears on two pages).
        rows = query.SortBy switch
        {
            CustomerSortBy.Code => desc ? rows.OrderByDescending(r => r.Code) : rows.OrderBy(r => r.Code),
            CustomerSortBy.CreatedAt => desc
                ? rows.OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Code)
                : rows.OrderBy(r => r.CreatedAtUtc).ThenBy(r => r.Code),
            CustomerSortBy.Balance => desc
                ? rows.OrderByDescending(r => r.TotalCharged - r.TotalReceived).ThenBy(r => r.Code)
                : rows.OrderBy(r => r.TotalCharged - r.TotalReceived).ThenBy(r => r.Code),
            _ => desc
                ? rows.OrderByDescending(r => r.Name).ThenBy(r => r.Code)
                : rows.OrderBy(r => r.Name).ThenBy(r => r.Code)
        };

        var page = await rows
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var items = page.Select(r =>
        {
            var summary = CustomerBalanceSummary.From(r.TotalCharged, r.TotalReceived);
            return new CustomerListItem(r.Id, r.Code, r.Name, r.Phone, r.IsActive,
                summary.TotalCharged, summary.TotalReceived, summary.Balance, summary.Status);
        }).ToList();

        return new PagedResult<CustomerListItem>(items, query.Page, query.PageSize, totalCount);
    }

    public Task<CustomerResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        BuildResponseAsync(id, cancellationToken);

    // ---------------------------------------------------------------- commands

    public async Task<CustomerResponse> CreateAsync(CreateCustomerRequest request, CancellationToken cancellationToken)
    {
        var name = TextInput.CleanLine(request.Name)!;
        var phone = NormalizePhone(request.Phone);

        if (!request.AllowDuplicatePhone)
        {
            await EnsurePhoneNotUsedAsync(phone, excludeCustomerId: null, cancellationToken);
        }

        // Customer, opening balance and audit record are saved together: all or nothing.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var customer = new Customer
        {
            Code = await numbers.NextAsync(DocumentType.Customer, cancellationToken),
            Name = name,
            Phone = phone,
            Email = TextInput.CleanLine(request.Email),
            Address = TextInput.CleanMultiline(request.Address),
            Notes = TextInput.CleanMultiline(request.Notes),
            IsActive = true
        };
        db.Customers.Add(customer);
        audit.Add("Customer.Created", AuditEntity, customer.Id.ToString(),
            $"Customer {customer.Code} '{customer.Name}' created (phone {customer.Phone}).");

        if (request.OpeningBalance is not null)
        {
            var entry = NewOpeningBalanceEntry(customer, request.OpeningBalance);
            entry.Customer = customer;
            db.LedgerEntries.Add(entry);
            AuditOpeningBalance(customer, entry);
        }

        await SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(customer.Id, cancellationToken);
    }

    public async Task<CustomerResponse> UpdateAsync(Guid id, UpdateCustomerRequest request, CancellationToken cancellationToken)
    {
        var customer = await FindAsync(id, cancellationToken);

        // Optimistic concurrency: the client must send the rowVersion it last saw.
        var expectedVersion = Convert.FromBase64String(request.RowVersion);
        if (!customer.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            throw ChangedBySomeoneElse();
        }
        // Also protects the tiny window between this read and the save below.
        db.Entry(customer).Property(c => c.RowVersion).OriginalValue = expectedVersion;

        var name = TextInput.CleanLine(request.Name)!;
        var phone = NormalizePhone(request.Phone);
        var email = TextInput.CleanLine(request.Email);
        var address = TextInput.CleanMultiline(request.Address);
        var notes = TextInput.CleanMultiline(request.Notes);

        if (phone != customer.Phone && !request.AllowDuplicatePhone)
        {
            await EnsurePhoneNotUsedAsync(phone, customer.Id, cancellationToken);
        }

        var changes = new List<string>();
        if (name != customer.Name) changes.Add($"name '{customer.Name}' → '{name}'");
        if (phone != customer.Phone) changes.Add($"phone {customer.Phone} → {phone}");
        if (email != customer.Email) changes.Add($"email '{customer.Email}' → '{email}'");
        if (address != customer.Address) changes.Add("address");
        if (notes != customer.Notes) changes.Add("notes");

        if (changes.Count == 0)
        {
            return await BuildResponseAsync(id, cancellationToken);
        }

        customer.Name = name;
        customer.Phone = phone;
        customer.Email = email;
        customer.Address = address;
        customer.Notes = notes;
        audit.Add("Customer.Updated", AuditEntity, customer.Id.ToString(),
            $"Customer {customer.Code} updated: {string.Join("; ", changes)}.");

        await SaveAsync(cancellationToken);
        return await BuildResponseAsync(id, cancellationToken);
    }

    public async Task<CustomerResponse> RecordOpeningBalanceAsync(Guid id, OpeningBalanceRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var customer = await FindAsync(id, cancellationToken);
        if (!customer.IsActive)
        {
            throw new BusinessRuleException("This customer is inactive. Activate the customer first.");
        }

        if (await db.LedgerEntries.AnyAsync(
                e => e.CustomerId == id && e.EntryType == LedgerEntryType.OpeningBalance, cancellationToken))
        {
            throw OpeningBalanceAlreadyExists(customer);
        }

        // The opening balance is what the customer owed BEFORE any recorded transaction,
        // so it cannot be dated after their first ledger entry (keeps running balances correct).
        var firstEntryDate = await db.LedgerEntries
            .Where(e => e.CustomerId == id)
            .MinAsync(e => (DateOnly?)e.EntryDate, cancellationToken);
        if (firstEntryDate is not null && request.AsOfDate!.Value > firstEntryDate.Value)
        {
            throw new RequestValidationException("asOfDate",
                $"Opening balance date must be on or before this customer's first transaction ({firstEntryDate:dd-MM-yyyy}).");
        }

        var entry = NewOpeningBalanceEntry(customer, request);
        db.LedgerEntries.Add(entry);
        AuditOpeningBalance(customer, entry);

        await SaveAsync(cancellationToken, customer);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(id, cancellationToken);
    }

    public async Task<CustomerResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var customer = await FindAsync(id, cancellationToken);
        if (!customer.IsActive)
        {
            return await BuildResponseAsync(id, cancellationToken);
        }

        // An inactive customer is hidden from the default list, so their dues/advance would
        // be easy to forget. The balance must be settled first.
        var balance = await db.LedgerEntries
            .Where(e => e.CustomerId == id)
            .SumAsync(e => e.Debit - e.Credit, cancellationToken);
        if (balance != 0)
        {
            var kind = balance > 0 ? "still owes" : "has an advance of";
            throw new BusinessRuleException(
                $"Customer {customer.Code} {kind} {FormatRupees(Math.Abs(balance))}. " +
                "Settle the balance to ₹0 before deactivating.");
        }

        customer.IsActive = false;
        audit.Add("Customer.Deactivated", AuditEntity, customer.Id.ToString(),
            $"Customer {customer.Code} '{customer.Name}' deactivated.");
        await SaveAsync(cancellationToken);

        return await BuildResponseAsync(id, cancellationToken);
    }

    public async Task<CustomerResponse> ActivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var customer = await FindAsync(id, cancellationToken);
        if (customer.IsActive)
        {
            return await BuildResponseAsync(id, cancellationToken);
        }

        customer.IsActive = true;
        audit.Add("Customer.Activated", AuditEntity, customer.Id.ToString(),
            $"Customer {customer.Code} '{customer.Name}' activated.");
        await SaveAsync(cancellationToken);

        return await BuildResponseAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private static LedgerEntry NewOpeningBalanceEntry(Customer customer, OpeningBalanceRequest request)
    {
        var isDue = request.Type == OpeningBalanceType.Due;
        var note = TextInput.CleanLine(request.Note);
        var description = (isDue ? "Opening balance (amount due)" : "Opening balance (advance paid)")
                          + (note is null ? string.Empty : ": " + note);

        return new LedgerEntry
        {
            CustomerId = customer.Id,
            EntryDate = request.AsOfDate!.Value,
            EntryType = LedgerEntryType.OpeningBalance,
            Debit = isDue ? request.Amount : 0m,   // due → customer owes → debit
            Credit = isDue ? 0m : request.Amount,  // advance → customer paid → credit
            Description = description,
            ReferenceNumber = "OB-" + customer.Code
        };
    }

    private void AuditOpeningBalance(Customer customer, LedgerEntry entry)
    {
        var kind = entry.Debit > 0 ? "due" : "advance";
        audit.Add("Customer.OpeningBalanceRecorded", AuditEntity, customer.Id.ToString(),
            $"Opening balance for {customer.Code}: {FormatRupees(entry.Debit + entry.Credit)} {kind} " +
            $"as of {entry.EntryDate:yyyy-MM-dd} (ledger entry {entry.Id}).");
    }

    private async Task EnsurePhoneNotUsedAsync(string phone, Guid? excludeCustomerId, CancellationToken cancellationToken)
    {
        var existing = await db.Customers.AsNoTracking()
            .Where(c => c.Phone == phone && c.Id != excludeCustomerId)
            .OrderBy(c => c.Code)
            .Select(c => new { c.Code, c.Name, c.IsActive })
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            throw new ConflictException(
                $"Phone {phone} already belongs to customer {existing.Code} ({existing.Name})" +
                (existing.IsActive ? "" : ", who is inactive") +
                ". Open that customer instead, or set allowDuplicatePhone to true to save anyway.")
            {
                Code = ErrorCodes.DuplicatePhone
            };
        }
    }

    private async Task<Customer> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Customers.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
        ?? throw new NotFoundException("Customer not found.");

    /// <summary>Loads the customer with totals and opening balance in one database query.</summary>
    private async Task<CustomerResponse> BuildResponseAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Customers.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new
            {
                Customer = c,
                TotalCharged = c.LedgerEntries
                    .Where(e => e.ReversesEntryId == null && !db.LedgerEntries.Any(r => r.ReversesEntryId == e.Id))
                    .Sum(e => e.Debit),
                TotalReceived = c.LedgerEntries
                    .Where(e => e.ReversesEntryId == null && !db.LedgerEntries.Any(r => r.ReversesEntryId == e.Id))
                    .Sum(e => e.Credit),
                Opening = c.LedgerEntries
                    .Where(e => e.EntryType == LedgerEntryType.OpeningBalance)
                    .Select(e => new
                    {
                        e.Id, e.ReferenceNumber, e.Debit, e.Credit, e.EntryDate, e.Description, e.CreatedAtUtc,
                        IsReversed = db.LedgerEntries.Any(r => r.ReversesEntryId == e.Id)
                    })
                    .FirstOrDefault()
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Customer not found.");

        var c = row.Customer;
        var opening = row.Opening is null
            ? null
            : new OpeningBalanceResponse(
                row.Opening.Id,
                row.Opening.ReferenceNumber,
                row.Opening.Debit > 0 ? OpeningBalanceType.Due : OpeningBalanceType.Advance,
                row.Opening.Debit + row.Opening.Credit,
                row.Opening.EntryDate,
                row.Opening.Description,
                row.Opening.CreatedAtUtc,
                row.Opening.IsReversed);

        return new CustomerResponse(
            c.Id, c.Code, c.Name, c.Phone, c.Email, c.Address, c.Notes, c.IsActive,
            CustomerBalanceSummary.From(row.TotalCharged, row.TotalReceived),
            opening,
            c.CreatedAtUtc,
            c.UpdatedAtUtc,
            Convert.ToBase64String(c.RowVersion));
    }

    /// <summary>Saves, turning expected database conflicts into friendly 409 responses.</summary>
    private async Task SaveAsync(CancellationToken cancellationToken, Customer? customer = null)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw ChangedBySomeoneElse();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(OpeningBalanceIndex))
        {
            // Two people recorded an opening balance at the same moment; the database kept only one.
            throw customer is null
                ? new ConflictException("This customer already has an opening balance.")
                : OpeningBalanceAlreadyExists(customer);
        }
    }

    private static string NormalizePhone(string phone) =>
        PhoneNumber.TryNormalize(phone, out var normalized)
            ? normalized
            : throw new RequestValidationException("phone", PhoneNumber.FormatHint); // validator already checked

    private static ConflictException ChangedBySomeoneElse() =>
        new("This customer was changed by someone else after you opened it. Reload the customer and try again.")
        {
            Code = ErrorCodes.ChangedByAnotherUser
        };

    private static ConflictException OpeningBalanceAlreadyExists(Customer customer) =>
        new($"Customer {customer.Code} already has an opening balance. It cannot be changed or entered twice; " +
            "to correct it, an Admin adds an adjustment (POST /api/v1/customers/{id}/ledger/adjustments) or reverses it.");

    private static string FormatRupees(decimal amount) => Rupees.Format(amount);
}
