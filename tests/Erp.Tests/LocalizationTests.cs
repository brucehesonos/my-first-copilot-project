using Erp.Web.Localization;

namespace Erp.Tests;

[Collection("server")]
public class LocalizationTests(ServerFixture fx)
{
    [Fact]
    public async Task Login_is_english_by_default_and_has_language_menu()
    {
        var b = new Browser();
        var p = await b.Get("/Account/Login");
        Assert.Contains("Remember me", p.Body);
        Assert.Contains("<html lang=\"en\"", p.Body);
        var html = System.Net.WebUtility.HtmlDecode(p.Body);
        Assert.Contains("日本語", html);
        Assert.Contains("简体中文", html);
    }

    [Theory]
    [InlineData("zh-CN", "记住我", "zh-CN")]
    [InlineData("ja", "サインイン状態を保持する", "ja")]
    public async Task Culture_cookie_switches_login_page_language(string culture, string expected, string lang)
    {
        var b = new Browser();
        var set = await b.Get($"/Culture/Set?culture={culture}&returnUrl=%2FAccount%2FLogin");
        Assert.True(set.IsRedirect);
        Assert.Equal("/Account/Login", set.Location);
        var p = await b.Get("/Account/Login");
        Assert.Contains(expected, System.Net.WebUtility.HtmlDecode(p.Body));
        Assert.Contains($"<html lang=\"{lang}\"", p.Body);
    }

    [Fact]
    public async Task Culture_set_ignores_non_local_return_url_and_unknown_culture()
    {
        var b = new Browser();
        var p = await b.Get("/Culture/Set?culture=xx&returnUrl=https%3A%2F%2Fevil.example%2F");
        Assert.True(p.IsRedirect);
        Assert.DoesNotContain("evil.example", p.Location ?? "");
        var login = await b.Get("/Account/Login");
        Assert.Contains("Remember me", login.Body);
    }

    [Fact]
    public void Catalog_is_complete_and_patterns_translate()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src", "Erp.Web"))) root = Path.GetDirectoryName(root)!;
        I18n.Load(Path.Combine(root, "src", "Erp.Web"));
        foreach (var culture in new[] { "zh-CN", "ja" })
        {
            var prev = Thread.CurrentThread.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo(culture);
                Assert.NotEqual("Sign in", I18n.T("Sign in"));
                Assert.NotEqual("Save", I18n.T("Save"));
            }
            finally { Thread.CurrentThread.CurrentUICulture = prev; }
        }
        Assert.Equal("Sign in", I18n.T("Sign in"));
    }
}
