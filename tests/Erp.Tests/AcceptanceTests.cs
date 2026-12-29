using System.Text.RegularExpressions;

namespace Erp.Tests;

/// <summary>One test (or more) per acceptance criterion AC-1..AC-15 of docs/identity/01-business-requirements.md.</summary>
[Collection("server")]
public class AcceptanceTests(ServerFixture fx)
{
    private static bool FieldError(Page p, string field, string text) =>
        Regex.IsMatch(p.Body, $"data-valmsg-for=\"{field}\"[^>]*>\\s*(<span[^>]*>)?\\s*{Regex.Escape(text)}", RegexOptions.IgnoreCase);

    [Fact]
    public async Task AC01_Anonymous_is_redirected_to_login_with_ReturnUrl_and_lands_on_requested_page_after_login()
    {
        var b = new Browser();
        var first = await b.Get("/Items");
        Assert.Equal(302, first.Code);
        Assert.Equal("/Account/Login?ReturnUrl=%2FItems", first.Location);

        var login = await b.Login("admin", ServerFixture.AdminPassword, "/Items");
        Assert.Equal(302, login.Code);
        Assert.Equal("/Items", login.Location);
        var items = await b.Get("/Items");
        Assert.Equal(200, items.Code);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("http://localhost:5200.evil.example/x")]
    public async Task AC02_External_ReturnUrl_is_ignored(string returnUrl)
    {
        var b = new Browser();
        var login = await b.Login("admin", ServerFixture.AdminPassword, returnUrl);
        Assert.Equal(302, login.Code);
        Assert.Equal("/", login.Location);
    }

    [Fact]
    public async Task AC03_Wrong_password_gives_generic_message_for_existing_unknown_and_inactive_users()
    {
        await fx.EnsureUserAsync("ac3user", "Viewer");
        await fx.EnsureUserAsync("ac3off", "Viewer");
        var admin = await fx.AdminAsync();
        Assert.True((await fx.EditUser(admin, "ac3off", active: false)).IsRedirect);

        var existing = await new Browser().Login("ac3user", "Wrong#Password1");
        var unknown = await new Browser().Login("nobody_here", "Wrong#Password1");
        var inactive = await new Browser().Login("ac3off", ServerFixture.UserPassword);
        foreach (var p in new[] { existing, unknown, inactive })
        {
            Assert.Equal(200, p.Code);
            Assert.True(p.Has("Invalid username or password."));
            Assert.False(p.Has("does not exist"));
            Assert.False(p.Has("locked"));
            Assert.False(p.Has("inactive"));
            Assert.False(p.Has("deactivated"));
        }
    }

    [Fact]
    public async Task AC04_Five_failures_lock_account_correct_password_refused_admin_unlock_restores()
    {
        await fx.EnsureUserAsync("ac4user", "Viewer");
        var b = new Browser();
        for (var i = 0; i < 5; i++)
        {
            var p = await b.Login("ac4user", "Wrong#Password1");
            Assert.Equal(200, p.Code);
        }
        var duringLock = await new Browser().Login("ac4user", ServerFixture.UserPassword);
        Assert.Equal(200, duringLock.Code);
        Assert.True(duringLock.Has("locked"), "Expected a lockout message");

        var minutes = await fx.Scalar<int>("select datediff(minute, sysdatetimeoffset(), LockoutEnd) from AspNetUsers where NormalizedUserName='AC4USER'");
        Assert.InRange(minutes, 13, 15);

        var admin = await fx.AdminAsync();
        var list = await admin.Get("/Users?search=ac4user");
        Assert.True(list.Has("Unlock") || list.Has("Locked"));
        var id = await fx.UserId("ac4user");
        var unlock = await admin.PostEmpty($"/Users/Unlock/{id}", $"/Users/Edit/{id}");
        Assert.Equal(302, unlock.Code);

        var after = await new Browser().Login("ac4user", ServerFixture.UserPassword);
        Assert.Equal(302, after.Code);
    }

    [Fact]
    public void AC05_Seeded_admin_must_change_password_before_reaching_any_other_page()
    {
        Assert.Equal(302, fx.SeedLogin!.Code);
        Assert.StartsWith("/Account/ChangePassword", fx.SeedLogin.Location);
        foreach (var p in new[] { fx.SeedHomeWhileForced!, fx.SeedItemsWhileForced!, fx.SeedUsersWhileForced! })
        {
            Assert.Equal(302, p.Code);
            Assert.StartsWith("/Account/ChangePassword", p.Location);
        }
        Assert.Equal(200, fx.SeedChangePasswordPage!.Code);
        Assert.False(fx.SeedChangePasswordPage.Has(">Master Data<"));
        Assert.False(fx.SeedChangePasswordPage.Has(">Administration<"));
    }

    [Fact]
    public async Task AC06_Password_policy_messages_and_acceptance()
    {
        await fx.EnsureUserAsync("ac6user", "Viewer");
        var b = await fx.LoginAsync("ac6user", "Viewer");

        var tooShort = await b.ChangePassword(ServerFixture.UserPassword, "short1A");
        Assert.Equal(200, tooShort.Code);
        Assert.True(tooShort.Has("Password must be at least 10 characters."));

        var noUpper = await b.ChangePassword(ServerFixture.UserPassword, "alllowercase123");
        Assert.Equal(200, noUpper.Code);
        Assert.True(noUpper.Has("Password must contain an uppercase letter."));

        var ok = await b.ChangePassword(ServerFixture.UserPassword, "Strong#Pass12");
        Assert.Equal(302, ok.Code);
        Assert.Equal(302, (await new Browser().Login("ac6user", "Strong#Pass12")).Code);
    }

    [Fact]
    public async Task AC06b_Password_policy_applies_to_admin_user_creation_and_missing_digit_or_lower()
    {
        var admin = await fx.AdminAsync();
        var weak = await fx.CreateUser(admin, "ac6weak", "short1A", "Viewer");
        Assert.Equal(200, weak.Code);
        Assert.True(weak.Has("Password must be at least 10 characters."));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetUsers where NormalizedUserName='AC6WEAK'"));

        var noDigit = await fx.CreateUser(admin, "ac6weak", "NoDigitsHerePlease", "Viewer");
        Assert.True(noDigit.Has("Password must contain a digit."));
        var noLower = await fx.CreateUser(admin, "ac6weak", "ALLUPPERCASE123", "Viewer");
        Assert.True(noLower.Has("Password must contain a lowercase letter."));
    }

    [Fact]
    public async Task AC07_Viewer_sees_lists_without_buttons_and_mutations_return_403()
    {
        var admin = await fx.AdminAsync();
        Assert.True((await fx.CreateCustomer(admin, "AC7-C1", "Customer AC7")).IsRedirect);
        var id = await fx.Scalar<int>("select Id from Customers where Code='AC7-C1'");

        var v = await fx.LoginAsync("ac7viewer", "Viewer");
        foreach (var c in new[] { "Items", "ItemCategories", "UnitsOfMeasure", "Customers", "Suppliers" })
        {
            var list = await v.Get("/" + c);
            Assert.Equal(200, list.Code);
            Assert.False(list.Has(">New<"), c + " shows New");
            Assert.False(list.Has($"/{c}/Create"), c + " links Create");
            Assert.False(list.Has($"/{c}/Edit"), c + " links Edit");
            Assert.False(list.Has($"/{c}/Delete"), c + " links Delete");
            Assert.True(list.Has("read-only access"));
        }
        Assert.True((await v.Get("/Customers")).Has("Customer AC7"));

        Assert.Equal(403, (await v.Get("/Customers/Create")).Code);
        Assert.Equal(403, (await v.Get($"/Customers/Edit/{id}")).Code);
        Assert.Equal(403, (await v.Get($"/Customers/Delete/{id}")).Code);

        var tokenSrc = "/Account/ChangePassword";
        Assert.Equal(403, (await v.Post("/Customers/Create", new[] { ("Code", "AC7-X"), ("Name", "x"), ("IsActive", "true") }.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)), tokenPage: tokenSrc)).Code);
        Assert.Equal(403, (await v.Post($"/Customers/Edit/{id}", new[] { new KeyValuePair<string, string>("Code", "AC7-C1"), new("Name", "Hacked") }, tokenPage: tokenSrc)).Code);
        Assert.Equal(403, (await v.Post($"/Customers/Delete/{id}", Array.Empty<KeyValuePair<string, string>>(), tokenPage: tokenSrc)).Code);

        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Customers where Code='AC7-X'"));
        Assert.Equal("Customer AC7", await fx.Scalar<string>("select Name from Customers where Id=@i", ("@i", id)));
        Assert.Equal(0, await fx.Scalar<int>("select cast(IsDeleted as int) from Customers where Id=@i", ("@i", id)));
    }

    [Fact]
    public async Task AC08_User_without_module_permissions_sees_no_menu_and_gets_AccessDenied()
    {
        var admin = await fx.AdminAsync();
        Assert.True((await fx.CreateRole(admin, "NoPerm")).IsRedirect);
        var u = await fx.LoginAsync("ac8user", "NoPerm");

        var home = await u.Get("/");
        Assert.Equal(200, home.Code);
        Assert.False(home.Has(">Master Data<"));
        Assert.False(home.Has(">Administration<"));
        Assert.False(home.Has("/Items"));

        foreach (var url in new[] { "/Items", "/Customers", "/Users", "/Roles", "/Users/Create", "/Roles/Create" })
        {
            var p = await u.Get(url);
            Assert.Equal(403, p.Code);
            Assert.True(p.Has("Access denied"), url);
            Assert.True(p.Has("You do not have permission"), url);
            Assert.False(p.Has("Exception"));
        }

        var viewer = await fx.LoginAsync("ac8viewer", "Viewer");
        var vh = await viewer.Get("/");
        Assert.True(vh.Has(">Master Data<"));
        Assert.False(vh.Has(">Administration<"));
        Assert.Equal(403, (await viewer.Get("/Users")).Code);
        Assert.Equal(403, (await viewer.Get("/Roles")).Code);
    }

    [Fact]
    public async Task AC09_Deactivated_users_existing_session_is_rejected_on_next_request()
    {
        var session = await fx.LoginAsync("ac9user", "Viewer");
        Assert.Equal(200, (await session.Get("/Items")).Code);

        var admin = await fx.AdminAsync();
        Assert.Equal(302, (await fx.EditUser(admin, "ac9user", active: false)).Code);

        var next = await session.Get("/Items");
        Assert.Equal(302, next.Code);
        Assert.StartsWith("/Account/Login", next.Location);
        var again = await session.Get("/Items");
        Assert.StartsWith("/Account/Login", again.Location);

        var relogin = await new Browser().Login("ac9user", ServerFixture.UserPassword);
        Assert.Equal(200, relogin.Code);
        Assert.True(relogin.Has("Invalid username or password."));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from AspNetUsers where NormalizedUserName='AC9USER'")); // never deleted
    }

    [Fact]
    public async Task AC10_Last_active_administrator_cannot_be_deactivated_or_de_roled()
    {
        var admin = await fx.AdminAsync();
        const string msg = "The last active Administrator cannot be deactivated or lose the Administrator role.";

        var deactivate = await fx.EditUser(admin, "admin", active: false);
        Assert.Equal(200, deactivate.Code);
        Assert.True(deactivate.Has(msg));
        var derole = await fx.EditUser(admin, "admin", roles: ["Viewer"]);
        Assert.Equal(200, derole.Code);
        Assert.True(derole.Has(msg));
        Assert.True(await fx.Scalar<bool>("select IsActive from AspNetUsers where NormalizedUserName='ADMIN'"));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from AspNetUserRoles ur join AspNetRoles r on r.Id=ur.RoleId join AspNetUsers u on u.Id=ur.UserId where r.Name='Administrator' and u.NormalizedUserName='ADMIN'"));

        // With a second active admin, one of them can be deactivated; clean up so the other tests still see a single admin.
        Assert.Equal(302, (await fx.CreateUser(admin, "ac10admin2", ServerFixture.InitialPassword, "Administrator")).Code);
        var ok = await fx.EditUser(admin, "ac10admin2", active: false);
        Assert.Equal(302, ok.Code);
        Assert.False(await fx.Scalar<bool>("select IsActive from AspNetUsers where NormalizedUserName='AC10ADMIN2'"));
    }

    [Fact]
    public async Task AC11_Audit_columns_record_signed_in_username()
    {
        var admin = await fx.AdminAsync();
        Assert.True((await fx.CreateRole(admin, "MasterEditor", "MasterData.Manage")).IsRedirect);
        var js = await fx.LoginAsync("jsmith", "MasterEditor");

        var create = await fx.CreateCustomer(js, "AC11-C", "Audit customer");
        Assert.Equal(302, create.Code);
        Assert.Equal("jsmith", await fx.Scalar<string>("select CreatedBy from Customers where Code='AC11-C'"));
        Assert.Null(await fx.Scalar<string>("select UpdatedBy from Customers where Code='AC11-C'"));

        var id = await fx.Scalar<int>("select Id from Customers where Code='AC11-C'");
        var edit = await admin.Post($"/Customers/Edit/{id}", new[] { ("Code", "AC11-C"), ("Name", "Audit customer v2"), ("IsActive", "true"), ("PaymentTermsDays", "30"), ("CreditLimit", "5") });
        Assert.Equal(302, edit.Code);
        Assert.Equal("admin", await fx.Scalar<string>("select UpdatedBy from Customers where Code='AC11-C'"));
        Assert.Equal("jsmith", await fx.Scalar<string>("select CreatedBy from Customers where Code='AC11-C'"));
    }

    [Fact]
    public async Task AC12_Duplicate_username_or_email_rejected_with_field_level_message()
    {
        var admin = await fx.AdminAsync();
        Assert.Equal(302, (await fx.CreateUser(admin, "dupuser1", ServerFixture.InitialPassword, "Viewer")).Code);

        var dupName = await fx.CreateUser(admin, "DUPUSER1", ServerFixture.InitialPassword, "Viewer");
        Assert.Equal(200, dupName.Code);
        Assert.True(FieldError(dupName, "UserName", "This username is already taken."), "field-level username message missing");

        var dupEmail = await admin.Post("/Users/Create", new[]
        {
            ("UserName", "dupuser2"), ("FullName", "Dup Two"), ("Email", "dupuser1@erp.test"),
            ("Password", ServerFixture.InitialPassword), ("ConfirmPassword", ServerFixture.InitialPassword),
            ("SelectedRoleIds", (await fx.RoleId("Viewer")).ToString()),
        });
        Assert.Equal(200, dupEmail.Code);
        Assert.True(FieldError(dupEmail, "Email", "This email is already in use."), "field-level email message missing");
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetUsers where NormalizedUserName='DUPUSER2'"));
    }

    [Fact]
    public async Task AC13_Admin_reset_forces_change_and_old_password_stops_working()
    {
        await fx.EnsureUserAsync("ac13user", "Viewer");
        var admin = await fx.AdminAsync();
        var id = await fx.UserId("ac13user");
        var reset = await admin.Post($"/Users/ResetPassword/{id}", new[] { ("NewPassword", "Reset#Pass12345"), ("ConfirmPassword", "Reset#Pass12345") });
        Assert.Equal(302, reset.Code);

        var old = await new Browser().Login("ac13user", ServerFixture.UserPassword);
        Assert.Equal(200, old.Code);
        Assert.True(old.Has("Invalid username or password."));

        var b = new Browser();
        var login = await b.Login("ac13user", "Reset#Pass12345");
        Assert.Equal(302, login.Code);
        Assert.StartsWith("/Account/ChangePassword", login.Location);
        var blocked = await b.Get("/Items");
        Assert.StartsWith("/Account/ChangePassword", blocked.Location);

        Assert.Equal(302, (await b.ChangePassword("Reset#Pass12345", "AfterReset#Pass1")).Code);
        Assert.Equal(200, (await b.Get("/Items")).Code);
    }

    [Fact]
    public async Task AC14_System_role_protected_and_role_in_use_cannot_be_deleted()
    {
        var admin = await fx.AdminAsync();
        var adminRole = await fx.RoleId("Administrator");

        var del = await admin.PostEmpty($"/Roles/Delete/{adminRole}");
        var delPage = await admin.Follow(del);
        Assert.True(delPage.Has("System roles cannot be deleted."));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from AspNetRoles where Name='Administrator'"));

        var edit = await admin.Post($"/Roles/Edit/{adminRole}", new[] { ("Name", "Administrator"), ("Permissions", "MasterData.View") }, tokenPage: $"/Roles/Edit/{adminRole}");
        var editPage = await admin.Follow(edit);
        Assert.True(editPage.Has("System roles cannot be modified."));
        Assert.Contains("Security.Manage", await fx.RolePermissions("Administrator"));
        Assert.Equal(10 + 1, (await fx.RolePermissions("Administrator")).Count);

        Assert.True((await fx.CreateRole(admin, "InUse1", "Sales.View")).IsRedirect);
        await fx.EnsureUserAsync("ac14user", "InUse1");
        var inUseId = await fx.RoleId("InUse1");
        var blocked = await admin.Follow(await admin.PostEmpty($"/Roles/Delete/{inUseId}"));
        Assert.True(blocked.Has("cannot be deleted because it is assigned to 1 user"));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from AspNetRoles where Name='InUse1'"));

        Assert.True((await fx.CreateRole(admin, "Unused1", "Sales.View")).IsRedirect);
        var unusedId = await fx.RoleId("Unused1");
        var deleted = await admin.Follow(await admin.PostEmpty($"/Roles/Delete/{unusedId}"));
        Assert.True(deleted.Has("deleted"));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetRoles where Name='Unused1'"));
    }

    [Fact]
    public async Task AC15b_DEF01_Master_data_post_with_Code_field_and_no_token_returns_400()
    {
        // DEF-01: form field "Code" binds into StatusPage(int code) on re-execute -> invalid HTTP status 0.
        var admin = await fx.AdminAsync();
        var r = await admin.PostNoToken("/Customers/Create", ("Code", "NOTOKEN"), ("Name", "x"));
        Assert.Equal(400, r.Code);
    }

    [Fact]
    public async Task AC15_Posts_without_antiforgery_token_return_400()
    {
        var admin = await fx.AdminAsync();
        var anon = new Browser();
        Assert.Equal(400, (await anon.PostNoToken("/Account/Login", ("UserName", "admin"), ("Password", ServerFixture.AdminPassword))).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Account/Logout")).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Account/ChangePassword", ("CurrentPassword", "a"), ("NewPassword", "b"), ("ConfirmPassword", "b"))).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Users/Create", ("UserName", "notoken"), ("FullName", "x"), ("Email", "x@x.com"))).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Users/Unlock/1")).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Users/ResetPassword/1", ("NewPassword", "x"))).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Roles/Create", ("Name", "notoken"))).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Roles/Delete/1")).Code);
        Assert.Equal(400, (await admin.PostNoToken("/Customers/Create", ("Name", "x"))).Code);
        Assert.Equal(400, (await admin.PostNoToken("/UnitsOfMeasure/Delete/1")).Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Customers where Code='NOTOKEN'"));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from UnitsOfMeasure where Id=1"));
    }
}



