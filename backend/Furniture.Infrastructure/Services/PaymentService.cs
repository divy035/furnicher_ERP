using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Domain.Ledger;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Customer payments (money received).
///
/// Recording a payment saves, in ONE database transaction: the payment, one ledger CREDIT for the
/// customer, and the audit record. Receipt numbers (RCPT-000001) come from the same transaction, so
/// a failed save leaves no gap.
///
/// Safe to retry: the same <c>clientRequestId</c> returns the payment that was already recorded, and a
/// unique index makes sure even two simultaneous retries record only one.
///
/// Reversing (Admin, reason required) never deletes: it marks the payment Reversed and adds an equal
/// and opposite ledger DEBIT, exactly once.
/// </summary>
public sealed class PaymentService(
    AppDbContext db,
    DocumentNumberGenerator numbers,
    LedgerPoster ledger,
    IAuditLogger audit,
    ICurrentUser currentUser,
    TimeProvider clock) : IPaymentService
{
    private const string AuditEntity = "Payment";
    private const string ClientRequestIndex = "IX_Payments_ClientRequestId";

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<PaymentListItem>> ListAsync(PaymentListQuery query, CancellationToken cancellationToken)
    {
        var payments = db.Payments.AsNoTracking();

        payments = query.Status switch
        {
            PaymentStatusFilter.Active => payments.Where(p => p.Status == PaymentStatus.Active),
            PaymentStatusFilter.Reversed => payments.Where(p => p.Status == PaymentStatus.Reversed),
            _ => payments
        };

        if (query.CustomerId is { } customerId)
        {
            payments = payments.Where(p => p.CustomerId == customerId);
        }
        if (query.Mode is { } mode)
        {
            payments = payments.Where(p => p.Mode == mode);
        }
        if (query.From is { } from)
        {
            payments = payments.Where(p => p.PaymentDate >= from);
        }
        if (query.To is { } to)
        {
            payments = payments.Where(p => p.PaymentDate <= to);
        }

        var term = TextInput.CleanLine(query.Search);
        if (term is not null)
        {
            // Phones are stored as digits only, so "98765 43210" searches for "9876543210".
            var digits = new string(term.Where(char.IsAsciiDigit).ToArray());
            var phoneTerm = digits.Length >= 3 ? digits : null;

            // EF Core sends the term as a parameter and escapes LIKE wildcards: injection-safe.
            payments = query.SearchIn switch
            {
                DocumentSearchField.Number => payments.Where(p =>
                    p.ReceiptNumber.Contains(term) || (p.ReferenceNumber != null && p.ReferenceNumber.Contains(term))),
                DocumentSearchField.CustomerName => payments.Where(p => p.Customer.Name.Contains(term)),
                DocumentSearchField.CustomerCode => payments.Where(p => p.Customer.Code.Contains(term)),
                DocumentSearchField.Phone => payments.Where(p => phoneTerm != null && p.Customer.Phone.Contains(phoneTerm)),
                _ => payments.Where(p =>
                    p.ReceiptNumber.Contains(term) ||
                    (p.ReferenceNumber != null && p.ReferenceNumber.Contains(term)) ||
                    p.Customer.Name.Contains(term) ||
                    p.Customer.Code.Contains(term) ||
                    (phoneTerm != null && p.Customer.Phone.Contains(phoneTerm))),
            };
        }

        var totalCount = await payments.CountAsync(cancellationToken);

        var desc = query.SortDirection == SortDirection.Desc;
        // The receipt number is the last tie-breaker so paging is stable.
        payments = query.SortBy switch
        {
            PaymentSortBy.ReceiptNumber => desc ? payments.OrderByDescending(p => p.ReceiptNumber) : payments.OrderBy(p => p.ReceiptNumber),
            PaymentSortBy.Amount => desc
                ? payments.OrderByDescending(p => p.Amount).ThenByDescending(p => p.ReceiptNumber)
                : payments.OrderBy(p => p.Amount).ThenBy(p => p.ReceiptNumber),
            PaymentSortBy.Customer => desc
                ? payments.OrderByDescending(p => p.Customer.Name).ThenByDescending(p => p.ReceiptNumber)
                : payments.OrderBy(p => p.Customer.Name).ThenBy(p => p.ReceiptNumber),
            _ => desc
                ? payments.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.ReceiptNumber)
                : payments.OrderBy(p => p.PaymentDate).ThenBy(p => p.ReceiptNumber)
        };

        var page = await payments
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(p => new PaymentListItem(
                p.Id, p.ReceiptNumber, p.PaymentDate, p.CustomerId, p.Customer.Code, p.Customer.Name,
                p.Amount, p.Mode, p.ReferenceNumber, p.Status))
            .ToListAsync(cancellationToken);

        return new PagedResult<PaymentListItem>(page, query.Page, query.PageSize, totalCount);
    }

    public Task<PaymentResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        BuildResponseAsync(id, cancellationToken);

    // ---------------------------------------------------------------- record

    public async Task<CreatePaymentResult> CreateAsync(CreatePaymentRequest request, CancellationToken cancellationToken)
    {
        // A retried request returns the payment that was already recorded.
        if (request.ClientRequestId is { } key &&
            await FindRetriedAsync(key, request, cancellationToken) is { } earlier)
        {
            return new CreatePaymentResult(earlier, AlreadyExisted: true);
        }

        try
        {
            var created = await CreateCoreAsync(request, cancellationToken);
            return new CreatePaymentResult(created, AlreadyExisted: false);
        }
        catch (DbUpdateException ex) when (request.ClientRequestId is not null && ex.IsUniqueViolation(ClientRequestIndex))
        {
            // Two identical requests arrived at the same moment; the other one won. Return its payment.
            db.ChangeTracker.Clear();
            var winner = await FindRetriedAsync(request.ClientRequestId.Value, request, cancellationToken)
                ?? throw new ConflictException("This payment request was already processed.");
            return new CreatePaymentResult(winner, AlreadyExisted: true);
        }
    }

    private async Task<PaymentResponse> CreateCoreAsync(CreatePaymentRequest request, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken)
            ?? throw new RequestValidationException("customerId", "Customer not found.");
        if (!customer.IsActive)
        {
            throw new BusinessRuleException(
                $"{customer.Name} ({customer.Code}) is inactive. Activate the customer before recording a payment.");
        }

        var date = request.PaymentDate ?? BusinessDate.Today(clock);
        var mode = request.Mode!.Value;
        var reference = TextInput.CleanLine(request.ReferenceNumber);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Taking the receipt number first locks the RCPT counter until this transaction ends, so
        // payments are recorded one at a time. That makes the advance-payment check below reliable:
        // two simultaneous receipts cannot both pass it and together overpay.
        var receiptNumber = await numbers.NextAsync(DocumentType.PaymentReceipt, cancellationToken);
        await ledger.EnsureReceiptAllowedAsync(customer.Id, request.Amount, cancellationToken);

        var payment = new Payment
        {
            ReceiptNumber = receiptNumber,
            PaymentDate = date,
            CustomerId = customer.Id,
            Amount = request.Amount,
            Mode = mode,
            ReferenceNumber = reference,
            Notes = TextInput.CleanMultiline(request.Notes),
            Status = PaymentStatus.Active,
            ClientRequestId = request.ClientRequestId
        };
        db.Payments.Add(payment);

        // The customer's khata: ONE credit for the amount received.
        db.LedgerEntries.Add(new LedgerEntry
        {
            CustomerId = customer.Id,
            EntryDate = date,
            EntryType = LedgerEntryType.Payment,
            Debit = 0m,
            Credit = request.Amount,
            Description = $"Payment {receiptNumber} ({ModeText(mode)}{(reference is null ? "" : ", ref " + reference)})",
            ReferenceNumber = receiptNumber,
            PaymentId = payment.Id
        });

        audit.Add("Payment.Recorded", AuditEntity, payment.Id.ToString(),
            $"Receipt {receiptNumber} for {customer.Code} '{customer.Name}': {Rupees.Format(payment.Amount)} by {ModeText(mode)}" +
            (reference is null ? "" : $", reference {reference}") + $", dated {date:yyyy-MM-dd}.");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(payment.Id, cancellationToken);
    }

    // ---------------------------------------------------------------- reverse

    public async Task<PaymentResponse> ReverseAsync(Guid id, ReversePaymentRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var payment = await db.Payments.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new { p.Id, p.ReceiptNumber, p.PaymentDate, p.CustomerId, p.Amount, p.Status })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Payment not found.");

        if (payment.Status == PaymentStatus.Reversed)
        {
            throw new ConflictException($"Payment {payment.ReceiptNumber} is already reversed.");
        }

        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == payment.CustomerId, cancellationToken);
        if (!customer.IsActive)
        {
            throw new BusinessRuleException(
                $"{customer.Name} ({customer.Code}) is inactive. Activate the customer before reversing their payment.");
        }

        var date = request.ReversalDate ?? BusinessDate.Today(clock);
        if (date < payment.PaymentDate)
        {
            throw new RequestValidationException("reversalDate",
                $"Reversal date cannot be before the payment date ({payment.PaymentDate:dd-MM-yyyy}).");
        }
        var reason = TextInput.CleanLine(request.Reason)!;

        // Claim the reversal with ONE conditional UPDATE. If two admins click at the same moment,
        // SQL Server lets only one of them change an "Active" payment; the other gets 0 rows → 409.
        var now = clock.GetUtcNow().UtcDateTime;
        var userId = currentUser.UserId;
        var claimed = await db.Payments
            .Where(p => p.Id == id && p.Status == PaymentStatus.Active)
            .ExecuteUpdateAsync(set => set
                .SetProperty(p => p.Status, PaymentStatus.Reversed)
                .SetProperty(p => p.ReversedAtUtc, now)
                .SetProperty(p => p.ReversedByUserId, userId)
                .SetProperty(p => p.ReversalReason, reason)
                .SetProperty(p => p.UpdatedAtUtc, now)
                .SetProperty(p => p.UpdatedByUserId, userId), cancellationToken);
        if (claimed == 0)
        {
            throw new ConflictException($"Payment {payment.ReceiptNumber} is already reversed.");
        }

        // Undo the khata credit with an equal and opposite entry (the original stays untouched).
        var receipt = await db.LedgerEntries.AsNoTracking()
            .SingleAsync(e => e.PaymentId == id && e.EntryType == LedgerEntryType.Payment, cancellationToken);
        db.LedgerEntries.Add(LedgerPoster.CreateReversal(receipt, date, reason));

        audit.Add("Payment.Reversed", AuditEntity, id.ToString(),
            $"Receipt {payment.ReceiptNumber} of {customer.Code} ({Rupees.Format(payment.Amount)}) reversed on {date:yyyy-MM-dd}. Reason: {reason}.");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private static string ModeText(PaymentMode mode) => mode switch
    {
        PaymentMode.BankTransfer => "bank transfer",
        PaymentMode.Upi => "UPI",
        _ => mode.ToString().ToLowerInvariant()
    };

    /// <summary>
    /// The payment already recorded for this clientRequestId, if the retried request is the same
    /// one. A request id reused for a different customer, amount or mode is a client bug → 409.
    /// </summary>
    private async Task<PaymentResponse?> FindRetriedAsync(Guid clientRequestId, CreatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var existing = await db.Payments.AsNoTracking()
            .Where(p => p.ClientRequestId == clientRequestId)
            .Select(p => new { p.Id, p.CustomerId, p.Amount, p.Mode })
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.CustomerId != request.CustomerId || existing.Amount != request.Amount || existing.Mode != request.Mode)
        {
            throw new ConflictException(
                "This clientRequestId was already used for a different payment. Use a new one for a new payment.");
        }
        return await BuildResponseAsync(existing.Id, cancellationToken);
    }

    private async Task<PaymentResponse> BuildResponseAsync(Guid id, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.AsNoTracking()
            .Include(p => p.Customer)
            .SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException("Payment not found.");

        var userIds = new[] { payment.CreatedByUserId, payment.ReversedByUserId }
            .Where(u => u.HasValue).Select(u => u!.Value).Distinct().ToList();
        var userNames = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken);

        DateOnly? reversalDate = null;
        if (payment.Status == PaymentStatus.Reversed)
        {
            reversalDate = await db.LedgerEntries.AsNoTracking()
                .Where(e => e.PaymentId == id && e.EntryType == LedgerEntryType.PaymentReversal)
                .Select(e => (DateOnly?)e.EntryDate)
                .SingleOrDefaultAsync(cancellationToken);
        }

        // The customer's balance right now, with the same rules as the khata (LedgerMath).
        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.CustomerId == payment.CustomerId)
            .ToListAsync(cancellationToken);
        var totals = LedgerMath.Totals(entries);

        string? NameOf(Guid? userId) => userId is { } uid ? userNames.GetValueOrDefault(uid) : null;

        return new PaymentResponse(
            payment.Id, payment.ReceiptNumber, payment.PaymentDate,
            new PaymentCustomer(payment.Customer.Id, payment.Customer.Code, payment.Customer.Name, payment.Customer.Phone),
            payment.Amount, payment.Mode, payment.ReferenceNumber, payment.Notes, payment.Status,
            payment.ReversedAtUtc, NameOf(payment.ReversedByUserId), payment.ReversalReason, reversalDate,
            CustomerBalanceSummary.From(totals.TotalCharged, totals.TotalReceived),
            payment.CreatedAtUtc, NameOf(payment.CreatedByUserId));
    }
}
