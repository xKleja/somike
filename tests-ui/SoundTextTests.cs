using Microsoft.VisualStudio.TestTools.UnitTesting;
using Somike.Pages;

namespace Somike.Tests;

[TestClass]
public class SoundTextTests
{
    [TestMethod]
    [DataRow(0u, "")]
    [DataRow(200u, "0:01")]
    [DataRow(2400u, "0:02")]
    [DataRow(59_800u, "1:00")]
    [DataRow(300_000u, "5:00")]
    public void Lengths(uint ms, string expected) => Assert.AreEqual(expected, SoundText.Length(ms));

    [TestMethod]
    public void SkipsWhatIsNotKnown() =>
        Assert.AreEqual("0:02 · Myinstants", SoundText.Join(SoundText.Length(2000), SoundText.Source("myinstants"), SoundText.License("unknown")));

    [TestMethod]
    public void NamesTheSite()
    {
        Assert.AreEqual("Freesound", SoundText.SourceOf("https://freesound.org/people/a/sounds/1/"));
        Assert.AreEqual("", SoundText.SourceOf("not a link"));
    }

    [TestMethod]
    public void CleansSearches()
    {
        Assert.AreEqual("air horn", SoundText.CleanQuery("  air \t horn "));
        Assert.AreEqual(SoundText.MaxQueryLength, SoundText.CleanQuery(new string('a', 500)).Length);
    }
}
