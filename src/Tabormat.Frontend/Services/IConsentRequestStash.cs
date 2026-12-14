namespace Tabormat.Frontend.Services;

/// <summary>
/// Where the consent page of the AI connection (<c>/pripojeni-ai</c>, D-108, D-118) keeps the id of the request it decides. The API sends the browser to
/// <c>/pripojeni-ai#request={id}</c>; <c>js/consent-boot.js</c> takes the id out of the address at once (before Blazor starts, so no sign-in redirect can
/// copy it into a <c>returnUrl</c> query) and holds it for this tab only. The id is a secret: it is read from here, sent to the API and nowhere else, and
/// cleared once the user has decided.
/// </summary>
public interface IConsentRequestStash
{
    /// <summary>The id of the open request of this tab, or null when there is none (the page was opened without one, or it has been decided).</summary>
    ValueTask<string?> GetAsync();

    /// <summary>The request is decided, or gone: the id is of no use any more.</summary>
    ValueTask ClearAsync();
}
