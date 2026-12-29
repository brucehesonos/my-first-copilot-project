using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Erp.Tests;

public record Page(HttpStatusCode Status, string? Location, string Body)
{
    public int Code => (int)Status;
    public bool IsRedirect => Code is >= 300 and < 400;
    public bool Has(string text) => Body.Contains(text, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Cookie-keeping HTTP client that never follows redirects automatically.</summary>
public class Browser
{
    private readonly HttpClient _http;
    public const string Base = ServerFixture.BaseUrl;

    public Browser()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true, CookieContainer = new CookieContainer() };
        _http = new HttpClient(handler) { BaseAddress = new Uri(Base), Timeout = TimeSpan.FromSeconds(60) };
    }

    private static async Task<Page> ToPage(HttpResponseMessage r)
    {
        var loc = r.Headers.Location?.OriginalString;
        if (loc is not null && loc.StartsWith(Base + "/", StringComparison.OrdinalIgnoreCase)) loc = loc[Base.Length..];
        return new(r.StatusCode, loc, await r.Content.ReadAsStringAsync());
    }

    public async Task<Page> Get(string path) => await ToPage(await _http.GetAsync(path));

    /// <summary>GET following local redirects (max 6).</summary>
    public async Task<Page> GetFollow(string path)
    {
        var page = await Get(path);
        for (var i = 0; i < 6 && page.IsRedirect && page.Location is not null; i++)
            page = await Get(page.Location);
        return page;
    }

    public async Task<Page> Follow(Page page)
    {
        for (var i = 0; i < 6 && page.IsRedirect && page.Location is not null; i++)
            page = await Get(page.Location);
        return page;
    }

    public static string? Token(string html)
    {
        var m = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>POSTs a form; fetches an anti-forgery token from <paramref name="tokenPage"/> (default: same URL) unless withToken is false.</summary>
    public async Task<Page> Post(string path, IEnumerable<KeyValuePair<string, string>> fields, bool withToken = true, string? tokenPage = null)
    {
        var list = fields.ToList();
        if (withToken)
        {
            var src = await GetFollow(tokenPage ?? path);
            var token = Token(src.Body) ?? throw new InvalidOperationException($"No anti-forgery token found on {tokenPage ?? path} (status {src.Code}).");
            list.Add(new("__RequestVerificationToken", token));
        }
        return await ToPage(await _http.PostAsync(path, new FormUrlEncodedContent(list)));
    }

    public Task<Page> Post(string path, (string, string)[] fields, string tokenPage) =>
        Post(path, fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)), tokenPage: tokenPage);

    public Task<Page> Post(string path, params (string, string)[] fields) =>
        Post(path, fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)));

    public async Task<Page> Login(string user, string password, string? returnUrl = null, bool rememberMe = false)
    {
        var url = "/Account/Login" + (returnUrl is null ? "" : "?ReturnUrl=" + Uri.EscapeDataString(returnUrl));
        var fields = new List<KeyValuePair<string, string>> { new("UserName", user), new("Password", password), new("ReturnUrl", returnUrl ?? "") };
        if (rememberMe) fields.Add(new("RememberMe", "true"));
        return await Post(url, fields, tokenPage: url);
    }

    public Task<Page> PostEmpty(string path, string? tokenPage = null) =>
        Post(path, Array.Empty<KeyValuePair<string, string>>(), tokenPage: tokenPage);

    public Task<Page> PostNoToken(string path, params (string, string)[] fields) =>
        Post(path, fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)), withToken: false);

    public Task<Page> Logout() => Post("/Account/Logout", Array.Empty<KeyValuePair<string, string>>(), tokenPage: "/Account/ChangePassword");

    public Task<Page> ChangePassword(string current, string next, string? confirm = null, string? returnUrl = null) =>
        Post("/Account/ChangePassword", new List<KeyValuePair<string, string>>
        {
            new("CurrentPassword", current), new("NewPassword", next), new("ConfirmPassword", confirm ?? next), new("ReturnUrl", returnUrl ?? ""),
        });
}

[CollectionDefinition("server")]
public class ServerCollection : ICollectionFixture<ServerFixture> { }

/// <summary>Launches Erp.Web against a throw-away database (ErpDb_Test) and drops it at the end.</summary>
public class ServerFixture : IAsyncLifetime
{
    public const string BaseUrl = "http://localhost:5200";
    public const string DbName = "ErpDb_Test";
    public const string SeedPassword = "ChangeMe#12345";
    public const string AdminPassword = "Admin#Strong12345";
    public const string InitialPassword = "Initial#Pass123";
    public const string UserPassword = "Final#Pass12345";

    private const string MasterConn = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True";
    public static readonly string TestConn = $"Server=localhost;Database={DbName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

    private Process? _server;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentDictionary<string, Lazy<Task>> _users = new();

    // Observations recorded from the pristine seeded state (before the admin changes the password).
    public Page? SeedLogin, SeedHomeWhileForced, SeedItemsWhileForced, SeedUsersWhileForced, SeedChangePasswordPage;

    public string Log => string.Join("\n", _log);

    public async Task InitializeAsync()
    {
        await DropDatabaseAsync();
        var root = FindRoot();
        var webDir = Path.Combine(root, "src", "Erp.Web");
        var dll = Path.Combine(webDir, "bin", "Debug", "net9.0", "Erp.Web.dll");
        if (!File.Exists(dll)) throw new FileNotFoundException("Build Erp.Web first", dll);

        var psi = new ProcessStartInfo("dotnet", $"\"{dll}\"")
        {
            WorkingDirectory = webDir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        psi.Environment["ASPNETCORE_URLS"] = BaseUrl;
        psi.Environment["ConnectionStrings__ErpDb"] = TestConn;
        _server = Process.Start(psi)!;
        _server.OutputDataReceived += (_, e) => { if (e.Data is not null) _log.Enqueue(e.Data); };
        _server.ErrorDataReceived += (_, e) => { if (e.Data is not null) _log.Enqueue(e.Data); };
        _server.BeginOutputReadLine();
        _server.BeginErrorReadLine();

        var probe = new Browser();
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (true)
        {
            if (_server.HasExited) throw new InvalidOperationException("Server exited early:\n" + Log);
            try { if ((await probe.Get("/Account/Login")).Code == 200) break; } catch (HttpRequestException) { }
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Server did not start:\n" + Log);
            await Task.Delay(500);
        }

        await RecordSeedStateAndChangeAdminPasswordAsync();
    }

    private async Task RecordSeedStateAndChangeAdminPasswordAsync()
    {
        var b = new Browser();
        SeedLogin = await b.Login("admin", SeedPassword);
        SeedHomeWhileForced = await b.Get("/");
        SeedItemsWhileForced = await b.Get("/Items");
        SeedUsersWhileForced = await b.Get("/Users");
        SeedChangePasswordPage = await b.Get("/Account/ChangePassword");
        var change = await b.ChangePassword(SeedPassword, AdminPassword);
        if (!change.IsRedirect) throw new InvalidOperationException("Could not change seeded admin password: " + change.Body[..Math.Min(500, change.Body.Length)]);
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_server is { HasExited: false }) { _server.Kill(entireProcessTree: true); _server.WaitForExit(10000); }
        }
        finally
        {
            await DropDatabaseAsync();
        }
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Erp.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Erp.sln not found");
    }

    private static async Task DropDatabaseAsync()
    {
        SqlConnection.ClearAllPools();
        await using var c = new SqlConnection(MasterConn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"IF DB_ID('{DbName}') IS NOT NULL BEGIN ALTER DATABASE [{DbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DbName}]; END";
        await cmd.ExecuteNonQueryAsync();
    }

    // ---- SQL helpers ----
    public async Task<T?> Scalar<T>(string sql, params (string, object?)[] p)
    {
        await using var c = new SqlConnection(TestConn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var r = await cmd.ExecuteScalarAsync();
        return r is null or DBNull ? default : (T)Convert.ChangeType(r, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }

    public async Task Exec(string sql, params (string, object?)[] p)
    {
        await using var c = new SqlConnection(TestConn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<int> UserId(string userName) => await Scalar<int>("select Id from AspNetUsers where NormalizedUserName=@n", ("@n", userName.ToUpperInvariant()));
    public async Task<int> RoleId(string role) => await Scalar<int>("select Id from AspNetRoles where Name=@n", ("@n", role));
    public async Task<List<string>> RolePermissions(string role)
    {
        var list = new List<string>();
        await using var c = new SqlConnection(TestConn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "select rc.ClaimValue from AspNetRoleClaims rc join AspNetRoles r on r.Id=rc.RoleId where r.Name=@n and rc.ClaimType='permission' order by 1";
        cmd.Parameters.AddWithValue("@n", role);
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync()) list.Add(rd.GetString(0));
        return list;
    }

    // ---- Scenario helpers ----
    public async Task<Browser> AdminAsync()
    {
        var b = new Browser();
        var r = await b.Login("admin", AdminPassword);
        if (!r.IsRedirect) throw new InvalidOperationException("Admin login failed: " + r.Body);
        return b;
    }

    public async Task<Page> CreateRole(Browser admin, string name, params string[] permissions)
    {
        var fields = new List<KeyValuePair<string, string>> { new("Name", name), new("Description", name + " role") };
        fields.AddRange(permissions.Select(p => new KeyValuePair<string, string>("Permissions", p)));
        return await admin.Post("/Roles/Create", fields);
    }

    public async Task<Page> CreateUser(Browser admin, string user, string password, params string[] roles)
    {
        var fields = new List<KeyValuePair<string, string>>
        {
            new("UserName", user), new("FullName", "Full " + user), new("Email", user + "@erp.test"),
            new("Password", password), new("ConfirmPassword", password),
        };
        foreach (var r in roles) fields.Add(new("SelectedRoleIds", (await RoleId(r)).ToString()));
        return await admin.Post("/Users/Create", fields);
    }

    /// <summary>Creates the user once (via the admin UI) and completes the forced first password change.</summary>
    public Task EnsureUserAsync(string user, params string[] roles) =>
        _users.GetOrAdd(user, _ => new Lazy<Task>(async () =>
        {
            var admin = await AdminAsync();
            var created = await CreateUser(admin, user, InitialPassword, roles);
            if (!created.IsRedirect) throw new InvalidOperationException($"Create {user} failed: {created.Body}");
            var b = new Browser();
            var login = await b.Login(user, InitialPassword);
            if (!login.IsRedirect) throw new InvalidOperationException($"First login {user} failed");
            var change = await b.ChangePassword(InitialPassword, UserPassword);
            if (!change.IsRedirect) throw new InvalidOperationException($"Change password {user} failed: {change.Body}");
        })).Value;

    public async Task<Browser> LoginAsync(string user, params string[] roles)
    {
        await EnsureUserAsync(user, roles);
        var b = new Browser();
        var r = await b.Login(user, UserPassword);
        if (!r.IsRedirect) throw new InvalidOperationException($"Login {user} failed: {r.Body}");
        return b;
    }

    /// <summary>Posts the Users/Edit form for a user, keeping current values unless overridden.</summary>
    public async Task<Page> EditUser(Browser admin, string user, bool? active = null, string[]? roles = null, string? fullName = null, string? email = null, string? stamp = null, string? userNameOverride = null)
    {
        var id = await UserId(user);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("UserName", userNameOverride ?? user),
            new("FullName", fullName ?? await Scalar<string>("select FullName from AspNetUsers where Id=@i", ("@i", id)) ?? ""),
            new("Email", email ?? await Scalar<string>("select Email from AspNetUsers where Id=@i", ("@i", id)) ?? ""),
            new("ConcurrencyStamp", stamp ?? await Scalar<string>("select ConcurrencyStamp from AspNetUsers where Id=@i", ("@i", id)) ?? ""),
        };
        var isActive = active ?? await Scalar<bool>("select IsActive from AspNetUsers where Id=@i", ("@i", id));
        fields.Add(new("IsActive", isActive ? "true" : "false"));
        if (roles is null)
            foreach (var rid in await RoleIdsOf(id)) fields.Add(new("SelectedRoleIds", rid.ToString()));
        else
            foreach (var r in roles) fields.Add(new("SelectedRoleIds", (await RoleId(r)).ToString()));
        return await admin.Post($"/Users/Edit/{id}", fields, tokenPage: $"/Users/Edit/{id}");
    }

    private async Task<List<int>> RoleIdsOf(int userId)
    {
        var list = new List<int>();
        await using var c = new SqlConnection(TestConn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "select RoleId from AspNetUserRoles where UserId=@u";
        cmd.Parameters.AddWithValue("@u", userId);
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync()) list.Add(rd.GetInt32(0));
        return list;
    }

    public async Task<Page> CreateCustomer(Browser b, string code, string name) =>
        await b.Post("/Customers/Create", new[]
        {
            ("Code", code), ("Name", name), ("IsActive", "true"), ("PaymentTermsDays", "30"), ("CreditLimit", "0"),
        });

    public bool LogContains(string text) => Log.Contains(text, StringComparison.OrdinalIgnoreCase);
}
