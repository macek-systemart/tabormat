using System.Collections;
using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Shared;

namespace Tabormat.Api.Mcp;

/// <summary>
/// Marks a tool that judges the addresses and the accounts in its own text itself (D-120, R1): <see cref="McpInputGuard"/> refuses only a birth number in such a tool and leaves
/// the rest to the tool, which answers it with a draft instead of an error (the reply of the mailbox).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class McpSoftTextGuardAttribute : Attribute;

/// <summary>
/// The text arguments of a call, found where the declared type of the tool says what each argument is. The JSON of the call is walked, not the objects the SDK builds from it, so
/// a string cannot be missed by a type that is not known; an argument or a property marked <see cref="McpVerbatimAttribute"/> (an identifier, a search text, an e-mail address that is
/// data and not content) is left out, and anything the declared type does not explain is text. A <see cref="Guid"/> in its canonical form is left out too: the SDK binds it as a Guid, so it
/// cannot carry a sentence, and its hexadecimal digits can read as an IBAN now and then (<c>de893704-0044-0532-0130-000000000000</c>), which would refuse a call for an identifier.
/// </summary>
public static class McpArgumentTexts
{
    public static IReadOnlyList<string> Of(McpToolCatalog.Entry tool, IDictionary<string, JsonElement>? arguments)
    {
        var texts = new List<string>();
        if (arguments is null)
        {
            return texts;
        }

        var parameters = tool.Method.GetParameters().Where(parameter => parameter.Name is not null).ToDictionary(parameter => parameter.Name!, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in arguments)
        {
            parameters.TryGetValue(name, out var parameter);
            if (parameter?.IsDefined(typeof(McpVerbatimAttribute), inherit: true) == true)
            {
                continue;
            }

            Walk(value, parameter?.ParameterType, texts);
        }

        return texts;
    }

    private static void Walk(JsonElement value, Type? declared, List<string> texts)
    {
        declared = declared is null ? null : Nullable.GetUnderlyingType(declared) ?? declared;
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                if (value.GetString() is { Length: > 0 } text && !(declared == typeof(Guid) && Guid.TryParseExact(text, "D", out _)))
                {
                    texts.Add(text);
                }

                break;
            case JsonValueKind.Array:
                var element = ElementTypeOf(declared);
                foreach (var item in value.EnumerateArray())
                {
                    Walk(item, element, texts);
                }

                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                {
                    var member = declared is null || declared == typeof(object) || declared == typeof(JsonElement) || IsDictionary(declared)
                        ? null
                        : declared.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (member?.IsDefined(typeof(McpVerbatimAttribute), inherit: true) == true)
                    {
                        continue;
                    }

                    Walk(property.Value, member?.PropertyType ?? (declared is not null && IsDictionary(declared) ? ElementTypeOf(declared) : null), texts);
                }

                break;
        }
    }

    private static bool IsDictionary(Type type) => type.GetInterfaces().Append(type).Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));

    private static Type? ElementTypeOf(Type? type)
    {
        if (type is null || type == typeof(string))
        {
            return null;
        }

        if (type.IsArray)
        {
            return type.GetElementType();
        }

        var dictionary = type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>));
        if (dictionary is not null)
        {
            return dictionary.GetGenericArguments()[1];
        }

        var enumerable = type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return typeof(IEnumerable).IsAssignableFrom(type) ? enumerable?.GetGenericArguments()[0] : null;
    }
}

/// <summary>
/// The input guard of the tools that write (D-120, R3 and R6): the call-tool filter that judges every text argument of a write tool with <see cref="McpOutboundTextGuard"/> before the
/// tool runs. A text that holds a birth number, a bank account or an address of another site is not let through: the call is refused with a text for the model (nothing ran), and the
/// audit entry says why (<c>birth_number</c>, <c>foreign_account</c>, <c>foreign_link</c>, status 400). It is registered once for every tool, so a tool of a later package is covered
/// without a line of code; the tools that read are not touched (what they take is a query, not content). A tool marked <see cref="McpSoftTextGuardAttribute"/> is refused only for a birth
/// number; the rest of its text it judges itself.
/// </summary>
public static class McpInputGuard
{
    public const string UnknownToolText = "Tento nástroj teď nelze bezpečně spustit, nic nebylo provedeno.";

    /// <summary>The filter to register with <c>WithRequestFilters</c>, after the audit filter (so a refusal is audited) and before the budgets.</summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter => next => async (context, cancellationToken) =>
    {
        if (!McpPolicies.IsWrite(context.MatchedPrimitive?.Metadata) || context.User is not { } user || McpCaller.From(user) is not { } caller
            || context.Params is not { } request || context.Services is not { } services)
        {
            return await next(context, cancellationToken);
        }

        // A tool that writes and that the catalog does not know cannot have its texts judged against the declared types of its arguments: it does not run (fail closed). A test makes sure none is unknown.
        if (McpToolCatalog.Resolve(request.Name) is not { } tool)
        {
            McpAudit.Refused(McpAuditReasons.UnknownTool, StatusCodes.Status400BadRequest);
            return McpToolResult.Error(UnknownToolText);
        }

        var texts = McpArgumentTexts.Of(tool, request.Arguments);
        if (texts.Count > 0)
        {
            var problem = await services.GetRequiredService<McpTextAllowanceProvider>()
                .CheckAsync(caller, texts, tool.Method.IsDefined(typeof(McpSoftTextGuardAttribute)), cancellationToken);
            if (problem != McpTextProblem.None)
            {
                McpAudit.Refused(McpOutboundTextGuard.ReasonOf(problem), StatusCodes.Status400BadRequest);
                return McpToolResult.Error(McpOutboundTextGuard.MessageOf(problem));
            }
        }

        return await next(context, cancellationToken);
    };
}
