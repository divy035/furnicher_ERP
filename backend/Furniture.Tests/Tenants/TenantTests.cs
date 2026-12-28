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

    // ------------------------------------------------------------------ CRUD details

    [Fact]
    public async Task Create_and_get_return_the_business_and_its_admin_but_never_a_password()
    {
        var (tenant, admin) = await NewTenantAsync("first-owner");
        Assert.Equal(admin.UserName, tenant.AdminUserName);
        Assert.Equal("Owner of " + tenant.Code, tenant.AdminFullName);
        Assert.NotNull(tenant.AdminUserId);
        Assert.Null(tenant.DeletedAtUtc);
        Assert.False(tenant.HasLogo);

        var client = await SuperAdminClientAsync();
        var json = await client.GetStringAsync($"/api/v1/tenants/{tenant.Id}");
        Assert.Contains("\"adminUserName\":\"first-owner\"", json);
        Assert.DoesNotContain(AuthTestHelpers.DefaultPassword, json);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Update_changes_the_admin_user_name_and_password_and_signs_the_admin_out()
    {
        var (tenant, admin) = await NewTenantAsync("old-name");
        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/auth/me")).StatusCode);

        var superAdmin = await SuperAdminClientAsync();
        var update = await superAdmin.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}",
            new UpdateTenantRequest(tenant.Code, "Renamed Business", true, "new-name", "New Owner", "Brand-New-Passw0rd"));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await update.ReadAsync<TenantResponse>();
        Assert.Equal("new-name", updated.AdminUserName);
        Assert.Equal("New Owner", updated.AdminFullName);
        Assert.Equal("Renamed Business", updated.Name);

        // The old token, the old name and the old password stop working; the new ones work.
        Assert.Equal(HttpStatusCode.Unauthorized, (await adminClient.GetAsync("/api/v1/auth/me")).StatusCode);
        var browser = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostLoginAsync("old-name", admin.Password, tenant.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostLoginAsync("new-name", admin.Password, tenant.Code)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostLoginAsync("new-name", "Brand-New-Passw0rd", tenant.Code)).StatusCode);
    }

    [Fact]
    public async Task Update_with_empty_admin_fields_keeps_the_admin_as_it_is()
    {
        var (tenant, admin) = await NewTenantAsync("keep-me");
        var superAdmin = await SuperAdminClientAsync();

        var update = await superAdmin.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}",
            new UpdateTenantRequest(tenant.Code, "Only Name Changed", true));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await factory.CreateBrowserClient()
            .PostLoginAsync(admin.UserName, admin.Password, tenant.Code)).StatusCode);
    }

    [Fact]
    public async Task Update_refuses_a_weak_admin_password_and_changes_nothing()
    {
        var (tenant, admin) = await NewTenantAsync("weak-test");
        var superAdmin = await SuperAdminClientAsync();

        var update = await superAdmin.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}",
            new UpdateTenantRequest(tenant.Code, "Should Not Change", true, "other-name", null, "weak"));
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);

        var after = await superAdmin.GetFromJsonAsync<TenantResponse>($"/api/v1/tenants/{tenant.Id}", TestJson.Options);
        Assert.Equal(tenant.Name, after!.Name);
        Assert.Equal("weak-test", after.AdminUserName);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateBrowserClient()
            .PostLoginAsync(admin.UserName, admin.Password, tenant.Code)).StatusCode);
    }

    [Fact]
    public async Task Delete_is_a_soft_delete_that_hides_the_business_and_blocks_it_until_restored()
    {
        var (tenant, admin) = await NewTenantAsync();
        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        var customer = await adminClient.NewCustomerAsync();
        var superAdmin = await SuperAdminClientAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await superAdmin.DeleteAsync($"/api/v1/tenants/{tenant.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await superAdmin.DeleteAsync($"/api/v1/tenants/{tenant.Id}")).StatusCode); // twice is fine

        // Hidden from the normal list, visible with includeDeleted, still readable by id.
        var list = await superAdmin.GetFromJsonAsync<List<TenantResponse>>("/api/v1/tenants", TestJson.Options);
        Assert.DoesNotContain(list!, t => t.Id == tenant.Id);
        var all = await superAdmin.GetFromJsonAsync<List<TenantResponse>>("/api/v1/tenants?includeDeleted=true", TestJson.Options);
        var deleted = Assert.Single(all!, t => t.Id == tenant.Id);
        Assert.NotNull(deleted.DeletedAtUtc);
        Assert.False(deleted.IsActive);

        // Nobody can use it: open session refused, login refused, cannot be edited, code stays reserved.
        Assert.Equal(HttpStatusCode.Unauthorized, (await adminClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBrowserClient()
            .PostLoginAsync(admin.UserName, admin.Password, tenant.Code)).StatusCode);
        var edit = await superAdmin.PutAsJsonAsync($"/api/v1/tenants/{tenant.Id}", new UpdateTenantRequest(tenant.Code, tenant.Name, true));
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        var reuse = await superAdmin.PostAsJsonAsync("/api/v1/tenants",
            new CreateTenantRequest(tenant.Code, "Copy", "owner", "Owner", AuthTestHelpers.DefaultPassword));
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Contains("deleted business", await reuse.Content.ReadAsStringAsync());

        // No data was removed: after restore the same customer is still there.
        var restore = await superAdmin.PostAsync($"/api/v1/tenants/{tenant.Id}/restore", null);
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        var restored = await restore.ReadAsync<TenantResponse>();
        Assert.True(restored.IsActive);
        Assert.Null(restored.DeletedAtUtc);
        var again = await factory.CreateAuthorizedClientAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync($"/api/v1/customers/{customer.Id}")).StatusCode);
    }

    [Fact]
    public async Task Unknown_business_ids_give_404()
    {
        var client = await SuperAdminClientAsync();
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/tenants/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/tenants/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/v1/tenants/{id}/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/v1/tenants/{id}",
            new UpdateTenantRequest("some-code", "Name", true))).StatusCode);
    }

    // ------------------------------------------------------------------ logo

    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static async Task<HttpResponseMessage> UploadLogoAsync(HttpClient client, Guid tenantId, byte[] bytes, string fileName,
        string contentType = "application/octet-stream")
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        return await client.PutAsync($"/api/v1/tenants/{tenantId}/logo", form);
    }

    [Fact]
    public async Task A_business_logo_is_uploaded_shown_to_its_users_only_and_can_be_removed()
    {
        var (tenant, admin) = await NewTenantAsync();
        var superAdmin = await SuperAdminClientAsync();

        var upload = await UploadLogoAsync(superAdmin, tenant.Id, TinyPng, "logo.png", "image/png");
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Assert.True((await upload.ReadAsync<TenantResponse>()).HasLogo);

        // The business's users see hasLogo at login and get their own logo.
        var login = await factory.CreateBrowserClient().LoginAsync(admin);
        Assert.True(login.User.Tenant!.HasLogo);
        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        var logo = await adminClient.GetAsync("/api/v1/branding/logo");
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(TinyPng, await logo.Content.ReadAsByteArrayAsync());
        Assert.Contains("sandbox", logo.Headers.GetValues("Content-Security-Policy").Single());

        // Another business never gets it, and the Super Admin can read it by id.
        var otherClient = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync("/api/v1/branding/logo")).StatusCode);
        Assert.Equal(TinyPng, await superAdmin.GetByteArrayAsync($"/api/v1/tenants/{tenant.Id}/logo"));

        // Remove it.
        var remove = await superAdmin.DeleteAsync($"/api/v1/tenants/{tenant.Id}/logo");
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        Assert.False((await remove.ReadAsync<TenantResponse>()).HasLogo);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync("/api/v1/branding/logo")).StatusCode);
    }

    [Fact]
    public async Task A_safe_svg_logo_is_accepted()
    {
        var (tenant, _) = await NewTenantAsync();
        var svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><defs><linearGradient id="g"><stop offset="0" stop-color="#3DB3AE"/></linearGradient></defs>
            <mask id="m"><rect width="10" height="10" fill="#fff"/></mask><circle cx="5" cy="5" r="5" fill="url(#g)" mask="url(#m)"/></svg>
            """;
        var upload = await UploadLogoAsync(await SuperAdminClientAsync(), tenant.Id, System.Text.Encoding.UTF8.GetBytes(svg), "logo.svg", "image/svg+xml");
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
    }

    [Theory]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>""")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" onload="alert(1)"><rect/></svg>""")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg"><a href="javascript:alert(1)"><rect/></a></svg>""")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg"><image href="https://evil.example/x.png"/></svg>""")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg"><foreignObject><div>hi</div></foreignObject></svg>""")]
    [InlineData("just some text, not an image")]
    public async Task Unsafe_or_fake_logo_files_are_refused(string content)
    {
        var (tenant, _) = await NewTenantAsync();
        // The file name and type claim "png" — the server checks the real content.
        var upload = await UploadLogoAsync(await SuperAdminClientAsync(), tenant.Id, System.Text.Encoding.UTF8.GetBytes(content), "logo.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
    }

    [Fact]
    public async Task A_logo_over_512_KB_is_refused()
    {
        var (tenant, _) = await NewTenantAsync();
        var big = new byte[512 * 1024 + 1];
        TinyPng.CopyTo(big, 0);
        var upload = await UploadLogoAsync(await SuperAdminClientAsync(), tenant.Id, big, "big.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
    }

    [Fact]
    public async Task Business_users_cannot_change_logos_and_the_super_admin_has_no_branding_logo()
    {
        var (tenant, admin) = await NewTenantAsync();
        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadLogoAsync(adminClient, tenant.Id, TinyPng, "logo.png")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.DeleteAsync($"/api/v1/tenants/{tenant.Id}/logo")).StatusCode);

        var superAdmin = await SuperAdminClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.GetAsync("/api/v1/branding/logo")).StatusCode);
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
