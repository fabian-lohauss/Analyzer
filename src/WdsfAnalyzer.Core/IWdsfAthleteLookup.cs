namespace WdsfAnalyzer.Core;

public interface IWdsfAthleteLookup
{
    Task<AthleteLookupPage> FindByNameAsync(string name, int page, CancellationToken cancellationToken);
}

/// <summary>A public WDSF athlete directory match with its verified profile MIN.</summary>
public sealed record AthleteLookupResult(string Name, string Country, string Min);

/// <summary>One page of matches and whether WDSF may have another page.</summary>
public sealed record AthleteLookupPage(IReadOnlyList<AthleteLookupResult> Matches, bool HasMore);
