using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;
using Tabormat.Api.Mcp;
using Tabormat.Shared;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// How an answer is written for a key of the REST API without the sensitive data: the JSON of the API, only
/// <list type="bullet">
/// <item>without the properties marked <see cref="SensitiveDataAttribute"/>, whose names the object then lists in <see cref="HiddenFieldsProperty"/>, so a program tells "not allowed to see" from "not filled in";</item>
/// <item>with the birth numbers typed into free texts masked and without invisible characters, which would split such a number (<see cref="McpText.Clean"/>, the rules of the AI assistant), except in identifiers (<see cref="IsIdentifier"/>), where ten digits are just ten digits.</item>
/// </list>
/// It is one place under every controller, so no endpoint has to remember it; a new sensitive property only needs its mark.
/// </summary>
public sealed class ApiKeyRedaction
{
    /// <summary>The property added to an object that had something left out: the names of what is missing.</summary>
    public const string HiddenFieldsProperty = "hiddenFields";

    private static readonly string[] IdentifierSuffixes = ["InvoiceNumber", "VariableSymbol", "BankAccount", "IBAN", "ICO", "DIC", "Url"];

    /// <summary>The formatter of the redacted answers, one for the application (the options cache what they learn about the types).</summary>
    public IOutputFormatter Formatter { get; }

    public ApiKeyRedaction(IOptions<JsonOptions> options) => Formatter = new SystemTextJsonOutputFormatter(CreateOptions(options.Value.JsonSerializerOptions));

    /// <summary>A string property that names something and is no text: an invoice, a symbol of a payment, an account, a tax number, an address of a page.</summary>
    internal static bool IsIdentifier(string propertyName) => IdentifierSuffixes.Any(suffix => propertyName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    internal static JsonSerializerOptions CreateOptions(JsonSerializerOptions source)
    {
        var options = new JsonSerializerOptions(source)
        {
            // The encoder of the JSON of the API (the default of MVC): Czech letters are written as letters.
            Encoder = source.Encoder ?? JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Insert(0, new MaskedStringConverter());
        options.TypeInfoResolver = (source.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(Redact);
        return options;
    }

    private static void Redact(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        var hidden = new List<(string Name, Func<object, bool> IsHidden)>();
        foreach (var property in type.Properties)
        {
            if (property.AttributeProvider is MemberInfo member)
            {
                if (property.PropertyType == typeof(string) && IsIdentifier(member.Name))
                {
                    property.CustomConverter = VerbatimStringConverter.Instance;
                }

                if (member.GetCustomAttribute<SensitiveDataAttribute>() is { } sensitive)
                {
                    var isHidden = IsHidden(type.Type, sensitive);
                    property.ShouldSerialize = (owner, _) => !isHidden(owner);
                    hidden.Add((property.Name, isHidden));
                }
            }
        }

        if (hidden.Count == 0)
        {
            return;
        }

        var names = type.CreateJsonPropertyInfo(typeof(List<string>), HiddenFieldsProperty);
        names.Get = owner => hidden.Where(field => field.IsHidden(owner)).Select(field => field.Name).ToList();
        names.ShouldSerialize = (_, value) => value is List<string> { Count: > 0 };
        type.Properties.Add(names);
    }

    private static Func<object, bool> IsHidden(Type type, SensitiveDataAttribute sensitive)
    {
        if (sensitive.When is not { } condition)
        {
            return static _ => true;
        }

        var property = type.GetProperty(condition) is { } found && found.PropertyType == typeof(bool)
            ? found
            : throw new InvalidOperationException($"{type.Name} has no boolean property {condition} that says whether its value is sensitive.");
        return owner => (bool)property.GetValue(owner)!;
    }

    private sealed class MaskedStringConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(McpText.Clean(value));
    }

    private sealed class VerbatimStringConverter : JsonConverter<string>
    {
        public static readonly VerbatimStringConverter Instance = new();

        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }
}

/// <summary>
/// Writes every answer to a key without the sensitive data with <see cref="ApiKeyRedaction"/>. It fails closed: a kind of result it does not know how to redact is replaced by an error, not passed on. A file
/// passes, because an endpoint whose file is sensitive is closed to such a key (<see cref="ApiKeySensitiveAttribute"/>).
/// </summary>
public sealed class ApiKeyRedactionFilter(ApiKeyRedaction redaction, ILogger<ApiKeyRedactionFilter> logger) : IAlwaysRunResultFilter
{
    public const string UnknownResultError = "Odpověď nelze klíči API bez citlivých údajů vydat.";

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!ApiKeyAuth.HidesSensitiveData(context.HttpContext.User))
        {
            return;
        }

        switch (context.Result)
        {
            case ObjectResult result:
                Redact(result);
                break;
            case FileResult or StatusCodeResult or EmptyResult or ForbidResult or ChallengeResult:
                break;
            default:
                logger.LogError("{Action} answered an API key with {Result}, which is not redacted.", context.ActionDescriptor.DisplayName, context.Result.GetType().Name);
                var refusal = new ObjectResult(new { error = UnknownResultError }) { StatusCode = StatusCodes.Status500InternalServerError };
                Redact(refusal);
                context.Result = refusal;
                break;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private void Redact(ObjectResult result)
    {
        result.Formatters.Clear();
        result.Formatters.Add(redaction.Formatter);
    }
}
