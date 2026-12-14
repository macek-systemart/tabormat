namespace Tabormat.Shared;

/// <summary>
/// The public privacy policy of the instance (GET api/legal/privacy-policy, page /zasady-ochrany-osobnich-udaju) shows only the policy the
/// organization of the instance saved. Both 404 answers carry one of these texts, so the page tells the two states apart.
/// </summary>
public static class InstancePrivacyPolicy
{
    /// <summary>The organization of the instance exists but has not saved a policy (Tabormat ships no wording of its own).</summary>
    public const string NotPublishedError = "Organizace zatím zásady ochrany osobních údajů nezveřejnila.";

    /// <summary>The first-run setup has not created the organization yet, so nobody is the controller.</summary>
    public const string NotSetUpError = "Instance ještě není nastavená.";
}
