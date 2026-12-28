using Furniture.Application.DTOs.Auth;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Items;
using Furniture.Application.DTOs.Ledger;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.DTOs.Users;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Furniture.Api.Swagger;

/// <summary>
/// Shows realistic example request bodies in Swagger ("Try it out" is pre-filled with these)
/// instead of "string" / 0. Development documentation only — no real passwords or data.
/// </summary>
internal sealed class RequestExamplesSchemaFilter : ISchemaFilter
{
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd");

    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var example = ExampleFor(context.Type);
        if (example is not null)
        {
            schema.Example = example;
        }
    }

    private static OpenApiObject? ExampleFor(Type type)
    {
        if (type == typeof(LoginRequest))
        {
            // tenantCode = the business code. Leave it out (or null) only for the Super Admin.
            return new OpenApiObject
            {
                ["tenantCode"] = Str("main"),
                ["userName"] = Str("divym"),
                ["password"] = Str("YourPassword2026")
            };
        }

        if (type == typeof(CreateTenantRequest))
        {
            return new OpenApiObject
            {
                ["code"] = Str("om-interior"),
                ["name"] = Str("OM INTERIOR"),
                ["adminUserName"] = Str("om"),
                ["adminFullName"] = Str("Om Prakash"),
                ["adminPassword"] = Str("OmInterior2026")
            };
        }

        if (type == typeof(UpdateTenantRequest))
        {
            return new OpenApiObject
            {
                ["code"] = Str("om-interior"),
                ["name"] = Str("OM INTERIOR & FURNITURE"),
                ["isActive"] = new OpenApiBoolean(true),
                ["adminUserName"] = Str("om"),
                ["adminFullName"] = Str("Om Prakash"),
                ["adminPassword"] = new OpenApiNull() // null = keep the current password
            };
        }

        if (type == typeof(ChangePasswordRequest))
        {
            return new OpenApiObject
            {
                ["currentPassword"] = Str("YourPassword2026"),
                ["newPassword"] = Str("MyNewPassword2026")
            };
        }

        if (type == typeof(CreateUserRequest))
        {
            return new OpenApiObject
            {
                ["userName"] = Str("rahul"),
                ["fullName"] = Str("Rahul Sharma"),
                ["email"] = new OpenApiNull(),
                ["password"] = Str("RahulShop2026"),
                ["role"] = Str("Staff")
            };
        }

        if (type == typeof(UpdateUserRequest))
        {
            return new OpenApiObject
            {
                ["fullName"] = Str("Rahul Sharma"),
                ["email"] = Str("rahul@example.com"),
                ["role"] = Str("Admin")
            };
        }

        if (type == typeof(ResetPasswordRequest))
        {
            return new OpenApiObject { ["newPassword"] = Str("TempPassword2026") };
        }

        if (type == typeof(CreateCustomerRequest))
        {
            return new OpenApiObject
            {
                ["name"] = Str("Ramesh Kumar"),
                ["phone"] = Str("98765 43210"),
                ["email"] = new OpenApiNull(),
                ["address"] = Str("Shop 4, Main Road, Ahmedabad"),
                ["notes"] = new OpenApiNull(),
                ["openingBalance"] = OpeningBalanceExample(),
                ["allowDuplicatePhone"] = new OpenApiBoolean(false)
            };
        }

        if (type == typeof(UpdateCustomerRequest))
        {
            return new OpenApiObject
            {
                ["name"] = Str("Ramesh Kumar"),
                ["phone"] = Str("98765 43210"),
                ["email"] = Str("ramesh@example.com"),
                ["address"] = Str("Shop 4, Main Road, Ahmedabad"),
                ["notes"] = Str("Regular customer"),
                ["rowVersion"] = Str("PASTE rowVersion FROM GET /api/v1/customers/{id}"),
                ["allowDuplicatePhone"] = new OpenApiBoolean(false)
            };
        }

        if (type == typeof(OpeningBalanceRequest))
        {
            return OpeningBalanceExample();
        }

        if (type == typeof(CreateItemRequest))
        {
            return new OpenApiObject
            {
                ["code"] = Str("SOFA-3S"),
                ["name"] = Str("3-Seater Fabric Sofa"),
                ["categoryId"] = new OpenApiNull(),
                ["description"] = Str("Grey fabric, wooden legs"),
                ["unit"] = Str("pcs"),
                ["sellingPrice"] = new OpenApiDouble(24999),
                ["costPrice"] = new OpenApiNull(),
                ["tracksStock"] = new OpenApiBoolean(true),
                ["openingStock"] = new OpenApiDouble(5)
            };
        }

        if (type == typeof(UpdateItemRequest))
        {
            return new OpenApiObject
            {
                ["name"] = Str("3-Seater Fabric Sofa"),
                ["categoryId"] = new OpenApiNull(),
                ["description"] = Str("Grey fabric, wooden legs"),
                ["unit"] = Str("pcs"),
                ["sellingPrice"] = new OpenApiDouble(25999),
                ["costPrice"] = new OpenApiNull(),
                ["rowVersion"] = Str("PASTE rowVersion FROM GET /api/v1/items/{id}")
            };
        }

        if (type == typeof(ReceiveStockRequest))
        {
            return new OpenApiObject
            {
                ["quantity"] = new OpenApiDouble(10),
                ["date"] = new OpenApiNull(),
                ["note"] = Str("Delivery from supplier, bill no. 4521")
            };
        }

        if (type == typeof(AdjustStockRequest))
        {
            return new OpenApiObject
            {
                ["direction"] = Str("Decrease"),
                ["quantity"] = new OpenApiDouble(1),
                ["date"] = new OpenApiNull(),
                ["reason"] = Str("One piece damaged in the godown")
            };
        }

        if (type == typeof(CreateCategoryRequest) || type == typeof(UpdateCategoryRequest))
        {
            return new OpenApiObject { ["name"] = Str("Sofa") };
        }

        if (type == typeof(CreateSaleRequest))
        {
            return new OpenApiObject
            {
                ["customerId"] = Str("PASTE customer id FROM GET /api/v1/customers"),
                ["invoiceDate"] = new OpenApiNull(),
                ["lines"] = new OpenApiArray { SaleLineExample() },
                ["notes"] = Str("Delivery on Saturday"),
                ["clientRequestId"] = new OpenApiNull()
            };
        }

        if (type == typeof(SaleLineRequest))
        {
            return SaleLineExample();
        }

        if (type == typeof(CreatePaymentRequest))
        {
            return new OpenApiObject
            {
                ["customerId"] = Str("PASTE customer id FROM GET /api/v1/customers"),
                ["amount"] = new OpenApiDouble(5000),
                ["mode"] = Str("Upi"),
                ["paymentDate"] = new OpenApiNull(),
                ["referenceNumber"] = Str("UPI txn 4021 8873 1290"),
                ["notes"] = new OpenApiNull(),
                ["clientRequestId"] = new OpenApiNull()
            };
        }

        if (type == typeof(ReversePaymentRequest))
        {
            return new OpenApiObject
            {
                ["reason"] = Str("Cheque bounced"),
                ["reversalDate"] = new OpenApiNull()
            };
        }

        if (type == typeof(CancelSaleRequest))
        {
            return new OpenApiObject
            {
                ["reason"] = Str("Customer returned the sofa the next day"),
                ["cancellationDate"] = new OpenApiNull()
            };
        }

        if (type == typeof(AdjustmentRequest))
        {
            return new OpenApiObject
            {
                ["direction"] = Str("IncreaseDue"),
                ["amount"] = new OpenApiDouble(250),
                ["entryDate"] = Str(Today),
                ["reason"] = Str("Delivery charge was not added to the bill")
            };
        }

        if (type == typeof(ReverseEntryRequest))
        {
            return new OpenApiObject
            {
                ["reason"] = Str("Opening balance was entered twice by mistake"),
                ["reversalDate"] = new OpenApiNull()
            };
        }

        return null;
    }

    private static OpenApiObject SaleLineExample() => new()
    {
        ["itemId"] = Str("PASTE item id FROM GET /api/v1/items"),
        ["quantity"] = new OpenApiDouble(1),
        ["unitPrice"] = new OpenApiNull(),   // empty = use the item's selling price
        ["discountAmount"] = new OpenApiDouble(0)
    };

    private static OpenApiObject OpeningBalanceExample() => new()
    {
        ["amount"] = new OpenApiDouble(1000),
        ["type"] = Str("Due"),
        ["asOfDate"] = Str(Today),
        ["note"] = Str("Old khata balance")
    };

    private static OpenApiString Str(string value) => new(value);
}
