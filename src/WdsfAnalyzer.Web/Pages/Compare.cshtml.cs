using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WdsfAnalyzer.Core;

namespace WdsfAnalyzer.Web.Pages;

public sealed class CompareModel(IWdsfAnalysisSource analysisSource, WdsfCompetitionStandings standings) : PageModel
{
    public const int MaxCouples = 4;

    [BindProperty]
    public List<string?> Mins { get; set; } = [];

    [BindProperty]
    public string CoverageStart { get; set; } = IndexModel.DefaultCoverageStart();

    [BindProperty]
    public string? CompetitionId { get; set; }

    public string MaximumCoverageMonth => DateTime.UtcNow.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
    public IReadOnlyList<CoupleAnalysis> Couples { get; private set; } = [];
    public CoupleComparison? Comparison { get; private set; }
    public CompetitionEntry? SelectedEvent { get; private set; }
    public IReadOnlyList<RankedCouple> EventCouples { get; private set; } = [];
    public IReadOnlySet<string?> SelectedCoupleIds => Couples
        .Select(couple => WdsfCompetitionStandings.CoupleId(couple.Partnership!.CoupleUrl)).ToHashSet();

    public async Task<IActionResult> OnGetAsync(string? min, string? coverageStart, string? competitionId, CancellationToken cancellationToken)
    {
        if (min is not null && IsMin(min))
            Mins.Add(min);
        if (coverageStart is not null && IndexModel.TryParseCoverageStart(coverageStart, out _))
            CoverageStart = coverageStart;
        if (competitionId is null)
            return Page();
        CompetitionId = competitionId;
        return await LoadAsync(null, cancellationToken);
    }

    public Task<IActionResult> OnPostAsync(string? pickCouple, CancellationToken cancellationToken) =>
        LoadAsync(pickCouple, cancellationToken);

    private async Task<IActionResult> LoadAsync(string? pickCouple, CancellationToken cancellationToken)
    {
        var submittedSlots = Mins.ToArray();
        var mins = Mins.OfType<string>().Select(min => min.Trim()).Where(min => min.Length > 0).ToArray();
        var minimum = CompetitionId is null ? 2 : 1;
        if (Mins.Count > MaxCouples || mins.Length < minimum || mins.Any(min => !IsMin(min)))
            ModelState.AddModelError(string.Empty, "Enter one eight-digit MIN per couple for two to four couples.");
        if (mins.Distinct(StringComparer.Ordinal).Count() != mins.Length)
            ModelState.AddModelError(string.Empty, "Enter different MINs for each couple.");
        if (!IndexModel.TryParseCoverageStart(CoverageStart, out var coverage))
            ModelState.AddModelError(string.Empty, "Select a valid coverage month.");
        if (!ModelState.IsValid)
            return Page();

        var couples = new List<CoupleAnalysis>(mins.Length);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            foreach (var min in mins)
            {
                var couple = await LoadCoupleAsync(min, coverage, timeout.Token);
                if (couples.Any(previous => SameCouple(previous, couple)))
                    throw new WdsfDataException($"MIN {min} is another member of a couple already selected. Enter only one MIN per couple.");
                couples.Add(couple);
            }

            Mins = mins.ToList<string?>();
            SetResults();
            if (SelectedEvent is not { } selected)
                return Page();

            try
            {
                using var rankingTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                rankingTimeout.CancelAfter(TimeSpan.FromSeconds(12));
                EventCouples = await standings.LoadAsync(selected, rankingTimeout.Token);
                if (EventCouples.Count == 0)
                    ModelState.AddModelError(string.Empty, "No selectable couples were found in the WDSF standings. You can still use name or MIN.");
            }
            catch (HttpRequestException)
            {
                ModelState.AddModelError(string.Empty, "WDSF standings could not be loaded. You can still use name or MIN.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                ModelState.AddModelError(string.Empty, "WDSF standings took too long to load. You can still use name or MIN.");
            }

            if (pickCouple is not null)
            {
                var parts = pickCouple.Split(':');
                if (parts.Length != 3 || !int.TryParse(parts[0], out var column) ||
                    column < 0 || column >= MaxCouples || parts[1] != selected.Id ||
                    EventCouples.FirstOrDefault(entry => entry.Id == parts[2]) is not { } ranked)
                    throw new WdsfDataException("Choose a couple from the standings for the selected event.");

                var slot = submittedSlots.Take(column).Count(value => !string.IsNullOrWhiteSpace(value));
                var replacing = !string.IsNullOrWhiteSpace(submittedSlots.ElementAtOrDefault(column));
                var min = await standings.ResolveMinAsync(ranked, timeout.Token);
                var couple = await LoadCoupleAsync(min, coverage, timeout.Token);
                if (WdsfCompetitionStandings.CoupleId(couple.Partnership!.CoupleUrl) != ranked.Id ||
                    !couple.Competitions.Any(entry => entry.Id == selected.Id))
                    throw new WdsfDataException("That pairing is not available in the active WDSF competition history. Choose another couple.");
                if (couples.Where((_, index) => !replacing || index != slot).Any(previous => SameCouple(previous, couple)))
                    throw new WdsfDataException("That couple is already in the comparison.");

                if (!replacing)
                {
                    Mins.Insert(slot, min);
                    couples.Insert(slot, couple);
                }
                else
                {
                    Mins[slot] = min;
                    couples[slot] = couple;
                }
                CompetitionId = selected.Id;
                SetResults();
            }
        }
        catch (WdsfDataException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(string.Empty, "WDSF could not load one of the couples. Try again shortly.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            ModelState.AddModelError(string.Empty, "WDSF did not finish loading the comparison in time. Try again shortly.");
        }
        return Page();

        void SetResults()
        {
            var comparison = couples.Count >= 2 ? CoupleComparison.Create(couples, CompetitionId) : null;
            var events = comparison?.SharedCompetitions ?? couples[0].Competitions;
            SelectedEvent = events.FirstOrDefault(entry => entry.Id == CompetitionId);
            if (CompetitionId is not null && SelectedEvent is null)
            {
                ModelState.AddModelError(string.Empty, "That event is not available for the selected couples and coverage.");
                CompetitionId = null;
            }
            if (comparison?.SharedCompetitions.Count == 1)
                SelectedEvent = comparison.SharedCompetitions[0];
            Comparison = comparison;
            Couples = couples.ToArray();
        }
    }

    private async Task<CoupleAnalysis> LoadCoupleAsync(string min, DateOnly coverage, CancellationToken cancellationToken)
    {
        var couple = await analysisSource.LoadAsync(min, coverage, false, cancellationToken);
        return couple.Partnership is not null
            ? couple
            : throw new WdsfDataException($"No active partnership was found for MIN {min}.");
    }

    private static bool SameCouple(CoupleAnalysis left, CoupleAnalysis right) =>
        left.Partnership!.CoupleUrl.Equals(right.Partnership!.CoupleUrl) ||
        (left.Partnership.CacheKey is { } key && right.Partnership.CacheKey == key) ||
        left.Partnership.ManMin == right.Athlete.Min || left.Partnership.LadyMin == right.Athlete.Min;

    private static bool IsMin(string min) => Regex.IsMatch(min, "^[0-9]{8}$");
}
