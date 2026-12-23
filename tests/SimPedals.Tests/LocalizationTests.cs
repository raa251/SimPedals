using System.Text.RegularExpressions;
using SimPedals.Core.Localization;
using Xunit;

namespace SimPedals.Tests;

public class LocalizationTests
{
    [Fact]
    public void AllKeysHaveGermanAndEnglishWithSamePlaceholders()
    {
        var loc = Loc.Instance;
        var keys = loc.Keys.ToList();
        Assert.True(keys.Count > 150);
        try
        {
            foreach (var key in keys)
            {
                loc.SetLanguage("de");
                var de = loc.T(key);
                loc.SetLanguage("en");
                var en = loc.T(key);
                Assert.False(string.IsNullOrWhiteSpace(de), key);
                Assert.False(string.IsNullOrWhiteSpace(en), key);
                Assert.Equal(Placeholders(de), Placeholders(en));
            }
        }
        finally { loc.SetLanguage("de"); }
    }

    [Fact]
    public void MissingKeyShowsKeyItself()
    {
        Assert.Equal("does.not.exist", Loc.Instance.T("does.not.exist"));
    }

    private static string Placeholders(string s) =>
        string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).OrderBy(x => x));
}
