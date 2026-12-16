using Tabormat.Shared.Enums;

namespace Tabormat.Shared;

/// <summary>
/// The modes of the built-in fields of one event as they apply: the stored settings over the defaults of <see cref="ApplicationFieldCatalog"/>, with the fields of a hidden section hidden.
/// The server resolves them from the event, the client from the answer of the API (<see cref="FromResponse"/>).
/// </summary>
public sealed class ApplicationFieldModes
{
    private readonly IReadOnlyDictionary<string, ApplicationFieldMode> _modes;

    private ApplicationFieldModes(Func<ApplicationFieldDefinition, ApplicationFieldMode?> chosen)
    {
        var own = ApplicationFieldCatalog.All.ToDictionary(f => f.Key, f => f.IsLocked ? ApplicationFieldMode.Required : chosen(f) ?? f.DefaultMode);
        _modes = ApplicationFieldCatalog.All.ToDictionary(
            f => f.Key,
            f => f.Section is { } section && own[section] == ApplicationFieldMode.Hidden ? ApplicationFieldMode.Hidden : own[f.Key]);
    }

    /// <summary>
    /// The modes of a stored event. <paramref name="requireBirthNumber"/> is the column that came before the settings and stays in the contract: true is a required birth number; false is a
    /// hidden one unless the settings make it optional. The two therefore never contradict each other, whichever was written last.
    /// </summary>
    public static ApplicationFieldModes Resolve(IReadOnlyDictionary<string, string>? stored, bool requireBirthNumber) =>
        new(field => field.Key == ApplicationFieldCatalog.ChildBirthNumber
            ? requireBirthNumber ? ApplicationFieldMode.Required
                : Stored(stored, field.Key) == ApplicationFieldMode.Optional ? ApplicationFieldMode.Optional
                : ApplicationFieldMode.Hidden
            : Stored(stored, field.Key));

    /// <summary>The modes the API answered with; a key that is missing (an older answer) has its default.</summary>
    public static ApplicationFieldModes FromResponse(IReadOnlyDictionary<string, ApplicationFieldMode>? response) =>
        new(field => response is not null && response.TryGetValue(field.Key, out var mode) ? mode : null);

    public ApplicationFieldMode this[string key] => _modes[key];

    public bool IsHidden(string key) => _modes[key] == ApplicationFieldMode.Hidden;

    public bool IsRequired(string key) => _modes[key] == ApplicationFieldMode.Required;

    /// <summary>
    /// Whether the application asks for anything about the first guardian: with every field hidden one by one it does not, whatever the mode of the section (his e-mail is the one of the
    /// account). The second guardian always has a name and a relationship to fill in.
    /// </summary>
    public bool HasPrimaryGuardian => ApplicationFieldCatalog.All.Any(f => f.Section == ApplicationFieldCatalog.PrimaryGuardian && !IsHidden(f.Key));

    /// <summary>Whether a reader of the application sees the field: it is asked for, or the application has a value from the time it was.</summary>
    public bool IsShown(string key, bool hasValue) => hasValue || !IsHidden(key);

    /// <summary>Every key with its mode, as the API answers.</summary>
    public Dictionary<string, ApplicationFieldMode> ToDictionary() => ApplicationFieldCatalog.All.ToDictionary(f => f.Key, f => _modes[f.Key]);

    /// <summary>
    /// The settings to store after a request. <paramref name="requested"/> changes only the keys it carries; the rest, and everything with null, stays. The birth number follows its key
    /// when the request carries it; without it <paramref name="requestedRequireBirthNumber"/> decides, and only when it differs from what the event has: a client that does not know the
    /// settings repeats the value it read, and that must not turn an optional birth number into a hidden one. A hidden section keeps no settings of its fields, so showing it again starts from the defaults.
    /// </summary>
    public static (Dictionary<string, string>? Stored, bool RequireBirthNumber, string? Error) Apply(
        IReadOnlyDictionary<string, string>? stored, bool requireBirthNumber, IReadOnlyDictionary<string, ApplicationFieldMode>? requested, bool requestedRequireBirthNumber)
    {
        foreach (var (key, mode) in requested ?? new Dictionary<string, ApplicationFieldMode>())
        {
            if (ApplicationFieldCatalog.Find(key) is not { } field)
            {
                return (null, requireBirthNumber, "Nastavení polí přihlášky obsahuje neznámé pole.");
            }

            if (!field.AllowedModes.Contains(mode))
            {
                return (null, requireBirthNumber, field.IsLocked
                    ? $"Pole „{field.Label}“ je v přihlášce vždy povinné."
                    : $"Pole „{field.Label}“ může být jen skryté, nepovinné nebo povinné.");
            }
        }

        var birthNumber = Resolve(stored, requireBirthNumber)[ApplicationFieldCatalog.ChildBirthNumber];
        if (requested is not null && requested.TryGetValue(ApplicationFieldCatalog.ChildBirthNumber, out var chosen))
        {
            birthNumber = chosen;
        }
        else if (requestedRequireBirthNumber != requireBirthNumber)
        {
            birthNumber = requestedRequireBirthNumber ? ApplicationFieldMode.Required : ApplicationFieldMode.Hidden;
        }

        var modes = new Dictionary<string, ApplicationFieldMode>();
        foreach (var field in ApplicationFieldCatalog.All.Where(f => !f.IsLocked && f.Key != ApplicationFieldCatalog.ChildBirthNumber))
        {
            if (requested is not null && requested.TryGetValue(field.Key, out var mode))
            {
                modes[field.Key] = mode;
            }
            else if (Stored(stored, field.Key) is { } kept)
            {
                modes[field.Key] = kept;
            }
        }

        if (birthNumber == ApplicationFieldMode.Optional)
        {
            modes[ApplicationFieldCatalog.ChildBirthNumber] = birthNumber;
        }

        foreach (var field in ApplicationFieldCatalog.All.Where(f => f.Section is { } section && modes.TryGetValue(section, out var mode) && mode == ApplicationFieldMode.Hidden))
        {
            modes.Remove(field.Key);
        }

        return (modes.Count == 0 ? null : modes.ToDictionary(m => m.Key, m => m.Value.ToString()), birthNumber == ApplicationFieldMode.Required, null);
    }

    // A key or a mode this version does not know (a database of a newer one) counts as not set.
    private static ApplicationFieldMode? Stored(IReadOnlyDictionary<string, string>? stored, string key) =>
        stored is not null && stored.TryGetValue(key, out var text) && Enum.TryParse<ApplicationFieldMode>(text, out var mode) && Enum.IsDefined(mode) ? mode : null;
}
