using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace WdsfAnalyzer.Core;

public sealed record RankedCouple(string Id, Uri ProfileUrl, string Place, string Name, string Country);

public sealed partial class WdsfCompetitionStandings(
    Func<Uri, CancellationToken, Task<string>> readPage)
{
    private static readonly Uri BaseUri = new("https://www.worlddancesport.org");

    public async Task<IReadOnlyList<RankedCouple>> LoadAsync(CompetitionEntry competition, CancellationToken cancellationToken) =>
        Parse(await readPage(competition.RankingUrl, cancellationToken));

    public async Task<string> ResolveMinAsync(RankedCouple couple, CancellationToken cancellationToken) =>
        WdsfCoupleParser.ManMin(await readPage(couple.ProfileUrl, cancellationToken))
        ?? throw new WdsfDataException("WDSF did not publish a MIN for that couple.");

    public static string? CoupleId(Uri uri) =>
        CouplePath().Match(uri.AbsolutePath) is { Success: true } match ? match.Groups[1].Value : null;

    internal static IReadOnlyList<RankedCouple> Parse(string html)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var couples = new List<RankedCouple>();
        foreach (var rank in document.DocumentNode.SelectNodes("//td[@class='ranking__rank']") ?? Enumerable.Empty<HtmlNode>())
        {
            var link = rank.SelectSingleNode("./a");
            var path = link?.GetAttributeValue("href", "") ?? "";
            var match = CouplePath().Match(path);
            var place = Text(rank).TrimEnd('.');
            var name = Text(rank.SelectSingleNode("../td[@class='ranking__couple']"));
            if (!match.Success || name.Length == 0 ||
                !int.TryParse(place.Split('-')[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                continue;
            couples.Add(new RankedCouple(match.Groups[1].Value, new Uri(BaseUri, path), place, name,
                Text(rank.SelectSingleNode("../td[@class='ranking__country']"))));
        }
        return couples.DistinctBy(couple => couple.Id).ToArray();
    }

    private static string Text(HtmlNode? node) =>
        string.Join(' ', WebUtility.HtmlDecode(node?.InnerText ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"\A/Couples/[A-Za-z0-9%._~-]+-([0-9]+)\z", RegexOptions.IgnoreCase)]
    private static partial Regex CouplePath();
}
