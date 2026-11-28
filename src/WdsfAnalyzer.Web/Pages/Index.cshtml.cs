using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using WdsfAnalyzer.Core;

namespace WdsfAnalyzer.Web.Pages;

public class IndexModel(IWdsfAnalysisSource analysisSource, IWdsfAthleteLookup athleteLookup, ILogger<IndexModel> logger) : PageModel
{
    private const string DefaultMin = "10006615";

    [BindProperty]
    [Required(ErrorMessage = "Enter a WDSF MIN.")]
    [RegularExpression(@"^\d{8}$", ErrorMessage = "A MIN contains eight digits.")]
    public string Min { get; set; } = DefaultMin;

    [BindProperty]
    [Required]
    [RegularExpression(@"^\d{4}-(0[1-9]|1[0-2])$", ErrorMessage = "Select a coverage month.")]
    public string CoverageStart { get; set; } = DefaultCoverageStart();

    public CoupleAnalysis? Analysis { get; private set; }
    public string? LoadError { get; private set; }
    public string? SelectedCompetitionId { get; private set; }
    public bool CompetitionUnavailable { get; private set; }

    public void OnGet(string? min, string? coverageStart)
    {
        Min = min ?? DefaultMin;
        CoverageStart = coverageStart is not null && TryParseCoverageStart(coverageStart, out _)
            ? coverageStart
            : DefaultCoverageStart();
    }

    public Task<IActionResult> OnGetResultsAsync(string? min, string? coverageStart, string? competitionId, CancellationToken cancellationToken)
    {
        Min = min ?? "";
        CoverageStart = coverageStart ?? "";
        if (Min.Length != 8 || !Min.All(char.IsAsciiDigit))
            ModelState.AddModelError(nameof(Min), "A MIN contains eight digits.");
        return LoadAnalysisAsync(false, competitionId, cancellationToken);
    }

    public Task<IActionResult> OnPostAsync(bool refresh = false, CancellationToken cancellationToken = default) =>
        LoadAnalysisAsync(refresh, null, cancellationToken);

    private async Task<IActionResult> LoadAnalysisAsync(bool refresh, string? competitionId, CancellationToken cancellationToken)
    {
        if (!TryParseCoverageStart(out var coverageStart) || !ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            Analysis = await analysisSource.LoadAsync(Min, coverageStart, refresh, cancellationToken);
            if (competitionId is not null)
            {
                var hasMarks = Analysis.Judges?.Any(judge => judge.CompetitionValues.ContainsKey(competitionId)) == true;
                SelectedCompetitionId = hasMarks
                    ? Analysis.Competitions.FirstOrDefault(entry => entry.Id == competitionId)?.Id
                    : null;
                CompetitionUnavailable = SelectedCompetitionId is null;
            }
        }
        catch (Exception exception) when (exception is WdsfDataException or HttpRequestException or TaskCanceledException)
        {
            LoadError = exception is TaskCanceledException
                ? "WDSF did not respond in time. Try again shortly."
                : exception.Message;
        }

        return Page();
    }

    public async Task<IActionResult> OnGetCellDetailAsync(
        string min,
        string coverageStart,
        string judgeName,
        string competitionId,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseCoverageStart(coverageStart, out var parsedCoverage))
        {
            return BadRequest();
        }

        var analysis = await analysisSource.LoadAsync(min, parsedCoverage, false, cancellationToken);
        var competition = analysis.Competitions.FirstOrDefault(item => item.Id == competitionId);
        var judge = analysis.Judges?.FirstOrDefault(item => item.Name.Equals(judgeName, StringComparison.OrdinalIgnoreCase));
        if (competition is null || judge is null || !judge.CompetitionValues.TryGetValue(competitionId, out var value))
        {
            return NotFound();
        }

        return Partial("_CellDetail", new CellDetailViewModel(judge.Name, competition, value));
    }

    public async Task<IActionResult> OnGetAthleteLookupAsync(string? name, int? pageNumber, CancellationToken cancellationToken)
    {
        name = name?.Trim();
        if (name is null || name.Length is < 2 or > 100)
            return ProblemResponse(StatusCodes.Status400BadRequest, "Enter between 2 and 100 characters.");
        if (ModelState["pageNumber"]?.Errors.Count > 0 || pageNumber is <= 0 or int.MaxValue)
            return ProblemResponse(StatusCodes.Status400BadRequest, "Enter a valid search page number.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            return new JsonResult(await athleteLookup.FindByNameAsync(name, pageNumber ?? 1, timeout.Token));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or WdsfDataException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "WDSF athlete lookup failed.");
            return ProblemResponse(StatusCodes.Status503ServiceUnavailable, "WDSF athlete lookup is unavailable. Try again shortly.");
        }
    }

    private static ObjectResult ProblemResponse(int status, string message) =>
        new(new ProblemDetails { Status = status, Title = message })
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" }
        };

    public string MaximumCoverageMonth => DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    internal static string DefaultCoverageStart() =>
        new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddYears(-2).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private bool TryParseCoverageStart(out DateOnly coverageStart)
    {
        if (TryParseCoverageStart(CoverageStart, out coverageStart))
        {
            return true;
        }

        ModelState.AddModelError(nameof(CoverageStart), "Select a valid coverage month.");
        coverageStart = default;
        return false;
    }

    internal static bool TryParseCoverageStart(string value, out DateOnly coverageStart)
    {
        var maximum = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        if (DateTime.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) && parsed <= maximum)
        {
            coverageStart = DateOnly.FromDateTime(parsed);
            return true;
        }

        coverageStart = default;
        return false;
    }
}

public sealed record CellDetailViewModel(
    string JudgeName,
    CompetitionEntry Competition,
    JudgeCompetitionValue Value);
