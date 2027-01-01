namespace Erp.Tests;

[Collection("server")]
public class ExtraTests(ServerFixture fx)
{
    private static readonly string[] MasterControllers = ["Items", "ItemCategories", "UnitsOfMeasure", "Customers", "Suppliers"];

    // ---------- ID-10 seed data ----------
    [Fact]
    public async Task ID10_Seeded_roles_have_exactly_the_documented_permissions()
    {
        var expected = new Dictionary<string, string[]>
        {
            ["Administrator"] = ["Finance.Manage", "Finance.View", "Inventory.Manage", "Inventory.View", "Inventory.ViewCost", "MasterData.Manage", "MasterData.View", "Payables.Manage", "Payables.Pay", "Payables.View", "Purchasing.Approve", "Purchasing.Manage", "Purchasing.View", "Receivables.Collect", "Receivables.Manage", "Receivables.View", "Sales.Approve", "Sales.Manage", "Sales.View", "Sales.ViewCost", "Security.Manage"],
            ["Purchasing"] = ["Inventory.View", "MasterData.View", "Purchasing.Approve", "Purchasing.Manage", "Purchasing.View", "Sales.View"],
            ["Sales"] = ["Inventory.View", "MasterData.View", "Purchasing.View", "Sales.Manage", "Sales.View"],
            ["Warehouse"] = ["Inventory.Manage", "Inventory.View", "Inventory.ViewCost", "MasterData.View", "Purchasing.View", "Sales.View"],
            ["Finance"] = ["Finance.Manage", "Finance.View", "Inventory.View", "Inventory.ViewCost", "MasterData.View", "Payables.Manage", "Payables.Pay", "Payables.View", "Purchasing.Approve", "Purchasing.View", "Receivables.Collect", "Receivables.Manage", "Receivables.View", "Sales.Approve", "Sales.View", "Sales.ViewCost"],
            ["Viewer"] = ["Inventory.View", "MasterData.View", "Purchasing.View", "Sales.View"],
        };
        foreach (var (role, perms) in expected)
            Assert.Equal(perms.OrderBy(x => x, StringComparer.Ordinal), (await fx.RolePermissions(role)).OrderBy(x => x, StringComparer.Ordinal));
        Assert.True(await fx.Scalar<bool>("select IsSystem from AspNetRoles where Name='Administrator'"));
    }

    [Fact]
    public async Task ID01_Seeded_admin_exists_flagged_and_no_self_registration()
    {
        Assert.NotNull(await fx.Scalar<string>("select Email from AspNetUsers where NormalizedUserName='ADMIN'"));
        var anon = new Browser();
        Assert.NotEqual(200, (await anon.Get("/Account/Register")).Code);
        var login = await anon.Get("/Account/Login");
        Assert.False(login.Has("Register"));
        Assert.False(login.Has("Sign up"));
    }

    // ---------- Role matrix for master data (ID-11, ID-16) ----------
    [Theory]
    [InlineData("Viewer", false, false)]
    [InlineData("Purchasing", false, false)]
    [InlineData("Sales", false, false)]
    [InlineData("Warehouse", false, false)]
    [InlineData("Finance", false, false)]
    [InlineData("Administrator", true, true)]
    public async Task ID16_Master_data_permission_matrix_per_role(string role, bool canManage, bool isAdmin)
    {
        var b = role == "Administrator" ? await fx.AdminAsync() : await fx.LoginAsync("m_" + role.ToLowerInvariant(), role);
        var home = await b.Get("/");
        Assert.True(home.Has(">Master Data<"));
        Assert.Equal(isAdmin, home.Has(">Administration<"));

        foreach (var c in MasterControllers)
        {
            Assert.Equal(200, (await b.Get("/" + c)).Code);
            Assert.Equal(canManage ? 200 : 403, (await b.Get($"/{c}/Create")).Code);
            if (!canManage)
            {
                var post = await b.Post($"/{c}/Create", new[] { new KeyValuePair<string, string>("Code", "ZZ"), new("Name", "zz") }, tokenPage: "/Account/ChangePassword");
                Assert.Equal(403, post.Code);
            }
        }
        Assert.Equal(isAdmin ? 200 : 403, (await b.Get("/Users")).Code);
        Assert.Equal(isAdmin ? 200 : 403, (await b.Get("/Roles")).Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Customers where Code='ZZ'"));
    }

    [Fact]
    public async Task Admin_has_New_Edit_Delete_on_master_data_and_full_CRUD_works()
    {
        var admin = await fx.AdminAsync();
        var list = await admin.Get("/UnitsOfMeasure");
        Assert.True(list.Has(">New<"));
        Assert.True(list.Has("/UnitsOfMeasure/Edit/"));

        Assert.Equal(302, (await admin.Post("/UnitsOfMeasure/Create", new[] { ("Code", "CRUD1"), ("Name", "Crud one"), ("IsActive", "true") })).Code);
        var dup = await admin.Post("/UnitsOfMeasure/Create", new[] { ("Code", "CRUD1"), ("Name", "Dup"), ("IsActive", "true") });
        Assert.Equal(200, dup.Code);
        Assert.True(dup.Has("This code is already in use."));

        var id = await fx.Scalar<int>("select Id from UnitsOfMeasure where Code='CRUD1'");
        Assert.Equal(302, (await admin.Post($"/UnitsOfMeasure/Edit/{id}", new[] { ("Code", "CRUD1"), ("Name", "Crud renamed"), ("IsActive", "true") })).Code);
        Assert.Equal("Crud renamed", await fx.Scalar<string>("select Name from UnitsOfMeasure where Id=@i", ("@i", id)));
        Assert.Equal(302, (await admin.PostEmpty($"/UnitsOfMeasure/Delete/{id}")).Code);
        Assert.False((await admin.Get("/UnitsOfMeasure?search=CRUD1")).Has("Crud renamed"));
    }

    [Fact]
    public async Task Custom_role_with_MasterData_Manage_can_create_and_role_changes_apply_immediately()
    {
        var admin = await fx.AdminAsync();
        Assert.True((await fx.CreateRole(admin, "ManageOnly", "MasterData.Manage")).IsRedirect);
        var u = await fx.LoginAsync("live_user", "Viewer");
        Assert.Equal(403, (await u.Get("/Suppliers/Create")).Code);

        Assert.Equal(302, (await fx.EditUser(admin, "live_user", roles: ["Viewer", "ManageOnly"])).Code);
        Assert.Equal(200, (await u.Get("/Suppliers/Create")).Code); // same session, no re-login
        var created = await u.Post("/Suppliers/Create", new[] { ("Code", "LIVE-S"), ("Name", "Live supplier"), ("IsActive", "true"), ("PaymentTermsDays", "30") });
        Assert.Equal(302, created.Code);

        Assert.Equal(302, (await fx.EditUser(admin, "live_user", roles: ["Viewer"])).Code);
        Assert.Equal(403, (await u.Get("/Suppliers/Create")).Code);
    }

    // ---------- Role administration ----------
    [Fact]
    public async Task Role_form_Manage_implies_View_and_unknown_permissions_are_dropped()
    {
        var admin = await fx.AdminAsync();
        Assert.True((await fx.CreateRole(admin, "Mgr1", "Purchasing.Manage", "Sales.Manage", "Foo.Bar")).IsRedirect);
        var perms = await fx.RolePermissions("Mgr1");
        Assert.Equal(["Purchasing.Manage", "Purchasing.View", "Sales.Manage", "Sales.View"], perms);

        var id = await fx.RoleId("Mgr1");
        var form = await admin.Get($"/Roles/Edit/{id}");
        Assert.True(form.Has("value=\"Purchasing.View\" checked"));

        Assert.Equal(302, (await admin.Post($"/Roles/Edit/{id}", new[] { ("Description", "d"), ("Permissions", "Finance.View") })).Code);
        Assert.Equal(["Finance.View"], await fx.RolePermissions("Mgr1"));
    }

    [Fact]
    public async Task Role_name_must_be_unique_and_required()
    {
        var admin = await fx.AdminAsync();
        var dup = await fx.CreateRole(admin, "Viewer");
        Assert.Equal(200, dup.Code);
        Assert.True(dup.Has("A role with this name already exists."));
        var empty = await fx.CreateRole(admin, "");
        Assert.True(empty.Has("Role name is required."));
    }

    [Fact]
    public async Task System_role_page_is_read_only_and_roles_list_shows_seeded_roles()
    {
        var admin = await fx.AdminAsync();
        var list = await admin.Get("/Roles");
        foreach (var r in new[] { "Administrator", "Purchasing", "Sales", "Warehouse", "Finance", "Viewer" })
            Assert.True(list.Has(r));
        var id = await fx.RoleId("Administrator");
        var page = await admin.Get($"/Roles/Edit/{id}");
        Assert.True(page.Has("System role."));
        Assert.False(page.Has(">Save<"));
    }

    // ---------- User administration ----------
    [Fact]
    public async Task User_create_validation_messages()
    {
        var admin = await fx.AdminAsync();
        var viewer = (await fx.RoleId("Viewer")).ToString();

        var noRole = await admin.Post("/Users/Create", new[] { ("UserName", "val1"), ("FullName", "V"), ("Email", "val1@erp.test"), ("Password", ServerFixture.InitialPassword), ("ConfirmPassword", ServerFixture.InitialPassword) });
        Assert.True(noRole.Has("Select at least one role."));

        var mismatch = await admin.Post("/Users/Create", new[] { ("UserName", "val1"), ("FullName", "V"), ("Email", "val1@erp.test"), ("Password", ServerFixture.InitialPassword), ("ConfirmPassword", "Different#Pass1"), ("SelectedRoleIds", viewer) });
        Assert.True(mismatch.Has("The passwords do not match."));

        var badName = await admin.Post("/Users/Create", new[] { ("UserName", "bad name!"), ("FullName", "V"), ("Email", "val1@erp.test"), ("Password", ServerFixture.InitialPassword), ("ConfirmPassword", ServerFixture.InitialPassword), ("SelectedRoleIds", viewer) });
        Assert.True(badName.Has("Username may contain letters"));

        var noPwd = await admin.Post("/Users/Create", new[] { ("UserName", "val1"), ("FullName", "V"), ("Email", "val1@erp.test"), ("SelectedRoleIds", viewer) });
        Assert.True(noPwd.Has("Initial password is required."));

        var badEmail = await admin.Post("/Users/Create", new[] { ("UserName", "val1"), ("FullName", "V"), ("Email", "not-an-email"), ("Password", ServerFixture.InitialPassword), ("ConfirmPassword", ServerFixture.InitialPassword), ("SelectedRoleIds", viewer) });
        Assert.True(badEmail.Has("Enter a valid email address."));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetUsers where NormalizedUserName='VAL1'"));
    }

    [Fact]
    public async Task User_create_records_audit_forces_password_change_and_edit_keeps_username()
    {
        var admin = await fx.AdminAsync();
        Assert.Equal(302, (await fx.CreateUser(admin, "edit_me", ServerFixture.InitialPassword, "Viewer")).Code);
        Assert.Equal("admin", await fx.Scalar<string>("select CreatedBy from AspNetUsers where NormalizedUserName='EDIT_ME'"));
        Assert.True(await fx.Scalar<bool>("select MustChangePassword from AspNetUsers where NormalizedUserName='EDIT_ME'"));

        var edit = await fx.EditUser(admin, "edit_me", fullName: "Renamed Person", userNameOverride: "hacker");
        Assert.Equal(302, edit.Code);
        Assert.Equal("Renamed Person", await fx.Scalar<string>("select FullName from AspNetUsers where Id=@i", ("@i", await fx.UserId("edit_me"))));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetUsers where NormalizedUserName='HACKER'"));
        Assert.Equal("admin", await fx.Scalar<string>("select UpdatedBy from AspNetUsers where NormalizedUserName='EDIT_ME'"));
    }

    [Fact]
    public async Task User_edit_with_stale_concurrency_stamp_is_rejected()
    {
        var admin = await fx.AdminAsync();
        await fx.EnsureUserAsync("stale_user", "Viewer");
        var r = await fx.EditUser(admin, "stale_user", fullName: "X", stamp: Guid.NewGuid().ToString());
        Assert.Equal(200, r.Code);
        Assert.True(r.Has("changed by someone else"));
    }

    [Fact]
    public async Task User_list_search_and_unknown_user_404()
    {
        var admin = await fx.AdminAsync();
        await fx.EnsureUserAsync("searchable_one", "Viewer");
        var hit = await admin.Get("/Users?search=searchable_one");
        Assert.True(hit.Has("searchable_one"));
        var miss = await admin.Get("/Users?search=zzzz_nomatch");
        Assert.True(miss.Has("No users match"));
        Assert.Equal(404, (await admin.Get("/Users/Edit/999999")).Code);
        Assert.Equal(404, (await admin.Get("/Users/ResetPassword/999999")).Code);
    }

    [Fact]
    public async Task Reset_password_validates_policy_and_clears_lockout()
    {
        await fx.EnsureUserAsync("reset_lock", "Viewer");
        var b = new Browser();
        for (var i = 0; i < 5; i++) await b.Login("reset_lock", "Wrong#Password1");
        var admin = await fx.AdminAsync();
        var id = await fx.UserId("reset_lock");
        var weak = await admin.Post($"/Users/ResetPassword/{id}", new[] { ("NewPassword", "weak"), ("ConfirmPassword", "weak") });
        Assert.Equal(200, weak.Code);
        Assert.True(weak.Has("Password must be at least 10 characters."));
        Assert.Equal(302, (await admin.Post($"/Users/ResetPassword/{id}", new[] { ("NewPassword", "Reset#Pass12345"), ("ConfirmPassword", "Reset#Pass12345") })).Code);
        Assert.Equal(302, (await new Browser().Login("reset_lock", "Reset#Pass12345")).Code);
    }

    // ---------- Sign-in behaviour ----------
    [Fact]
    public async Task Login_is_case_insensitive_validates_input_and_header_shows_full_name_and_signout_works()
    {
        var empty = await new Browser().Login("", "");
        Assert.True(empty.Has("Username is required."));
        Assert.True(empty.Has("Password is required."));

        await fx.EnsureUserAsync("header_user", "Viewer");
        var b = new Browser();
        Assert.Equal(302, (await b.Login("HEADER_USER", ServerFixture.UserPassword)).Code);
        var home = await b.Get("/");
        Assert.True(home.Has("Full header_user"), "header should show full name");
        Assert.True(home.Has("Sign out"));
        Assert.True(home.Has("Change password"));

        var logout = await b.Logout();
        Assert.Equal(302, logout.Code);
        Assert.StartsWith("/Account/Login", logout.Location);
        Assert.StartsWith("/Account/Login", (await b.Get("/")).Location);
    }

    [Fact]
    public async Task Anonymous_access_rules_login_denied_and_error_pages_open_everything_else_protected()
    {
        var b = new Browser();
        foreach (var url in new[] { "/", "/Items", "/Customers", "/Users", "/Roles", "/Account/ChangePassword", "/Users/Create", "/Home/Privacy" })
        {
            var p = await b.Get(url);
            Assert.Equal(302, p.Code);
            Assert.StartsWith("/Account/Login", p.Location);
        }
        Assert.Equal(200, (await b.Get("/Account/Login")).Code);
        Assert.Equal(403, (await b.Get("/Account/AccessDenied")).Code);
        Assert.Equal(200, (await b.Get("/Home/Error")).Code);
        Assert.Contains((await b.Get("/does-not-exist")).Code, new[] { 302, 404 });
    }

    [Fact]
    public async Task Forced_password_change_flow_keeps_user_confined_and_honours_ReturnUrl()
    {
        var admin = await fx.AdminAsync();
        Assert.Equal(302, (await fx.CreateUser(admin, "forced1", ServerFixture.InitialPassword, "Viewer")).Code);
        var b = new Browser();
        var login = await b.Login("forced1", ServerFixture.InitialPassword, "/Items");
        Assert.Equal(302, login.Code);
        Assert.StartsWith("/Account/ChangePassword", login.Location);
        Assert.Contains("returnUrl=%2FItems", login.Location, StringComparison.OrdinalIgnoreCase);

        var page = await b.Get(login.Location!);
        Assert.Equal(200, page.Code);
        Assert.False(page.Has(">Master Data<"));
        Assert.StartsWith("/Account/ChangePassword", (await b.Get("/Customers")).Location);
        Assert.StartsWith("/Account/ChangePassword", (await b.Get("/Users")).Location);
        var blockedPost = await b.Post("/Customers/Create", new[] { ("Code", "F1"), ("Name", "x") }, tokenPage: "/Account/ChangePassword");
        Assert.Equal(302, blockedPost.Code);

        var done = await b.ChangePassword(ServerFixture.InitialPassword, ServerFixture.UserPassword, returnUrl: "/Items");
        Assert.Equal(302, done.Code);
        Assert.Equal("/Items", done.Location);
        Assert.Equal(200, (await b.Get("/Items")).Code);
        Assert.False(await fx.Scalar<bool>("select MustChangePassword from AspNetUsers where NormalizedUserName='FORCED1'"));
    }

    [Fact]
    public async Task Forced_change_with_external_ReturnUrl_goes_home()
    {
        var admin = await fx.AdminAsync();
        Assert.Equal(302, (await fx.CreateUser(admin, "forced2", ServerFixture.InitialPassword, "Viewer")).Code);
        var b = new Browser();
        await b.Login("forced2", ServerFixture.InitialPassword);
        var done = await b.ChangePassword(ServerFixture.InitialPassword, ServerFixture.UserPassword, returnUrl: "https://evil.example");
        Assert.Equal("/", done.Location);
    }

    [Fact]
    public async Task ID07_Change_own_password_error_cases_and_success()
    {
        var b = await fx.LoginAsync("pw_user", "Viewer");
        var wrong = await b.ChangePassword("Wrong#Current1", "Another#Pass123");
        Assert.True(wrong.Has("Current password is incorrect."));
        var mismatch = await b.ChangePassword(ServerFixture.UserPassword, "Another#Pass123", "Other#Pass1234");
        Assert.True(mismatch.Has("The passwords do not match."));
        var same = await b.ChangePassword(ServerFixture.UserPassword, ServerFixture.UserPassword);
        Assert.True(same.Has("must be different"));

        var ok = await b.ChangePassword(ServerFixture.UserPassword, "Another#Pass123");
        Assert.Equal(302, ok.Code);
        Assert.Equal(200, (await b.Get("/Items")).Code); // stays signed in
        Assert.True((await new Browser().Login("pw_user", ServerFixture.UserPassword)).Has("Invalid username or password."));
        Assert.Equal(302, (await new Browser().Login("pw_user", "Another#Pass123")).Code);
    }

    // ---------- Authorization on admin pages ----------
    [Fact]
    public async Task Non_admin_cannot_mutate_users_or_roles()
    {
        var v = await fx.LoginAsync("sec_viewer", "Viewer");
        var src = "/Account/ChangePassword";
        Assert.Equal(403, (await v.Post("/Users/Create", new[] { new KeyValuePair<string, string>("UserName", "evil1") }, tokenPage: src)).Code);
        Assert.Equal(403, (await v.Post("/Users/Unlock/1", Array.Empty<KeyValuePair<string, string>>(), tokenPage: src)).Code);
        Assert.Equal(403, (await v.Post("/Users/ResetPassword/1", new[] { new KeyValuePair<string, string>("NewPassword", "Evil#Pass12345") }, tokenPage: src)).Code);
        Assert.Equal(403, (await v.Post("/Users/Edit/1", new[] { new KeyValuePair<string, string>("FullName", "x") }, tokenPage: src)).Code);
        Assert.Equal(403, (await v.Post("/Roles/Create", new[] { new KeyValuePair<string, string>("Name", "EvilRole") }, tokenPage: src)).Code);
        Assert.Equal(403, (await v.Post("/Roles/Delete/1", Array.Empty<KeyValuePair<string, string>>(), tokenPage: src)).Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetUsers where NormalizedUserName='EVIL1'"));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from AspNetRoles where Name='EvilRole'"));
    }

    // ---------- ID-15 security event logging ----------
    [Fact]
    public async Task ID15_Security_events_are_logged()
    {
        await fx.EnsureUserAsync("log_user", "Viewer");
        var admin = await fx.AdminAsync();
        await new Browser().Login("log_user", "Wrong#Password1");
        await new Browser().Login("log_user", ServerFixture.UserPassword);
        for (var i = 0; i < 5; i++) await new Browser().Login("log_user", "Wrong#Password1");
        await new Browser().Login("log_user", ServerFixture.UserPassword);
        var id = await fx.UserId("log_user");
        await admin.Post($"/Users/ResetPassword/{id}", new[] { ("NewPassword", "Reset#Pass12345"), ("ConfirmPassword", "Reset#Pass12345") });
        await fx.CreateRole(admin, "LogRole", "Sales.View");
        await Task.Delay(1000);

        Assert.True(fx.LogContains("Sign-in failed for 'log_user'"), "failed sign-in not logged");
        Assert.True(fx.LogContains("User 'log_user' signed in"), "successful sign-in not logged");
        Assert.True(fx.LogContains("account is locked out"), "lockout not logged");
        Assert.True(fx.LogContains("Password for 'log_user' reset by 'admin'"), "password reset not logged");
        Assert.True(fx.LogContains("User 'log_user' created by 'admin'"), "user creation not logged");
        Assert.True(fx.LogContains("Role 'LogRole' created by 'admin'"), "role creation not logged");
        Assert.False(fx.LogContains(ServerFixture.UserPassword), "password leaked to log");
        Assert.False(fx.LogContains("Reset#Pass12345"), "password leaked to log");
    }
}

