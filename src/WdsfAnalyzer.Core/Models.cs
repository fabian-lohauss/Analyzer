namespace WdsfAnalyzer.Core;

public sealed record AthleteProfile(Guid AthleteId, string Min, string Name, string Country, string AgeGroup, Uri ProfileUrl);

public sealed record Partnership(
    string PartnerName,
    string Country,
    DateOnly? Joined,
    string Status,
    Uri CoupleUrl,
    string? ManMin = null,
    string? LadyMin = null)
{
    public string? CacheKey => ManMin is not null && LadyMin is not null ? $"{ManMin}-{LadyMin}" : null;
}

public sealed record CompetitionEntry(
    string Id,
    DateOnly Date,
    string Status,
    int? Placement,
    int? Points,
    string Type,
    string Discipline,
    string AgeClass,
    string Location,
    Uri RankingUrl,
    Uri ResultsUrl,
    Uri MarksUrl,
    Uri FinalUrl,
    Uri ScoresUrl);

public sealed record CoupleAnalysis(
    AthleteProfile Athlete,
    Partnership? Partnership,
    IReadOnlyList<CompetitionEntry> Competitions,
    int ExcludedCompetitionCount,
    DateOnly CoverageStart,
    DateTimeOffset LoadedAt,
    bool Refreshed,
    IReadOnlyList<JudgeSummary>? Judges = null);

public sealed record PreliminaryObservation(
    string CompetitionId,
    DateOnly Date,
    string Round,
    string JudgeName,
    string PanelLetter,
    decimal RawValue,
    decimal PanelAverage,
    decimal Deviation);

public sealed record PreliminaryDanceObservation(
    string CompetitionId,
    DateOnly Date,
    string Round,
    string Dance,
    string JudgeName,
    string PanelLetter,
    decimal RawValue,
    decimal PanelMarks);

public sealed record RelativeFinalObservation(
    string CompetitionId,
    DateOnly Date,
    string Dance,
    string JudgeName,
    string PanelLetter,
    decimal JudgeRank,
    decimal AchievedDancePlace,
    decimal Deviation,
    int FinalistCount);

public sealed record AbsoluteFinalObservation(
    string CompetitionId,
    DateOnly Date,
    string Dance,
    string JudgeName,
    string PanelLetter,
    decimal JudgeScore,
    decimal PanelAverage,
    decimal Deviation,
    decimal? DerivedRank,
    decimal AchievedDancePlace,
    int FinalistCount);

public enum JudgeValueKind
{
    Preliminary,
    RelativeFinal
}

public sealed record JudgeCompetitionValue(
    string CompetitionId,
    decimal? PreliminarySupport,
    decimal? FinalSupport,
    int ObservationCount,
    IReadOnlyList<JudgeRoundDetail> Details,
    decimal? FinalDeviation = null,
    bool LastRoundUnavailable = false,
    int? RecallMarks = null,
    int? RecallDances = null)
{
    public decimal? Support => LastRoundUnavailable ? null : FinalSupport ?? PreliminarySupport;

    public string ScoreLabel => LastRoundUnavailable ? "Unavailable"
        : FinalSupport is { } final ? $"F {final:0}%"
        : PreliminarySupport is { } preliminary ? $"P {preliminary:0}%"
        : "Unavailable";

    public string ScoreDetail => FinalDeviation is { } deviation ? $"Δ {deviation:+0.00;-0.00;0.00}"
        : RecallMarks is { } marks && RecallDances is { } dances ? $"{marks}/{dances} marks"
        : "";
}

public sealed record JudgeRoundDetail(
    string Round,
    string? Dance,
    decimal ReferenceValue,
    decimal JudgeValue,
    JudgeValueKind Kind,
    bool IncludedInScore = false,
    decimal? PublishedAbsoluteScore = null);

public sealed record JudgeSummary(
    string Name,
    int CompetitionCount,
    int PreliminaryCompetitionCount,
    int FinalCompetitionCount,
    int ObservationCount,
    decimal? OverallSupport,
    IReadOnlyDictionary<string, JudgeCompetitionValue> CompetitionValues)
{
    public string CoverageLabel => (PreliminaryCompetitionCount, FinalCompetitionCount) switch
    {
        (0, 0) => "No scored rounds",
        (0, var finals) => $"{finals} {(finals == 1 ? "final" : "finals")}",
        (var preliminary, 0) => $"{preliminary} preliminary",
        (var preliminary, var finals) => $"{preliminary} preliminary · {finals} {(finals == 1 ? "final" : "finals")}"
    };
}

internal sealed record FinalReport<T>(bool? ReachedFinal, IReadOnlyList<T> Observations);

public sealed class WdsfDataException(string message) : Exception(message);