using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Persistence;
using Erp.Web.Security;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

Erp.Web.Localization.I18n.Load(builder.Environment.ContentRootPath);
builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory, Erp.Web.Localization.LocLocalizerFactory>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Mvc.DataAnnotations.IValidationAttributeAdapterProvider, Erp.Web.Localization.LocValidationAttributeAdapterProvider>();
builder.Services.AddSingleton<Erp.Web.Localization.ILoc, Erp.Web.Localization.Loc>();
builder.Services.AddControllersWithViews(o =>
    {
        o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
        var m = o.ModelBindingMessageProvider;
        m.SetAttemptedValueIsInvalidAccessor((v, f) => Erp.Web.Localization.I18n.T("The value '{0}' is not valid for {1}.", v, Erp.Web.Localization.I18n.T(f)));
        m.SetValueIsInvalidAccessor(v => Erp.Web.Localization.I18n.T("The value '{0}' is invalid.", v));
        m.SetValueMustBeANumberAccessor(f => Erp.Web.Localization.I18n.T("The field {0} must be a number.", Erp.Web.Localization.I18n.T(f)));
        m.SetValueMustNotBeNullAccessor(v => Erp.Web.Localization.I18n.T("The value '{0}' is invalid.", v));
    })
    .AddDataAnnotationsLocalization(o =>
        o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(Erp.Web.Localization.I18n)));
builder.Services.Configure<Microsoft.AspNetCore.Builder.RequestLocalizationOptions>(o =>
{
    var codes = Erp.Web.Localization.I18n.Languages.Select(l => l.Code).ToArray();
    o.SetDefaultCulture(Erp.Web.Localization.I18n.DefaultCulture).AddSupportedCultures(codes).AddSupportedUICultures(codes);
    o.RequestCultureProviders = [new Microsoft.AspNetCore.Localization.CookieRequestCultureProvider(), new Microsoft.AspNetCore.Localization.AcceptLanguageHeaderRequestCultureProvider()];
});
builder.Services.AddHttpContextAccessor();

// Under IIS the app-pool identity has no user profile, so keys would otherwise live in memory only and every
// recycle would invalidate login/antiforgery cookies. Persist them to a folder the app pool can write to.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (string.IsNullOrWhiteSpace(keysPath) && !builder.Environment.IsDevelopment())
    keysPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Erp", "keys");
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Erp");
if (!string.IsNullOrWhiteSpace(keysPath))
    dataProtection.PersistKeysToFileSystem(Directory.CreateDirectory(keysPath));
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddDbContext<ErpDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("ErpDb"), s => s.MigrationsAssembly("Erp.Infrastructure")));

builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(o =>
    {
        o.Password.RequiredLength = 10;
        o.Password.RequireUppercase = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireDigit = true;
        o.Password.RequireNonAlphanumeric = false;
        o.User.RequireUniqueEmail = true;
        o.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<ErpDbContext>()
    .AddDefaultTokenProviders()
    .AddErrorDescriber<AppIdentityErrorDescriber>();

builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero);
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    // Forbidden requests keep their 403 status (also for POSTs); the status-code page renders Access Denied.
    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

builder.Services.AddScoped<IUserContext, UserContext>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<Erp.Infrastructure.Inventory.StockService>();
builder.Services.AddScoped<InventoryAlertService>();
builder.Services.AddSingleton<Erp.Infrastructure.Purchasing.ApprovalPolicy>();
builder.Services.AddScoped<Erp.Infrastructure.Purchasing.PurchasingService>();
builder.Services.AddScoped<Erp.Infrastructure.Purchasing.PayablesService>();
builder.Services.AddScoped<Erp.Infrastructure.Purchasing.PurchasingReports>();
builder.Services.AddScoped<PurchasingAlertService>();
builder.Services.AddSingleton<Erp.Infrastructure.Sales.SalesPolicy>();
builder.Services.AddScoped<Erp.Infrastructure.Sales.ReservationService>();
builder.Services.AddScoped<Erp.Infrastructure.Sales.SalesService>();
builder.Services.AddScoped<Erp.Infrastructure.Sales.ShippingService>();
builder.Services.AddScoped<Erp.Infrastructure.Sales.ReceivablesService>();
builder.Services.AddScoped<Erp.Infrastructure.Sales.SalesReports>();
builder.Services.AddScoped<SalesAlertService>();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.ValueLengthLimit = 1024 * 1024);
builder.Services.Configure<MvcOptions>(o => o.MaxModelBindingCollectionSize = 2000);
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

using (var scope = app.Services.CreateScope())
{
    var sp = scope.ServiceProvider;
    if (app.Environment.IsDevelopment())
        await sp.GetRequiredService<ErpDbContext>().Database.MigrateAsync();
    await IdentitySeeder.SeedAsync(sp.GetRequiredService<UserManager<ApplicationUser>>(),
        sp.GetRequiredService<RoleManager<ApplicationRole>>(),
        app.Configuration["Seed:AdminPassword"], sp.GetRequiredService<ILogger<Program>>());
}

app.UseHttpsRedirection();
app.UseRequestLocalization();
app.UseStatusCodePagesWithReExecute("/Home/StatusPage", "?code={0}");
app.Use((ctx, next) =>
{
    if (ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodeReExecuteFeature>() is not null)
    {
        ctx.Request.Method = HttpMethods.Get;
        ctx.Request.ContentLength = null;
        ctx.Request.Body = Stream.Null;
    }
    return next();
});
app.UseRouting();

app.UseAuthentication();
app.UseMiddleware<UserContextMiddleware>();
app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();


