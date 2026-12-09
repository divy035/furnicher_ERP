using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Database;

/// <summary>
/// Phase 1 acceptance checks, run against a real SQL Server (LocalDB) test database.
/// They prove the DATABASE itself rejects bad data, even if application code had a bug.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DatabaseRulesTests(ApiFactory factory)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    // ---------- helpers ----------

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    private static Customer NewCustomer(string? code = null) =>
        new() { Code = code ?? Unique("T-"), Name = "Test Customer", Phone = "9876543210" };

    private async Task<Customer> SaveCustomerAsync()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var customer = NewCustomer();
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            return customer;
        }
    }

    /// <summary>Saves the entities in a fresh DbContext and returns what happened.</summary>
    private async Task SaveAsync(params object[] entities)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            db.AddRange(entities);
            await db.SaveChangesAsync();
        }
    }

    // ---------- migration ----------

    [Fact]
    public async Task Migration_is_fully_applied_to_the_clean_test_database()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(), m => m.EndsWith("_InitialCreate"));
        }
    }

    [Fact]
    public async Task Required_settings_and_counters_exist_and_settings_is_single_row()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var settings = await db.BusinessSettings.SingleAsync();
            Assert.Equal(1, settings.Id);
            Assert.Equal("INR", settings.CurrencyCode);
            Assert.False(settings.AllowNegativeStock);
            Assert.False(settings.TaxEnabled);
            Assert.Equal(4, await db.DocumentCounters.CountAsync()); // C-, INV-, RCPT-, ADJ-
        }

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            SaveAsync(new BusinessSettings { Id = 2, BusinessName = "Second row" }));
    }

    // ---------- unique numbers ----------

    [Fact]
    public async Task Customer_code_must_be_unique()
    {
        var code = Unique("C-");
        await SaveAsync(NewCustomer(code));

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewCustomer(code)));
    }

    [Fact]
    public async Task Invoice_number_must_be_unique()
    {
        var customer = await SaveCustomerAsync();
        var invoiceNumber = Unique("INV-");
        Sale NewSale() => new() { InvoiceNumber = invoiceNumber, InvoiceDate = Today, CustomerId = customer.Id };

        await SaveAsync(NewSale());

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewSale()));
    }

    [Fact]
    public async Task Receipt_number_must_be_unique()
    {
        var customer = await SaveCustomerAsync();
        var receiptNumber = Unique("RCPT-");
        Payment NewPayment() => new()
        {
            ReceiptNumber = receiptNumber, PaymentDate = Today, CustomerId = customer.Id,
            Amount = 100m, Mode = PaymentMode.Cash
        };

        await SaveAsync(NewPayment());

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewPayment()));
    }

    [Fact]
    public async Task Same_client_request_id_cannot_create_two_payments()
    {
        var customer = await SaveCustomerAsync();
        var requestId = Guid.NewGuid();
        Payment NewPayment() => new()
        {
            ReceiptNumber = Unique("RCPT-"), PaymentDate = Today, CustomerId = customer.Id,
            Amount = 100m, Mode = PaymentMode.Upi, ClientRequestId = requestId
        };

        await SaveAsync(NewPayment());

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewPayment()));
    }

    // ---------- ledger rules ----------

    [Theory]
    [InlineData(100, 100)] // both debit and credit
    [InlineData(0, 0)]     // zero entry
    [InlineData(-5, 0)]    // negative debit
    [InlineData(0, -5)]    // negative credit
    public async Task Ledger_entry_must_be_either_a_positive_debit_or_a_positive_credit(decimal debit, decimal credit)
    {
        var customer = await SaveCustomerAsync();

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new LedgerEntry
        {
            CustomerId = customer.Id, EntryDate = Today, EntryType = LedgerEntryType.Adjustment,
            Debit = debit, Credit = credit, Description = "Invalid entry", Reason = "test"
        }));
    }

    [Fact]
    public async Task Customer_can_have_only_one_opening_balance()
    {
        var customer = await SaveCustomerAsync();
        LedgerEntry Opening() => new()
        {
            CustomerId = customer.Id, EntryDate = Today, EntryType = LedgerEntryType.OpeningBalance,
            Debit = 1000m, Description = "Opening balance"
        };

        await SaveAsync(Opening());

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Opening()));
    }

    [Fact]
    public async Task A_sale_cannot_be_charged_to_the_ledger_twice()
    {
        var customer = await SaveCustomerAsync();
        var sale = new Sale { InvoiceNumber = Unique("INV-"), InvoiceDate = Today, CustomerId = customer.Id, GrandTotal = 500m };
        await SaveAsync(sale);
        LedgerEntry Charge() => new()
        {
            CustomerId = customer.Id, EntryDate = Today, EntryType = LedgerEntryType.Sale,
            Debit = 500m, Description = "Sale", SaleId = sale.Id, ReferenceNumber = sale.InvoiceNumber
        };

        await SaveAsync(Charge());

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Charge()));
    }

    [Fact]
    public async Task Ledger_entry_requires_an_existing_customer()
    {
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new LedgerEntry
        {
            CustomerId = Guid.NewGuid(), EntryDate = Today, EntryType = LedgerEntryType.Payment,
            Credit = 50m, Description = "Orphan entry"
        }));
    }

    [Fact]
    public async Task Ledger_entries_get_increasing_entry_numbers_for_stable_ordering()
    {
        var customer = await SaveCustomerAsync();
        var first = new LedgerEntry { CustomerId = customer.Id, EntryDate = Today, EntryType = LedgerEntryType.OpeningBalance, Debit = 1000m, Description = "Opening balance" };
        var second = new LedgerEntry { CustomerId = customer.Id, EntryDate = Today, EntryType = LedgerEntryType.Adjustment, Credit = 300m, Description = "Adjustment", Reason = "test" };

        await SaveAsync(first);
        await SaveAsync(second);

        Assert.True(first.EntryNumber > 0);
        Assert.True(second.EntryNumber > first.EntryNumber);
    }

    // ---------- payments / sales / items ----------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Payment_amount_must_be_greater_than_zero(decimal amount)
    {
        var customer = await SaveCustomerAsync();

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new Payment
        {
            ReceiptNumber = Unique("RCPT-"), PaymentDate = Today, CustomerId = customer.Id,
            Amount = amount, Mode = PaymentMode.Cash
        }));
    }

    [Fact]
    public async Task Reversed_payment_must_have_a_reason()
    {
        var customer = await SaveCustomerAsync();

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new Payment
        {
            ReceiptNumber = Unique("RCPT-"), PaymentDate = Today, CustomerId = customer.Id,
            Amount = 100m, Mode = PaymentMode.Cash, Status = PaymentStatus.Reversed,
            ReversedAtUtc = DateTime.UtcNow, ReversalReason = "  "
        }));
    }

    [Fact]
    public async Task Item_code_must_be_unique_and_price_cannot_be_negative()
    {
        var code = Unique("SKU-");
        await SaveAsync(new Item { Code = code, Name = "Chair", Unit = "pcs", SellingPrice = 1500m });

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            SaveAsync(new Item { Code = code, Name = "Another chair", Unit = "pcs", SellingPrice = 1500m }));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            SaveAsync(new Item { Code = Unique("SKU-"), Name = "Bad price", Unit = "pcs", SellingPrice = -1m }));
    }

    [Fact]
    public async Task Quantities_keep_three_decimal_places()
    {
        // This low-level test writes the movement directly (not through StockPoster), so it also sets
        // CurrentStock to the same number - the test database then always keeps "stock = sum of movements".
        var item = new Item { Code = Unique("SKU-"), Name = "Laminate sheet", Unit = "sq ft", SellingPrice = 120m, CurrentStock = 12.375m };
        await SaveAsync(item);
        await SaveAsync(new StockMovement
        {
            ItemId = item.Id, MovementDate = Today, MovementType = StockMovementType.OpeningStock, Quantity = 12.375m
        });

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var saved = await db.StockMovements.SingleAsync(m => m.ItemId == item.Id);
            Assert.Equal(12.375m, saved.Quantity);
        }
    }

    // ---------- no deletes / no edits of history ----------

    [Fact]
    public async Task Customers_cannot_be_hard_deleted()
    {
        var customer = await SaveCustomerAsync();

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            db.Customers.Remove(await db.Customers.SingleAsync(c => c.Id == customer.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Ledger_entries_cannot_be_edited_or_deleted()
    {
        var customer = await SaveCustomerAsync();
        var entry = new LedgerEntry
        {
            CustomerId = customer.Id, EntryDate = Today, EntryType = LedgerEntryType.Payment,
            Credit = 250m, Description = "Payment"
        };
        await SaveAsync(entry);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var saved = await db.LedgerEntries.SingleAsync(e => e.Id == entry.Id);
            saved.Credit = 1m;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        var (scope2, db2) = factory.CreateDbContext();
        using (scope2)
        {
            db2.LedgerEntries.Remove(await db2.LedgerEntries.SingleAsync(e => e.Id == entry.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db2.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Created_and_updated_timestamps_are_set_automatically()
    {
        var before = DateTime.UtcNow.AddSeconds(-5);
        var customer = await SaveCustomerAsync();
        Assert.InRange(customer.CreatedAtUtc, before, DateTime.UtcNow.AddSeconds(5));
        Assert.Null(customer.UpdatedAtUtc);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var saved = await db.Customers.SingleAsync(c => c.Id == customer.Id);
            saved.Notes = "Updated";
            await db.SaveChangesAsync();
            Assert.NotNull(saved.UpdatedAtUtc);
        }
    }

    // ---------- column types ----------

    [Fact]
    public async Task Money_is_decimal_18_2_quantities_18_3_and_no_float_columns_exist()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var columns = await db.Database.SqlQueryRaw<ColumnTypeRow>(
                """
                SELECT TABLE_NAME + '.' + COLUMN_NAME AS [Column], DATA_TYPE AS DataType,
                       CAST(ISNULL(NUMERIC_PRECISION, 0) AS int) AS [Precision],
                       CAST(ISNULL(NUMERIC_SCALE, 0) AS int) AS Scale
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE DATA_TYPE IN ('decimal', 'numeric', 'float', 'real', 'money', 'smallmoney')
                """).ToListAsync();

            Assert.DoesNotContain(columns, c => c.DataType is "float" or "real" or "money" or "smallmoney");

            string[] quantityColumns = ["Items.CurrentStock", "SaleLines.Quantity", "StockMovements.Quantity"];
            foreach (var column in columns)
            {
                var (precision, scale) = column.Column switch
                {
                    _ when quantityColumns.Contains(column.Column) => (18, 3),
                    "SaleLines.TaxRatePercent" => (5, 2),
                    _ => (18, 2)
                };
                Assert.True(column.Precision == precision && column.Scale == scale,
                    $"{column.Column} is decimal({column.Precision},{column.Scale}); expected decimal({precision},{scale}).");
            }
        }
    }

    [Fact]
    public async Task No_table_stores_an_editable_balance()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var balanceColumns = await db.Database.SqlQueryRaw<string>(
                "SELECT TABLE_NAME + '.' + COLUMN_NAME AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE COLUMN_NAME LIKE '%Balance%'")
                .ToListAsync();
            Assert.Empty(balanceColumns);
        }
    }

    public sealed class ColumnTypeRow
    {
        public string Column { get; set; } = string.Empty;
        public string DataType { get; set; } = string.Empty;
        public int Precision { get; set; }
        public int Scale { get; set; }
    }
}
