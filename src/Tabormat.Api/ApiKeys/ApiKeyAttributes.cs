using Tabormat.Shared.Enums;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// The endpoint answers a key of the REST API. Without this mark a key gets 403 (default deny), so a new endpoint is closed to the keys until somebody decides. The mark names what the endpoint does, not
/// the HTTP method: a <c>POST</c> that only reads (a preview, an export of chosen rows) is <see cref="ApiKeyAccess.Read"/>. The summary is the Czech line of the endpoint in the public description of the
/// REST API (<see cref="Tabormat.Api.OpenApi.RestApiDocument"/>). The operations without the mark and their reasons are listed in <c>ApiKeyCoverage</c> in the tests.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ApiKeyAllowedAttribute(ApiKeyAccess access, string summary) : Attribute
{
    public ApiKeyAccess Access { get; } = access;

    public string Summary { get; } = summary;
}

/// <summary>
/// The whole answer of the endpoint is sensitive data (a document, an export, a print form): a key reads it only when its owner ticked the sensitive data, otherwise 403. An answer that only holds
/// a sensitive value among others is not marked: the value is left out of it (<see cref="Tabormat.Shared.SensitiveDataAttribute"/>, <see cref="ApiKeyRedactionFilter"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ApiKeySensitiveAttribute : Attribute;
