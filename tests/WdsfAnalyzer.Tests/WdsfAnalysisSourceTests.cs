using WdsfAnalyzer.Core;

namespace WdsfAnalyzer.Tests;

public sealed class WdsfAnalysisSourceTests
{
    private static readonly DateOnly Date = new(2026, 1, 1);

    [Fact]
    public void Summarize_ties_full_recall_and_first_place_support()
    {
        var judges = WdsfAnalysisSource.Summarize(new(
            [Preliminary("1", "Asis", 5), Preliminary("2", "Asis", 5), Preliminary("3", "Cornelia", 5)],
            [], [Final("3", "Cornelia", 1, 3)], [],
            new Dictionary<string, bool?> { ["1"] = false, ["2"] = false, ["3"] = true }));

        Assert.All(judges, judge => Assert.Equal(100m, judge.OverallSupport));
        Assert.Equal("2 preliminary", judges.Single(judge => judge.Name == "Asis").CoverageLabel);
        var finalist = judges.Single(judge => judge.Name == "Cornelia");
        Assert.Equal("1 final", finalist.CoverageLabel);
        var value = finalist.CompetitionValues["3"];
        Assert.Equal(2m, value.FinalDeviation);
        Assert.Null(value.PreliminarySupport);
        Assert.Contains(value.Details, mark => mark.Kind == JudgeValueKind.Preliminary && !mark.IncludedInScore);
    }

    [Fact]
    public void Summarize_weights_competitions_equally_and_does_not_substitute_earlier_rounds()
    {
        var summary = Assert.Single(WdsfAnalysisSource.Summarize(new(
            [Preliminary("1", "Judge One", 5) with { Round = "1. Round" }, Preliminary("2", "Judge One", 5),
             Preliminary("3", "Judge One", 5)],
            Enumerable.Range(1, 5).Select(dance => new PreliminaryDanceObservation(
                "1", Date, "Semi-final", $"Dance {dance}", "Judge One", "A", dance <= 3 ? 1m : 0m, 5m)).ToList(),
            Enumerable.Range(1, 5).Select(dance => Final("2", "Judge One", 1, 1) with { Dance = $"Dance {dance}" }).ToList(),
            [], new Dictionary<string, bool?> { ["1"] = false, ["2"] = true, ["3"] = true })));

        Assert.Equal(80m, summary.OverallSupport);
        Assert.Equal(2, summary.CompetitionCount);
        Assert.Equal("1 preliminary · 1 final", summary.CoverageLabel);
        Assert.Equal("3/5 marks", summary.CompetitionValues["1"].ScoreDetail);
        Assert.Null(summary.CompetitionValues["3"].Support);
        Assert.True(summary.CompetitionValues["3"].LastRoundUnavailable);
    }

    private static PreliminaryObservation Preliminary(string id, string judge, int marks) =>
        new(id, Date, "Semi-final", judge, "A", marks, marks, 0);

    private static RelativeFinalObservation Final(string id, string judge, int rank, int place) =>
        new(id, Date, "Waltz", judge, "A", rank, place, place - rank, 6);

    [Fact]
    public void CalculatePreliminarySupport_returns_percentage_of_dance_marks()
    {
        var danceMarks = Enumerable.Range(1, 5)
            .Select(index => new PreliminaryDanceObservation(
                "1", new DateOnly(2026, 1, 1), "Semi-final", $"Dance {index}",
                "Judge One", "A", index <= 4 ? 1m : 0m, 5m));

        var result = WdsfAnalysisSource.CalculatePreliminarySupport([], danceMarks);

        Assert.Equal(80m, result);
    }

    [Fact]
    public void CalculatePreliminarySupport_uses_five_dance_total_as_fallback()
    {
        var totals = new[]
        {
            new PreliminaryObservation(
                "1", new DateOnly(2026, 1, 1), "Semi-final", "Judge One", "A",
                5m, 5m, 0m)
        };

        var result = WdsfAnalysisSource.CalculatePreliminarySupport(totals, []);

        Assert.Equal(100m, result);
    }

    [Theory]
    [InlineData(1, 1, 1, 100)]
    [InlineData(1, 6, 6, 100)]
    [InlineData(3, 3, 6, 60)]
    [InlineData(4, 6, 6, 78.4)]
    [InlineData(4, 7, 7, 87.5)]
    [InlineData(2, 6, 6, 99.2)]
    [InlineData(2, 1, 6, 64)]
    [InlineData(7, 1, 7, 0)]
    public void CalculateFinalSupport_scales_signed_deviation_to_available_room(
        int rank, int place, int finalistCount, double expected)
    {
        var result = WdsfAnalysisSource.CalculateFinalSupport([(rank, place - rank, finalistCount)]);

        Assert.Equal((decimal)expected, result);
    }

    [Fact]
    public void CalculateFinalSupport_rewards_marks_above_seventh_in_every_dance()
    {
        var marks = new[] { 3m, 5m, 4m, 5m, 6m }.Select(rank => (rank, 7m - rank, 7)).ToArray();

        Assert.Equal(78.4m, WdsfAnalysisSource.CalculateFinalSupport(marks), 2);
    }

    [Fact]
    public void CalculateFinalSupport_adjusts_once_after_averaging_the_dances()
    {
        // The second-place and fourth-place marks straddle the two official thirds.
        Assert.Equal(60m, WdsfAnalysisSource.CalculateFinalSupport([(2m, 1m, 6), (4m, -1m, 6)]));
    }

    [Fact]
    public void Summarize_adjusts_both_final_formats_but_not_preliminary_support()
    {
        var summary = Assert.Single(WdsfAnalysisSource.Summarize(new(
            [Preliminary("1", "Judge One", 3)], [], [Final("2", "Judge One", 4, 6)],
            [new AbsoluteFinalObservation("3", Date, "Waltz", "Judge One", "A", 5m, 6m, -1m, 2m, 1m, 6)],
            new Dictionary<string, bool?> { ["1"] = false, ["2"] = true, ["3"] = true })));

        Assert.Equal(60m, summary.CompetitionValues["1"].PreliminarySupport);
        Assert.Equal(78.4m, summary.CompetitionValues["2"].FinalSupport);
        Assert.Equal(64m, summary.CompetitionValues["3"].FinalSupport);
        var absoluteDetail = Assert.Single(summary.CompetitionValues["3"].Details);
        Assert.Equal(5m, absoluteDetail.PublishedAbsoluteScore);
        Assert.Equal(2m, absoluteDetail.JudgeValue);
        Assert.Equal(-1m, summary.CompetitionValues["3"].FinalDeviation);
        Assert.Equal(202.4m / 3m, summary.OverallSupport);
    }
}