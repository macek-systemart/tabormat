namespace Tabormat.Application.Interfaces;

public interface IDataRetentionService
{
    /// <summary>Smaže provozní záznamy starší, než slibují zásady; vrací počet smazaných řádků.</summary>
    Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default);
}
