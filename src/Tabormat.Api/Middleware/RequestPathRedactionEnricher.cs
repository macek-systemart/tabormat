using Serilog.Core;
using Serilog.Events;
using Tabormat.ServiceDefaults;

namespace Tabormat.Api.Middleware;

/// <summary>
/// Redacts the path of a request that carries a secret as a segment (<see cref="RequestPathRedaction"/>, D-108) in every property of every log event. The hosting
/// of ASP.NET Core puts <c>RequestPath</c> in the logging scope of the whole request, and Serilog turns the scope into properties of every event written while the
/// request runs (including the events of our own services); the hosting also logs the path of the request under its own names (<c>Path</c>, in the messages
/// "Request starting …" and "Request finished …") once the level lets it, and our middleware logs it as <c>{Path}</c>. Which property carries the path depends
/// on the library and the level, so every string in every property is scanned, not a list of names: a sink that stores properties (Seq) or renders the message from
/// them (the console) never sees the id of an OAuth authorization request (D-112).
/// </summary>
public sealed class RequestPathRedactionEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var property in logEvent.Properties.ToList())
        {
            var scrubbed = Scrub(property.Value);
            if (!ReferenceEquals(scrubbed, property.Value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(property.Key, scrubbed));
            }
        }
    }

    /// <summary>The value with every string in it redacted; the very same instance when nothing changed.</summary>
    private static LogEventPropertyValue Scrub(LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue { Value: string text }:
                var redacted = RequestPathRedaction.RedactText(text);
                return redacted == text ? value : new ScalarValue(redacted);
            case SequenceValue sequence:
                var elements = sequence.Elements.Select(Scrub).ToList();
                return elements.Zip(sequence.Elements).All(pair => ReferenceEquals(pair.First, pair.Second)) ? value : new SequenceValue(elements);
            case StructureValue structure:
                var members = structure.Properties.Select(p => new LogEventProperty(p.Name, Scrub(p.Value))).ToList();
                return members.Zip(structure.Properties).All(pair => ReferenceEquals(pair.First.Value, pair.Second.Value)) ? value : new StructureValue(members, structure.TypeTag);
            case DictionaryValue dictionary:
                var entries = dictionary.Elements.Select(e => new KeyValuePair<ScalarValue, LogEventPropertyValue>(e.Key, Scrub(e.Value))).ToList();
                return entries.Zip(dictionary.Elements).All(pair => ReferenceEquals(pair.First.Value, pair.Second.Value)) ? value : new DictionaryValue(entries);
            default:
                return value;
        }
    }
}
