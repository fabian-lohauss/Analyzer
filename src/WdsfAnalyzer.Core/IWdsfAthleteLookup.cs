namespace WdsfAnalyzer.Core;

public interface IWdsfAthleteLookup
{
    Task<IReadOnlyList<AthleteLookupResult>> FindByNameAsync(string name, CancellationToken cancellationToken);
}

/// <summary>A public WDSF athlete directory match with its verified profile MIN.</summary>
public sealed record AthleteLookupResult(string Name, string Country, string Min);
