using WdsfAnalyzer.Core;

namespace WdsfAnalyzer.Tests;

public sealed class WdsfCompetitionStandingsTests
{
    [Fact]
    public void Parse_PreservesOfficialOrderAndTiedPlacesAndSkipsUnlinkedEntrants()
    {
        var rows = WdsfCompetitionStandings.Parse("""
            <table><tbody>
              <tr><td class="ranking__rank"><a href="/Couples/One-Two-123">1.</a></td>
                <td class="ranking__couple"><a>One &amp; One</a> - <a>Two</a></td><td class="ranking__country">ITA</td></tr>
              <tr><td class="ranking__rank"><a href="/Couples/Three-Four-456">2 - 3.</a></td>
                <td class="ranking__couple"><a>Three</a> - <a>Four</a></td><td class="ranking__country">GER</td></tr>
              <tr><td class="ranking__rank">4.</td>
                <td class="ranking__couple">No couple link</td></tr>
            </tbody></table>
            """);

        Assert.Collection(rows,
            first => Assert.Equal(("123", "1", "One & One - Two", "ITA"), (first.Id, first.Place, first.Name, first.Country)),
            second => Assert.Equal(("456", "2 - 3", "Three - Four", "GER"), (second.Id, second.Place, second.Name, second.Country)));
    }
}
