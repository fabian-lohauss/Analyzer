using WdsfAnalyzer.Core;

namespace WdsfAnalyzer.Tests;

public sealed class CoupleComparisonTests
{
    private static readonly Uri Url = new("https://example.test/");
    private static readonly DateOnly Start = new(2025, 1, 1);

    [Fact]
    public void Compares_only_the_same_scored_events_for_every_couple()
    {
        var first = Analysis(["one", "two", "missing", "only-first"],
            Judge("Judge A", Score("one", 0), Score("two", 80, final: true), Score("missing", 100), Score("only-first", 100)),
            Judge("Judge B", Score("one", 100)));
        var second = Analysis(["one", "two", "missing", "only-second"],
            Judge("judge a", Score("one", 100, final: true), Score("two", 60), Score("missing", 90, unavailable: true)),
            Judge("Judge B", Score("two", 100)));
        var third = Analysis(["one", "two", "missing", "only-first"],
            Judge("Judge A", Score("one", 50), Score("two", 50), Score("missing", 100)),
            Judge("Judge B", Score("one", 100)));

        var result = CoupleComparison.Create([first, second, third]);

        Assert.Equal(["one", "two", "missing"], result.SharedCompetitions.Select(eventEntry => eventEntry.Id));
        var row = Assert.Single(result.Judges);
        Assert.Equal("Judge A", row.Name);
        Assert.Equal(2, row.MatchedCompetitionCount);
        Assert.Equal([new ComparedSupport(40, 1, 1), new ComparedSupport(80, 1, 1), new ComparedSupport(50, 2, 0)], row.Scores);
    }

    [Fact]
    public void Requires_a_competition_shared_by_all_not_just_any_pair()
    {
        var first = Analysis(["one", "two"], Judge("Judge", Score("one", 100), Score("two", 100)));
        var second = Analysis(["one", "three"], Judge("Judge", Score("one", 100), Score("three", 100)));
        var third = Analysis(["two", "three"], Judge("Judge", Score("two", 100), Score("three", 100)));

        var result = CoupleComparison.Create([first, second, third]);

        Assert.Empty(result.SharedCompetitions);
        Assert.Empty(result.Judges);
    }

    [Fact]
    public void Event_selection_uses_only_that_shared_event_and_keeps_the_event_list()
    {
        var first = Analysis(["one", "two", "only-first"],
            Judge("Judge", Score("one", 0), Score("two", 80, final: true), Score("only-first", 100)));
        var second = Analysis(["one", "two"],
            Judge("Judge", Score("one", 100), Score("two", 60, final: true)));

        var result = CoupleComparison.Create([first, second], "two");

        Assert.Equal(["one", "two"], result.SharedCompetitions.Select(entry => entry.Id));
        var judge = Assert.Single(result.Judges);
        Assert.Equal(1, judge.MatchedCompetitionCount);
        Assert.Equal([new ComparedSupport(80, 0, 1), new ComparedSupport(60, 0, 1)], judge.Scores);
        Assert.Empty(CoupleComparison.Create([first, second], "only-first").Judges);
    }

    private static CoupleAnalysis Analysis(string[] ids, params JudgeSummary[] judges) =>
        new(new(Guid.Empty, "10000000", "Athlete", "", "", Url), null,
            ids.Select(id => new CompetitionEntry(id, Start, "", null, null, "", "", "", "", Url, Url, Url, Url, Url)).ToArray(),
            0, Start, DateTimeOffset.UnixEpoch, false, judges);

    private static JudgeSummary Judge(string name, params JudgeCompetitionValue[] values) =>
        new(name, 0, 0, 0, 0, null, values.ToDictionary(value => value.CompetitionId));

    [Fact]
    public void Shows_published_marks_only_for_the_scored_round_in_a_single_event_view()
    {
        var previous = new JudgeRoundDetail("1. Round", "Waltz", 8, 1, JudgeValueKind.Preliminary);
        var recall = new JudgeRoundDetail("2. Round", "Tango", 7, 0, JudgeValueKind.Preliminary, IncludedInScore: true);
        var final = new JudgeRoundDetail("Final", "Waltz", 3, 1, JudgeValueKind.RelativeFinal);
        var first = Analysis(["one", "two"], Judge("Judge", Score("one", 80),
            Score("two", 90, final: true) with { Details = [previous, final] }));
        var second = Analysis(["one", "two"], Judge("Judge", Score("one", 70),
            Score("two", 40) with { Details = [previous, recall] }));

        var scores = Assert.Single(CoupleComparison.Create([first, second], "two").Judges).Scores;
        Assert.Equal(final, Assert.Single(scores[0].PublishedMarks!));
        Assert.Equal(recall, Assert.Single(scores[1].PublishedMarks!));
        Assert.All(Assert.Single(CoupleComparison.Create([first, second]).Judges).Scores,
            score => Assert.Null(score.PublishedMarks));
        first = first with { Competitions = first.Competitions.Where(entry => entry.Id == "two").ToArray() };
        Assert.Equal(final, Assert.Single(Assert.Single(CoupleComparison.Create([first, second]).Judges).Scores[0].PublishedMarks!));
    }

    private static JudgeCompetitionValue Score(string id, decimal support, bool final = false, bool unavailable = false) =>
        new(id, final ? null : support, final ? support : null, 0, [], LastRoundUnavailable: unavailable);
}
