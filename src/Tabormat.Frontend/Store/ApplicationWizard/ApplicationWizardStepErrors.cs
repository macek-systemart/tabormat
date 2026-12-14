namespace Tabormat.Frontend.Store.ApplicationWizard;

/// <summary>
/// Which errors of the current step the application wizard shows while the parent fixes it. A rejected „Další“ (or
/// „Nahrát později“) shows the step's errors and remembers their keys. After a field change only these keys are checked
/// again: a corrected field loses its error at once, a field still wrong keeps it (with the current message), and nothing
/// new turns red before the next „Další“. Server errors and the inline birth number check keep their own keys and are
/// left alone.
/// </summary>
public sealed class ApplicationWizardStepErrors
{
    private HashSet<string> _keys = [];

    /// <summary>A rejected „Další“: remembers the keys of <paramref name="errors"/> and returns them to be shown.</summary>
    public Dictionary<string, string> Reject(Dictionary<string, string> errors)
    {
        _keys = errors.Keys.ToHashSet();
        return errors;
    }

    /// <summary>
    /// The errors to show after a field of the current step changed, or null when the shown errors stay as they are.
    /// </summary>
    /// <param name="shown">The errors the store shows now.</param>
    /// <param name="validateStep">The step's rules over the state after the change (run only when needed).</param>
    public Dictionary<string, string>? Refresh(
        IReadOnlyDictionary<string, string> shown,
        Func<IReadOnlyDictionary<string, string>> validateStep)
    {
        if (_keys.Count == 0 || shown.Count == 0)
        {
            return null;
        }

        var fresh = validateStep();
        var updated = new Dictionary<string, string>(shown);
        foreach (var key in _keys.Where(shown.ContainsKey))
        {
            if (fresh.TryGetValue(key, out var message))
            {
                updated[key] = message;
            }
            else
            {
                updated.Remove(key);
            }
        }

        return updated.Count != shown.Count || updated.Any(e => shown[e.Key] != e.Value) ? updated : null;
    }
}
