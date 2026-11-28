namespace WdsfAnalyzer.Core;

public sealed record CoupleComparison(
    IReadOnlyList<CompetitionEntry> SharedCompetitions,
    IReadOnlyList<ComparedJudge> Judges)
{
    public static CoupleComparison Create(IReadOnlyList<CoupleAnalysis> couples, string? competitionId = null)
    {
        if (couples.Count < 2)
            throw new ArgumentException("At least two couples are required.", nameof(couples));

        var sharedIds = couples[0].Competitions.Select(eventEntry => eventEntry.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var couple in couples.Skip(1))
            sharedIds.IntersectWith(couple.Competitions.Select(eventEntry => eventEntry.Id));

        var scoredIds = sharedIds.Where(id => competitionId is null ||
            id.Equals(competitionId, StringComparison.OrdinalIgnoreCase)).ToArray();
        var singleEvent = competitionId is not null || sharedIds.Count == 1;
        var byCouple = couples.Select(couple => (couple.Judges ?? [])
            .ToDictionary(judge => judge.Name, StringComparer.OrdinalIgnoreCase)).ToArray();
        var rows = new List<ComparedJudge>();
        foreach (var name in byCouple[0].Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            if (byCouple.Any(judges => !judges.ContainsKey(name)))
                continue;

            var summaries = byCouple.Select(judges => judges[name]).ToArray();
            var matchedIds = scoredIds.Where(id => summaries.All(judge =>
                judge.CompetitionValues.TryGetValue(id, out var value) && value.Support.HasValue)).ToArray();
            if (matchedIds.Length == 0)
                continue;

            var scores = summaries.Select(judge =>
            {
                var values = matchedIds.Select(id => judge.CompetitionValues[id]).ToArray();
                var finals = values.Count(value => value.FinalSupport.HasValue);
                var details = singleEvent ? values[0].Details.Where(detail => finals > 0
                    ? detail.Kind == JudgeValueKind.RelativeFinal
                    : detail.Kind == JudgeValueKind.Preliminary && detail.IncludedInScore).ToArray() : [];
                return new ComparedSupport(values.Average(value => value.Support!.Value), values.Length - finals, finals,
                    details.Length == 0 ? null : details);
            }).ToArray();
            rows.Add(new(name, matchedIds.Length, scores));
        }

        return new(couples[0].Competitions.Where(eventEntry => sharedIds.Contains(eventEntry.Id))
            .OrderByDescending(eventEntry => eventEntry.Date).ToArray(), rows);
    }
}

public sealed record ComparedJudge(string Name, int MatchedCompetitionCount, IReadOnlyList<ComparedSupport> Scores);

public sealed record ComparedSupport(decimal Support, int PreliminaryCount, int FinalCount,
    IReadOnlyList<JudgeRoundDetail>? PublishedMarks = null);
