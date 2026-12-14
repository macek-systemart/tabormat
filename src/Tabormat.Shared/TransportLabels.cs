namespace Tabormat.Shared;

/// <summary>The words and keys of the transport that the table of participants, the exports and the overview share (D-145).</summary>
public static class TransportLabels
{
    /// <summary>What the cell says for a child that travels on its own account.</summary>
    public const string Own = "Vlastní doprava";

    /// <summary>The key of the own transport in the filter of the table (the key of an option is its id).</summary>
    public const string OwnKey = "own";

    /// <summary>The key of "the application chose nothing where the event offers something" in the filter of the table.</summary>
    public const string MissingKey = "missing";

    /// <summary>What the overview says for the children who chose nothing.</summary>
    public const string NotChosen = "Zatím nevybráno";

    /// <summary>The name of an option with its hour, as every list shows it ("Autobus z Prahy, 07:30").</summary>
    public static string Option(string name, TimeOnly time) => $"{name}, {time:HH':'mm}";
}
