using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.DTOs.Users;
using Furniture.Domain.Entities;
using Furniture.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Tenants;

/// <summary>
/// Multi-tenancy: every business (tenant) sees ONLY its own data, logs in with its own business code,
/// and only the platform Super Admin can create or switch off businesses.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class TenantTests(ApiFactory factory)
{
    private static string NewCode() => "biz-" + Guid.NewGuid().ToString("N")[..10];

    private async Task<HttpClient> SuperAdminClientAsync() =>
        await factory.CreateAuthorizedClientAsync(await factory.GetSuperAdminAsync());

    /// <summary>Creates a business through the real API, exactly like the Super Admin screen does.</summary>
    private async Task<(TenantResponse Tenant, TestUser Admin)> NewTenantAsync(string adminUserName = "owner")
    {
        var client = await SuperAdminClientAsync();
        var code = NewCode();
        var response = await client.PostAsJsonAsync("/api/v1/tenants",
            new CreateTenantRequest(code, "Business " + code, adminUserName, "Owner of " + code, AuthTestHelpers.DefaultPassword));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var tenant = await response.ReadAsync<TenantResponse>();
        return (tenant, new TestUser(Guid.Empty, adminUserName, AuthTestHelpers.DefaultPassword, Roles.Admin, code));
    }

    [Fact]
    public async Task Super_admin_creates_a_business_and_its_admin_can_log_in_with_the_business_code()
    {
        var (tenant, admin) = await NewTenantAsync();
        Assert.True(tenant.IsActive);
        Assert.Equal(1, tenant.UserCount);

        var login = await factory.CreateBrowserClient().LoginAsync(admin);
        Assert.Equal(Roles.Admin, Assert.Single(login.User.Roles));
        Assert.Equal(tenant.Code, login.User.Tenant!.Code);
        Assert.Equal(tenant.Name, login.User.Tenant.Name);
    }

    [Fact]
    public async Task Business_code_is_case_insensitive_and_trimmed_at_login()
    {
        var (tenant, admin) = await NewTenantAsync();
        var response = await factory.CreateBrowserClient()
            .PostLoginAsync(admin.UserName, admin.Password, "  " + tenant.Code.ToUpperInvariant() + " ");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_or_missing_business_code_fails_exactly_like_a_wrong_password()
    {
        var (_, admin) = await NewTenantAsync();
        var client = factory.CreateBrowserClient();

        var wrongPassword = await client.PostLoginAsync(admin.UserName, "Wrong-Passw0rd-999", admin.TenantCode);
        var unknownCode = await client.PostLoginAsync(admin.UserName, admin.Password, "no-such-business");
        var otherBusiness = await client.PostLoginAsync(admin.UserName, admin.Password, ApiFactory.TestTenantCode);
        var noCode = await client.PostLoginAsync(admin.UserName, admin.Password, null);

        foreach (var response in new[] { wrongPassword, unknownCode, otherBusiness, noCode })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        // No hint about WHICH part was wrong.
        static async Task<string?> DetailAsync(HttpResponseMessage r) =>
            (await r.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Detail;
        var expected = await DetailAsync(wrongPassword);
        Assert.False(string.IsNullOrEmpty(expected));
        Assert.Equal(expected, await DetailAsync(unknownCode));
        Assert.Equal(expected, await DetailAsync(otherBusiness));
        Assert.Equal(expected, await DetailAsync(noCode));
    }

    [Fact]
    public async Task The_same_user_name_can_exist_in_two_businesses_with_separate_passwords()
    {
        var (_, firstAdmin) = await NewTenantAsync("same-name");
        var (_, secondAdmin) = await NewTenantAsync("same-name");

        Assert.Equal(HttpStatusCode.OK, (await factory.CreateBrowserClient()
            .PostLoginAsync(firstAdmin.UserName, firstAdmin.Password, firstAdmin.TenantCode)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateBrowserClient()
            .PostLoginAsync(secondAdmin.UserName, secondAdmin.Password, secondAdmin.TenantCode)).StatusCode);
    }

    [Fact]
    public async Task One_business_can_never_see_or_touch_another_business_data()
    {
        var (_, adminA) = await NewTenantAsync();
        var (_, adminB) = await NewTenantAsync();
        var clientA = await factory.CreateAuthorizedClientAsync(adminA);
        var clientB = await factory.CreateAuthorizedClientAsync(adminB);

        var name = "Secret Customer " + BusinessData.LetterToken();
        var customerOfA = await clientA.NewCustomerAsync(name);

        // B cannot read it, list it, change it or sell to it.
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/customers/{customerOfA.Id}")).StatusCode);
        var listB = await (await clientB.GetAsync($"/api/v1/customers?search={Uri.EscapeDataString(name)}"))
            .ReadAsync<PagedResult<CustomerListItem>>();
        Assert.Equal(0, listB.TotalCount);
        var update = await clientB.PutAsJsonAsync($"/api/v1/customers/{customerOfA.Id}",
            new UpdateCustomerRequest("Hacked", customerOfA.Phone, null, null, null, customerOfA.RowVersion), TestJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        var item = await clientB.NewItemAsync();
        var sale = await clientB.PostAsJsonAsync("/api/v1/sales",
            new Furniture.Application.DTOs.Sales.CreateSaleRequest(customerOfA.Id, null,
                [new Furniture.Application.DTOs.Sales.SaleLineRequest(item.Id, 1m, null, 0m)], null, null), TestJson.Options);
        Assert.NotEqual(HttpStatusCode.Created, sale.StatusCode);

        // B's user list does not show A's users either.
        var usersB = await clientB.GetFromJsonAsync<List<UserResponse>>("/api/v1/users", TestJson.Options);
        Assert.Single(usersB!);

        // A still sees its own customer.
        Assert.Equal(HttpStatusCode.OK, (await clientA.GetAsync($"/api/v1/customers/{customerOfA.Id}")).StatusCode);
    }

    [Fact]
    public async Task Every_business_numbers_its_documents_from_the_start()
    {
        var (_, admin) = await NewTenantAsync();
        var client = await factory.CreateAuthorizedClientAsync(admin);

        var first = await client.NewCustomerAsync();
        var second = await client.NewCustomerAsync();

        Assert.Equal("C-00001", first.Code);
        Assert.Equal("C-00002", second.Code);
    }

    [Fact]
    public async Task A_new_business_gets_its_own_settings_with_its_name()
    {
        var (tenant, admin) = await NewTenantAsync();
        var client = await factory.CreateAuthorizedClientAsync(admin);

        var settings = await client.GetFromJsonAsync<Furniture.Application.DTOs.Settings.BusinessProfileResponse>(
            "/api/v1/settings/business", TestJson.Options);
        Assert.Equal(tenant.Name, settings!.BusinessName);
    }

    [Fact]
    public async Task Deactivating_a_business_blocks_login_and_its_open_sessions_at_once()
    {
        var (tenant, admin) = await NewTenantAsync();
        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/auth/me")).StatusCode);

        var superAdmin = await SuperAdminClientAsync();
        var off = await superAdmin.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}",
            new UpdateTenantRequest(tenant.Code, tenant.Name, false));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await adminClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBrowserClient()
            .PostLoginAsync(admin.UserName, admin.Password, admin.TenantCode)).StatusCode);

        // Switching it back on lets them log in again (nothing was deleted).
        var on = await superAdmin.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}",
            new UpdateTenantRequest(tenant.Code, tenant.Name, true));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateBrowserClient()
            .PostLoginAsync(admin.UserName, admin.Password, admin.TenantCode)).StatusCode);
    }

    [Fact]
    public async Task Business_users_cannot_manage_tenants()
    {
        foreach (var role in new[] { Roles.Admin, Roles.Staff })
        {
            var client = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/tenants")).StatusCode);
            var create = await client.PostAsJsonAsync("/api/v1/tenants",
                new CreateTenantRequest(NewCode(), "Nope", "x-owner", "X", AuthTestHelpers.DefaultPassword));
            Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        }
    }

    [Fact]
    public async Task Super_admin_cannot_see_any_business_data()
    {
        var client = await SuperAdminClientAsync();
        foreach (var url in new[] { "/api/v1/customers", "/api/v1/items", "/api/v1/sales", "/api/v1/users",
                     "/api/v1/settings/business", "/api/v1/quotations" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        }
        var me = await client.GetFromJsonAsync<UserSummary>("/api/v1/auth/me", TestJson.Options);
        Assert.Null(me!.Tenant);
        Assert.Equal([Roles.SuperAdmin], me.Roles);
    }

    [Fact]
    public async Task Business_code_must_be_unique_and_well_formed()
    {
        var (tenant, _) = await NewTenantAsync();
        var client = await SuperAdminClientAsync();

        var duplicate = await client.PostAsJsonAsync("/api/v1/tenants",
            new CreateTenantRequest(tenant.Code.ToUpperInvariant(), "Copy", "owner", "Owner", AuthTestHelpers.DefaultPassword));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        foreach (var bad in new[] { "ab", "has space", "-start", "end-", "UPPER_case!", new string('a', 31) })
        {
            var response = await client.PostAsJsonAsync("/api/v1/tenants",
                new CreateTenantRequest(bad, "Bad", "owner", "Owner", AuthTestHelpers.DefaultPassword));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // A weak admin password creates nothing at all (one transaction).
        var code = NewCode();
        var weak = await client.PostAsJsonAsync("/api/v1/tenants",
            new CreateTenantRequest(code, "Weak", "owner", "Owner", "123"));
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.False(await db.Tenants.AnyAsync(t => t.Code == code));
        }
    }

    [Fact]
    public async Task The_database_refuses_to_move_a_row_into_another_business()
    {
        var (tenant, admin) = await NewTenantAsync();
        var client = await factory.CreateAuthorizedClientAsync(admin);
        var customer = await client.NewCustomerAsync();

        var (scope, db) = factory.CreateDbContext(tenant.Id);
        using (scope)
        {
            var row = await db.Set<Customer>().SingleAsync(c => c.Id == customer.Id);
            row.TenantId = factory.TestTenantId;
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        // And a context of another tenant simply cannot find it.
        var (scope2, db2) = factory.CreateDbContext();
        using (scope2)
        {
            Assert.False(await db2.Set<Customer>().AnyAsync(c => c.Id == customer.Id));
        }
    }

    [Fact]
    public async Task Super_admin_list_shows_businesses_with_user_counts()
    {
        var (tenant, _) = await NewTenantAsync();
        var client = await SuperAdminClientAsync();
        var list = await client.GetFromJsonAsync<List<TenantResponse>>("/api/v1/tenants", TestJson.Options);
        var row = Assert.Single(list!, t => t.Id == tenant.Id);
        Assert.Equal(1, row.UserCount);
        Assert.Contains(list!, t => t.Code == ApiFactory.TestTenantCode);
    }
}
