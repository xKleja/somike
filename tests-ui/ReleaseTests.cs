using Microsoft.VisualStudio.TestTools.UnitTesting;
using Somike.Services;

namespace Somike.Tests;

[TestClass]
public class ReleaseTests
{
    [TestMethod]
    [DataRow("2.0.0", "2.0.0", 0)]
    [DataRow("v2.0.0", "2.0.0+abc123", 0)]
    [DataRow("2.0.1", "2.0.0", 1)]
    [DataRow("2.10.0", "2.9.9", 1)]
    [DataRow("2.0", "2.0.0", 0)]
    [DataRow("2.0.0", "2.0.0-beta.1", 1)]
    [DataRow("2.0.0-beta.1", "1.9.9", 1)]
    [DataRow("2.0.0-beta.2", "2.0.0-beta.10", -1)]
    [DataRow("2.0.0-alpha", "2.0.0-beta", -1)]
    [DataRow("2.0.0-beta", "2.0.0-beta.1", -1)]
    [DataRow("2.0.0-1", "2.0.0-alpha", -1)]
    public void Compares(string a, string b, int expected)
    {
        var (x, y) = (ReleaseVersion.Parse(a)!, ReleaseVersion.Parse(b)!);
        Assert.AreEqual(expected, Math.Sign(x.CompareTo(y)));
        Assert.AreEqual(-expected, Math.Sign(y.CompareTo(x)));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("latest")]
    [DataRow("2.x")]
    [DataRow("2.-1")]
    [DataRow("2.0.0-")]
    [DataRow("1.2.3.4.5")]
    [DataRow("99999999999.0")]
    public void RejectsWhatIsNotAVersion(string? text) => Assert.IsNull(ReleaseVersion.Parse(text));

    [TestMethod]
    public void ReadsARelease()
    {
        var release = ReleaseInfo.Parse("""{"tag_name":"v2.1.0","html_url":"https://github.com/xKleja/somike/releases/tag/v2.1.0","draft":false,"assets":[]}""")!;
        Assert.AreEqual("2.1.0", release.Version.ToString());
        Assert.AreEqual("https://github.com/xKleja/somike/releases/tag/v2.1.0", release.PageUrl);
        Assert.IsTrue(release.IsNewerThan(new(2, 0, 0)));
        Assert.IsFalse(release.IsNewerThan(new(2, 1, 0)));
    }

    [TestMethod]
    [DataRow("https://example.com/setup.exe")]
    [DataRow("https://github.com/xKleja/somike/releases.example.com/")]
    [DataRow("file:///C:/Windows/system32/calc.exe")]
    public void OnlyOpensPagesOfTheProject(string url) =>
        Assert.AreEqual(ReleaseInfo.AllReleases, ReleaseInfo.Parse($$"""{"tag_name":"3.0.0","html_url":"{{url}}"}""")!.PageUrl);

    [TestMethod]
    [DataRow("")]
    [DataRow("<html>")]
    [DataRow("[]")]
    [DataRow("{}")]
    [DataRow("""{"tag_name":5}""")]
    [DataRow("""{"tag_name":"nightly"}""")]
    [DataRow("""{"tag_name":"3.0.0","draft":true}""")]
    public void IgnoresOtherAnswers(string json) => Assert.IsNull(ReleaseInfo.Parse(json));

    [TestMethod]
    public void ChecksOnceADay()
    {
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        Assert.IsTrue(ReleaseInfo.IsCheckDue(default, now));
        Assert.IsFalse(ReleaseInfo.IsCheckDue(now.AddHours(-23), now));
        Assert.IsTrue(ReleaseInfo.IsCheckDue(now.AddHours(-24), now));
        Assert.IsTrue(ReleaseInfo.IsCheckDue(now.AddDays(3), now));
    }
}
