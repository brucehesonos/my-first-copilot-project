using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Localization;

namespace Erp.Web.Localization;

/// <summary>View helper: <c>@L["Save"]</c>, <c>@L["Posted {0}", number]</c>, <c>@L.Enum(status)</c>, <c>@L.Translate(message)</c>.</summary>
public interface ILoc
{
    string this[string text] { get; }
    string this[string text, params object?[] args] { get; }
    string Translate(string? message);
    string Enum(Enum? value);
    /// <summary>Current language code for the html lang attribute (en, zh-CN, ja).</summary>
    string Lang { get; }
    I18n.Language Current { get; }
}

public sealed class Loc : ILoc
{
    public string this[string text] => I18n.T(text);
    public string this[string text, params object?[] args] => I18n.T(text, args);
    public string Translate(string? message) => I18n.Translate(message);

    public string Enum(Enum? value)
    {
        if (value is null) return "";
        var name = value.ToString();
        var display = value.GetType().GetField(name)?.GetCustomAttribute<DisplayAttribute>()?.GetName();
        return I18n.T(display ?? Humanize(name));
    }

    public string Lang => Current.Code;

    public I18n.Language Current
    {
        get
        {
            var culture = System.Globalization.CultureInfo.CurrentUICulture;
            return I18n.Languages.FirstOrDefault(l => string.Equals(l.Code, culture.Name, StringComparison.OrdinalIgnoreCase))
                ?? I18n.Languages.FirstOrDefault(l => string.Equals(l.Code, culture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase))
                ?? I18n.Languages[0];
        }
    }

    private static string Humanize(string name)
    {
        var spaced = Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");
        return spaced.Length < 2 ? spaced : spaced[0] + spaced[1..].ToLowerInvariant();
    }
}

/// <summary>Backs data-annotation labels, enum display names and validation messages with the same catalog.</summary>
public sealed class LocLocalizerFactory : IStringLocalizerFactory
{
    public IStringLocalizer Create(Type resourceSource) => new LocLocalizer();
    public IStringLocalizer Create(string baseName, string location) => new LocLocalizer();

    private sealed class LocLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, I18n.T(name), resourceNotFound: false);
        public LocalizedString this[string name, params object[] arguments] => new(name, I18n.T(name, arguments), resourceNotFound: false);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}

/// <summary>Gives attributes that rely on the framework's built-in English messages an explicit message, so they can be translated.</summary>
public sealed class LocValidationAttributeAdapterProvider : IValidationAttributeAdapterProvider
{
    private readonly ValidationAttributeAdapterProvider _inner = new();

    public IAttributeAdapter? GetAttributeAdapter(ValidationAttribute attribute, IStringLocalizer? stringLocalizer)
    {
        if (attribute.ErrorMessage is null && attribute.ErrorMessageResourceName is null)
        {
            attribute.ErrorMessage = attribute switch
            {
                RequiredAttribute => "The {0} field is required.",
                StringLengthAttribute s when s.MinimumLength > 0 => "The field {0} must be a string with a minimum length of {2} and a maximum length of {1}.",
                StringLengthAttribute => "The field {0} must be a string with a maximum length of {1}.",
                RangeAttribute => "The field {0} must be between {1} and {2}.",
                EmailAddressAttribute => "The {0} field is not a valid e-mail address.",
                MaxLengthAttribute => "The field {0} must be a string or array type with a maximum length of '{1}'.",
                MinLengthAttribute => "The field {0} must be a string or array type with a minimum length of '{1}'.",
                CompareAttribute => "'{0}' and '{1}' do not match.",
                RegularExpressionAttribute => "The field {0} must match the regular expression '{1}'.",
                _ => null,
            };
        }
        return _inner.GetAttributeAdapter(attribute, stringLocalizer);
    }
}

/// <summary>Translates the text rendered by validation-message and validation-summary tag helpers (covers custom messages too).</summary>
[HtmlTargetElement("span", Attributes = "asp-validation-for", TagStructure = TagStructure.Unspecified)]
public sealed class LocValidationMessageTagHelper : TagHelper
{
    public override int Order => 1000;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (I18n.IsEnglish) return;
        var text = output.Content.GetContent();
        if (string.IsNullOrWhiteSpace(text)) return;
        output.Content.SetContent(I18n.Translate(WebUtility.HtmlDecode(text)));
    }
}

[HtmlTargetElement("div", Attributes = "asp-validation-summary")]
public sealed class LocValidationSummaryTagHelper : TagHelper
{
    private static readonly Regex Item = new("<li>(.*?)</li>", RegexOptions.Singleline | RegexOptions.Compiled);
    public override int Order => 1000;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (I18n.IsEnglish) return;
        var html = output.PostContent.GetContent();
        if (string.IsNullOrEmpty(html)) return;
        output.PostContent.SetHtmlContent(Item.Replace(html, m =>
            "<li>" + WebUtility.HtmlEncode(I18n.Translate(WebUtility.HtmlDecode(m.Groups[1].Value))) + "</li>"));
    }
}
