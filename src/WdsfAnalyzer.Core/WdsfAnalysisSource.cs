using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WdsfAnalyzer.Core;

public sealed partial class WdsfAnalysisSource(
    HttpClient httpClient,
    WdsfProfileParser parser,
    WdsfResultsParser resultsParser,
    WdsfMarksParser marksParser,
    WdsfFinalParser finalParser,
    WdsfScoresParser scoresParser,
    WdsfCoupleParser coupleParser,
    IWdsfPageCache pageCache) : IWdsfAnalysisSource, IWdsfAthleteLookup
{
    private static readonly Uri BaseUri = new("https://www.worlddancesport.org");
    private const int AthletePageSize = 8;
    private readonly SemaphoreSlim directoryLock = new(1);

    public WdsfCompetitionStandings CompetitionStandings =>
        new((url, cancellationToken) => GetCachedPageAsync(url, false, cancellationToken));

    public async Task<CoupleAnalysis> LoadAsync(
        string min,
        DateOnly coverageStart,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        if (!MinRegex().IsMatch(min))
        {
            throw new WdsfDataException("Enter an eight-digit WDSF MIN.");
        }

        var profileUrl = await ResolveProfileUrlAsync(min, cancellationToken);
        var html = await GetCachedPageAsync(profileUrl, refresh, cancellationToken);
        var analysis = parser.Parse(html, profileUrl, min, coverageStart, refresh);
        if (analysis.Partnership is { } partnership)
        {
            var coupleHtml = await GetCachedPageAsync(partnership.CoupleUrl, refresh, cancellationToken);
            analysis = analysis with { Partnership = coupleParser.Parse(coupleHtml, partnership) };
        }
        var observations = await LoadObservationsAsync(analysis, cancellationToken);
        return analysis with { Judges = Summarize(observations) };
    }

    private async Task<AnalysisObservations> LoadObservationsAsync(
        CoupleAnalysis analysis,
        CancellationToken cancellationToken)
    {
        using var concurrency = new SemaphoreSlim(6);
        var tasks = analysis.Competitions.Select(async competition =>
        {
            await concurrency.WaitAsync(cancellationToken);
            try
            {
                var preliminaryTask = TryParsePageAsync(
                    competition.ResultsUrl,
                    html => resultsParser.Parse(html, analysis.Athlete.Name, analysis.Partnership?.PartnerName, competition.Id, competition.Date));
                var danceMarksTask = TryParsePageAsync(
                    competition.MarksUrl,
                    html => marksParser.Parse(html, analysis.Athlete.Name, analysis.Partnership?.PartnerName, competition.Id, competition.Date));
                var preliminary = await preliminaryTask ?? [];
                var danceMarks = await danceMarksTask ?? [];
                var relative = await TryParsePageAsync(
                    competition.FinalUrl,
                    html => finalParser.ParseReport(html, analysis.Athlete.Name, analysis.Partnership?.PartnerName, competition.Id, competition.Date));
                if (relative?.Observations.Count > 0)
                    return new CompetitionObservations(competition.Id, preliminary, danceMarks, relative.Observations, [], true);

                var absolute = await TryParsePageAsync(
                    competition.ScoresUrl,
                    html => scoresParser.ParseReport(html, analysis.Athlete.Name, analysis.Partnership?.PartnerName, competition.Id, competition.Date));
                var reachedFinal = relative?.ReachedFinal == true || absolute?.ReachedFinal == true
                    ? true : relative?.ReachedFinal ?? absolute?.ReachedFinal;
                return new CompetitionObservations(competition.Id, preliminary, danceMarks, [], absolute?.Observations ?? [], reachedFinal);
            }
            finally
            {
                concurrency.Release();
            }

            async Task<T?> TryParsePageAsync<T>(Uri url, Func<string, T> parse) where T : class
            {
                try
                {
                    using var pageTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    pageTimeout.CancelAfter(TimeSpan.FromSeconds(12));
                    var html = await GetCachedPageAsync(url, false, pageTimeout.Token);
                    return parse(html);
                }
                catch (HttpRequestException)
                {
                    return null;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return null;
                }
            }
        });

        var results = await Task.WhenAll(tasks);
        return new AnalysisObservations(
            results.SelectMany(result => result.Preliminary).ToList(),
            results.SelectMany(result => result.PreliminaryDance).ToList(),
            results.SelectMany(result => result.RelativeFinal).ToList(),
            results.SelectMany(result => result.AbsoluteFinal).ToList(),
            results.ToDictionary(result => result.CompetitionId, result => result.ReachedFinal, StringComparer.OrdinalIgnoreCase));
    }

    internal static IReadOnlyList<JudgeSummary> Summarize(AnalysisObservations observations)
    {
        var decisiveRounds = observations.Preliminary.Select(mark => (mark.CompetitionId, mark.Round))
            .Concat(observations.PreliminaryDance.Select(mark => (mark.CompetitionId, mark.Round)))
            .GroupBy(mark => mark.CompetitionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                competition => competition.Key,
                competition => competition.OrderByDescending(mark => RoundOrder(mark.Round)).First().Round,
                StringComparer.OrdinalIgnoreCase);
        var decisivePreliminary = observations.Preliminary
            .Where(mark => decisiveRounds.TryGetValue(mark.CompetitionId, out var round) && mark.Round.Equals(round, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var decisiveDance = observations.PreliminaryDance
            .Where(mark => decisiveRounds.TryGetValue(mark.CompetitionId, out var round) && mark.Round.Equals(round, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var names = decisivePreliminary.Select(mark => mark.JudgeName)
            .Concat(decisiveDance.Select(mark => mark.JudgeName))
            .Concat(observations.RelativeFinal.Select(mark => mark.JudgeName))
            .Concat(observations.AbsoluteFinal.Select(mark => mark.JudgeName))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var summaries = names.Select(name =>
            {
                var preliminary = observations.Preliminary.Where(mark => mark.JudgeName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                var scoredPreliminary = decisivePreliminary.Where(mark => mark.JudgeName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                var preliminaryDance = observations.PreliminaryDance.Where(mark => mark.JudgeName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                var relative = observations.RelativeFinal.Where(mark => mark.JudgeName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                var absolute = observations.AbsoluteFinal.Where(mark => mark.JudgeName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                var competitionIds = scoredPreliminary.Select(mark => mark.CompetitionId)
                    .Concat(decisiveDance.Where(mark => mark.JudgeName.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(mark => mark.CompetitionId))
                    .Concat(relative.Select(mark => mark.CompetitionId))
                    .Concat(absolute.Select(mark => mark.CompetitionId))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                var competitionValues = competitionIds.ToDictionary(competitionId => competitionId, competitionId =>
                {
                    var preliminaryMarks = preliminary.Where(mark => mark.CompetitionId.Equals(competitionId, StringComparison.OrdinalIgnoreCase)).ToList();
                    var scoredPreliminaryMarks = scoredPreliminary.Where(mark => mark.CompetitionId.Equals(competitionId, StringComparison.OrdinalIgnoreCase)).ToList();
                    var preliminaryDanceMarks = preliminaryDance.Where(mark => mark.CompetitionId.Equals(competitionId, StringComparison.OrdinalIgnoreCase)).ToList();
                    var scoredPreliminaryDanceMarks = preliminaryDanceMarks
                        .Where(mark => decisiveRounds.TryGetValue(competitionId, out var decisiveRound) && decisiveRound.Equals(mark.Round, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    var relativeMarks = relative.Where(mark => mark.CompetitionId.Equals(competitionId, StringComparison.OrdinalIgnoreCase)).ToList();
                    var absoluteMarks = absolute.Where(mark => mark.CompetitionId.Equals(competitionId, StringComparison.OrdinalIgnoreCase)).ToList();
                    var finalMarks = relativeMarks.Select(mark => (Rank: mark.JudgeRank, mark.Deviation, mark.FinalistCount))
                        .Concat(absoluteMarks.Select(mark => (Rank: mark.DerivedRank!.Value, mark.Deviation, mark.FinalistCount)))
                        .ToList();
                    var isFinal = finalMarks.Count > 0;
                    var canScorePreliminary = !isFinal && observations.ReachedFinal.TryGetValue(competitionId, out var reachedFinal) && reachedFinal == false;
                    var preliminarySupport = canScorePreliminary && (scoredPreliminaryMarks.Count > 0 || scoredPreliminaryDanceMarks.Count > 0)
                        ? CalculatePreliminarySupport(scoredPreliminaryMarks, scoredPreliminaryDanceMarks)
                        : (decimal?)null;
                    var danceRounds = preliminaryDanceMarks.Select(mark => mark.Round).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var preliminaryDetails = preliminaryDanceMarks.Select(mark => new JudgeRoundDetail(
                            mark.Round, mark.Dance, mark.PanelMarks, mark.RawValue, JudgeValueKind.Preliminary,
                            preliminarySupport.HasValue && decisiveRounds[competitionId].Equals(mark.Round, StringComparison.OrdinalIgnoreCase)))
                        .Concat(preliminaryMarks.Where(mark => !danceRounds.Contains(mark.Round)).Select(mark => new JudgeRoundDetail(
                            mark.Round, null, mark.PanelAverage, mark.RawValue, JudgeValueKind.Preliminary,
                            preliminarySupport.HasValue && decisiveRounds[competitionId].Equals(mark.Round, StringComparison.OrdinalIgnoreCase))));
                    var details = preliminaryDetails
                        .Concat(relativeMarks.Select(mark => new JudgeRoundDetail(
                            "Final", mark.Dance, mark.AchievedDancePlace, mark.JudgeRank, JudgeValueKind.RelativeFinal)))
                        .Concat(absoluteMarks.Select(mark => new JudgeRoundDetail(
                            "Final", mark.Dance, mark.AchievedDancePlace, mark.DerivedRank!.Value, JudgeValueKind.RelativeFinal,
                            PublishedAbsoluteScore: mark.JudgeScore)))
                        .ToList();
                    var recallDances = scoredPreliminaryDanceMarks.Count;
                    return new JudgeCompetitionValue(
                        competitionId,
                        preliminarySupport,
                        isFinal ? CalculateFinalSupport(finalMarks) : null,
                        details.Count,
                        details,
                        isFinal ? finalMarks.Average(mark => mark.Deviation) : null,
                        LastRoundUnavailable: !isFinal && !preliminarySupport.HasValue,
                        RecallMarks: preliminarySupport.HasValue && recallDances > 0 ? (int)scoredPreliminaryDanceMarks.Sum(mark => mark.RawValue) : null,
                        RecallDances: preliminarySupport.HasValue && recallDances > 0 ? recallDances : null);
                }, StringComparer.OrdinalIgnoreCase);

                var values = competitionValues.Values;

                return new JudgeSummary(
                    name,
                    values.Count(value => value.Support.HasValue),
                    values.Count(value => value.PreliminarySupport.HasValue),
                    values.Count(value => value.FinalSupport.HasValue),
                    values.Sum(value => value.ObservationCount),
                    values.Average(value => value.Support),
                    competitionValues);
            })
            .ToList();

        return summaries
            .OrderByDescending(summary => summary.OverallSupport)
            .ThenBy(summary => summary.Name)
            .ToList();
    }

    internal static decimal CalculatePreliminarySupport(
        IEnumerable<PreliminaryObservation> totals,
        IEnumerable<PreliminaryDanceObservation> danceMarks)
    {
        var dances = danceMarks.ToList();
        var percentage = dances.Count > 0
            ? 100m * dances.Average(mark => mark.RawValue)
            : 20m * totals.Average(mark => mark.RawValue);
        return Math.Clamp(percentage, 0m, 100m);
    }

    internal static decimal CalculateFinalSupport(IReadOnlyList<(decimal Rank, decimal Deviation, int FinalistCount)> marks)
    {
        var baseline = marks.Average(mark => mark.FinalistCount <= 1
            ? 100m
            : Math.Clamp(100m * (mark.FinalistCount - mark.Rank) / (mark.FinalistCount - 1), 0m, 100m));
        var deviation = Math.Clamp(marks.Average(mark => mark.FinalistCount <= 1
            ? 0m
            : mark.Deviation / (mark.FinalistCount - 1)), -1m, 1m);

        var bonus = deviation * (2m - deviation);
        return deviation > 0m
            ? baseline + bonus * (100m - baseline)
            : baseline + deviation * baseline;
    }

    private static int RoundOrder(string round)
    {
        var digits = new string(round.Where(char.IsDigit).ToArray());
        var label = round.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (label.Equals("semifinal", StringComparison.OrdinalIgnoreCase)) return int.MaxValue;
        if (label.Equals("quarterfinal", StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 1;
        return int.TryParse(digits, out var number) ? number : 0;
    }

    private sealed record CompetitionObservations(
        string CompetitionId,
        IReadOnlyList<PreliminaryObservation> Preliminary,
        IReadOnlyList<PreliminaryDanceObservation> PreliminaryDance,
        IReadOnlyList<RelativeFinalObservation> RelativeFinal,
        IReadOnlyList<AbsoluteFinalObservation> AbsoluteFinal,
        bool? ReachedFinal);

    internal sealed record AnalysisObservations(
        IReadOnlyList<PreliminaryObservation> Preliminary,
        IReadOnlyList<PreliminaryDanceObservation> PreliminaryDance,
        IReadOnlyList<RelativeFinalObservation> RelativeFinal,
        IReadOnlyList<AbsoluteFinalObservation> AbsoluteFinal,
        IReadOnlyDictionary<string, bool?> ReachedFinal);

    private async Task<Uri> ResolveProfileUrlAsync(string min, CancellationToken cancellationToken)
    {
        var (items, _, _) = await SearchDirectoryAsync(min, 1, cancellationToken);
        if (items.Count != 1)
            throw new WdsfDataException("No unique active WDSF athlete was found for this MIN.");

        return ProfileUri(items[0].Url);
    }

    public async Task<AthleteLookupPage> FindByNameAsync(string name, int page, CancellationToken cancellationToken)
    {
        var (items, _, _) = await SearchDirectoryAsync(name, page, cancellationToken);
        var matches = await Task.WhenAll(items.Take(AthletePageSize).DistinctBy(item => item.Url).Select(async item =>
        {
            var profileUrl = ProfileUri(item.Url);
            var html = await GetCachedPageAsync(profileUrl, false, cancellationToken);
            var min = WdsfProfileParser.ReadMin(html);
            if (!MinRegex().IsMatch(min))
                throw new WdsfDataException("A matching WDSF profile did not provide a valid MIN.");

            return new AthleteLookupResult(item.Name, item.Country, min);
        }));
        return new(matches, items.Count >= AthletePageSize);
    }

    private static Uri ProfileUri(string? path)
    {
        if (!Uri.TryCreate(BaseUri, path, out var url) || url.Scheme != BaseUri.Scheme ||
            url.Authority != BaseUri.Authority || !url.AbsolutePath.StartsWith("/Athletes/", StringComparison.OrdinalIgnoreCase))
            throw new WdsfDataException("WDSF returned an invalid athlete profile link.");

        return url;
    }

    private async Task<AthleteSearchResult> SearchDirectoryAsync(string query, int page, CancellationToken cancellationToken)
    {
        // The anti-forgery token and its cookie must belong to the same directory request.
        await directoryLock.WaitAsync(cancellationToken);
        try
        {
            return await SendDirectorySearchAsync(query, page, cancellationToken);
        }
        finally
        {
            directoryLock.Release();
        }
    }

    private async Task<AthleteSearchResult> SendDirectorySearchAsync(string query, int page, CancellationToken cancellationToken)
    {
        using var directoryResponse = await httpClient.GetAsync(new Uri(BaseUri, "/Athletes"), cancellationToken);
        directoryResponse.EnsureSuccessStatusCode();
        var directoryHtml = await directoryResponse.Content.ReadAsStringAsync(cancellationToken);
        var tokenMatch = TokenRegex().Match(directoryHtml);
        if (!tokenMatch.Success)
        {
            throw new WdsfDataException("WDSF athlete search is temporarily unavailable.");
        }

        var token = WebUtility.HtmlDecode(tokenMatch.Groups[1].Value);
        var firstPage = await RequestDirectoryPageAsync(query, 1, token, null, cancellationToken);
        if (page == 1 || firstPage.Items.Count < AthletePageSize)
            return page == 1 ? firstPage : new([], page, null);

        // WDSF resets the page to one unless PrevFilter matches the search.
        if (string.IsNullOrEmpty(firstPage.PrevFilter))
            throw new WdsfDataException("WDSF did not provide an athlete search paging filter.");

        return await RequestDirectoryPageAsync(query, page, token, firstPage.PrevFilter, cancellationToken);
    }

    private async Task<AthleteSearchResult> RequestDirectoryPageAsync(
        string query, int page, string token, string? prevFilter, CancellationToken cancellationToken)
    {
        var request = new
        {
            PageIndex = page,
            Name = query,
            HasActiveLicense = "Yes",
            __RequestVerificationToken = token,
            PageSize = AthletePageSize,
            PrevFilter = prevFilter
        };

        using var content = new StringContent(
            JsonSerializer.Serialize(request, new JsonSerializerOptions { PropertyNamingPolicy = null }),
            Encoding.UTF8,
            "application/json");
        using var searchRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, "/api/listitems/athletes"))
        {
            Content = content
        };
        searchRequest.Headers.Accept.ParseAdd("application/json");
        searchRequest.Headers.Referrer = new Uri(BaseUri, "/Athletes");
        searchRequest.Headers.Add("Origin", BaseUri.GetLeftPart(UriPartial.Authority));
        searchRequest.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var response = await httpClient.SendAsync(searchRequest, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AthleteSearchResult>(cancellationToken: cancellationToken);
        if (result?.Items is null || result.Page != page)
            throw new WdsfDataException("WDSF returned an unexpected athlete search page.");
        return result;
    }

    private async Task<string> GetCachedPageAsync(Uri url, bool refresh, CancellationToken cancellationToken)
    {
        if (!refresh && await pageCache.GetAsync(url, cancellationToken) is { } cached)
        {
            return cached;
        }

        var html = await httpClient.GetStringAsync(url, cancellationToken);
        await pageCache.SetAsync(url, html, cancellationToken);
        return html;
    }

    private sealed record AthleteSearchResult(
        [property: JsonPropertyName("items")] List<AthleteSearchItem> Items, int Page, string? PrevFilter);
    private sealed record AthleteSearchItem(string Url, string Name, string Country);

    [GeneratedRegex("name=[\"']__RequestVerificationToken[\"'][^>]*value=[\"']([^\"']+)", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"^\d{8}$")]
    private static partial Regex MinRegex();
}