using Microsoft.VisualStudio.TestTools.UnitTesting;
using Somike.Engine;
using Somike.Services;

namespace Somike.Tests;

[TestClass]
public class StatusCalmTests
{
    private static readonly EngineState Good = new()
    {
        Mics = [new("m", "Microphone"), new("n", "Headset")],
        MicId = "m",
        Injector = new(true, MicInUse: true),
        Sources = [new("a.exe", "A", Running: true, Active: true), new("b.exe", "B", Running: true), new("system", "All", Running: true, Active: true, System: true)],
        SourceId = "a.exe",
        Live = new(true, "live"),
    };
    private static readonly EngineState NotRunning = Good with { Injector = new(true, MicInUse: true, NotRunning: true) };
    // Windows Audio restarts.
    private static readonly EngineState Gone = Good with { View = "setup", Mics = [], MicId = "", Injector = new() };

    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
    private static StatusCalm Started() { StatusCalm calm = new(); calm.Update(Good, At(0)); return calm; }

    [TestMethod]
    public void TheFirstStateShowsAtOnce()
    {
        StatusCalm calm = new();
        Assert.IsTrue(calm.Update(NotRunning, At(0)).Injector.NotRunning);
        Assert.IsNull(calm.Due);
    }

    [TestMethod]
    public void AProblemShowsAfterASecondAndGoesAfterTwo()
    {
        var calm = Started();
        Assert.IsFalse(calm.Update(NotRunning, At(1)).Injector.NotRunning);
        Assert.AreEqual(At(2), calm.Due);
        Assert.IsTrue(calm.Update(NotRunning, At(2)).Injector.NotRunning);
        Assert.IsTrue(calm.Update(Good, At(3)).Injector.NotRunning);
        Assert.IsTrue(calm.Update(Good, At(5)).Injector.NotRunning);
        Assert.IsFalse(calm.Update(Good, At(5.25)).Injector.NotRunning);
        Assert.IsNull(calm.Due);
    }

    [TestMethod]
    [DataRow(0.3)]
    [DataRow(0.7)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void WhatFlipsChangesTheScreenOnceAtMost(double period)
    {
        var calm = Started();
        var bad = NotRunning with { MicMutedInWindows = true, Live = new(true, "error", "Audio changed, reconnecting"), Sources = Good.Sources.Where(a => a.Id != "b.exe").ToArray() };
        List<string> seen = [];
        for (var t = 0.0; t < 60; t += 0.05)
        {
            var s = calm.Update((int)(t / period) % 2 == 1 ? bad : Good, At(t));
            seen.Add($"{s.Injector.NotRunning} {s.MicMutedInWindows} {s.Live.Phase} {s.Sources.Count}");
        }
        Assert.IsTrue(seen.Zip(seen.Skip(1)).Count(p => p.First != p.Second) <= 1, string.Join(", ", seen.Distinct()));
    }

    [TestMethod]
    public void AMicrophoneThatComesBackSoonIsNotMissed()
    {
        var calm = Started();
        var s = calm.Update(Gone, At(1));
        Assert.AreEqual(("main", "m", 2, true), (s.View, s.MicId, s.Mics.Count, s.Injector.Installed));
        Assert.AreEqual("main", calm.Update(Gone, At(3)).View);
        Assert.AreEqual("main", calm.Update(Good, At(3.1)).View);
        Assert.AreEqual("main", calm.Update(Gone, At(4)).View);
        Assert.AreEqual("setup", calm.Update(Gone, At(6.3)).View);
    }

    [TestMethod]
    public void TimeWithoutAMicrophoneDoesNotProveThatAProblemIsGone()
    {
        var calm = Started();
        calm.Update(NotRunning, At(1));
        calm.Update(NotRunning, At(2));
        calm.Update(Good, At(3));
        calm.Update(Gone, At(3.5));
        Assert.IsTrue(calm.Update(Good, At(5.4)).Injector.NotRunning);
        Assert.IsFalse(calm.Update(Good, At(7.65)).Injector.NotRunning);
    }

    [TestMethod]
    public void WhatTheUserDoesShowsAtOnce()
    {
        var calm = Started();
        Assert.IsFalse(calm.Update(Good with { Live = new() }, At(1)).Live.On);
        Assert.AreEqual("waiting", calm.Update(Good with { Live = new(true, "waiting") }, At(2)).Live.Phase);
        var other = Good with { SourceId = "b.exe" };
        Assert.AreEqual("b.exe", calm.Update(other, At(3)).SourceId);
        var headset = other with { MicId = "n", View = "setup", Injector = new() };
        Assert.AreEqual("setup", calm.Update(headset, At(4), Expected.Anything).View);
        // After setup: ready shows at once, a microphone that is gone again does not.
        Assert.AreEqual("main", calm.Update(other with { MicId = "n" }, At(5), Expected.Improvement).View);
        Assert.AreEqual("main", calm.Update(headset, At(6), Expected.Improvement).View);
    }

    [TestMethod]
    public void AppsComeAndGoCalmly()
    {
        var calm = Started();
        var system = Good.Sources[2];
        AudioApp a = Good.Sources[0], c = new("c.exe", "C", Running: true, Active: true);
        EngineState With(params AudioApp[] apps) => Good with { Sources = apps };
        string Ids(EngineState s) => string.Join(' ', s.Sources.Select(x => x.Id));
        Assert.AreEqual("a.exe b.exe system", Ids(calm.Update(With(a, c, system), At(1))));
        Assert.AreEqual("a.exe c.exe b.exe system", Ids(calm.Update(With(a, c, system), At(2))));
        Assert.AreEqual("a.exe c.exe system", Ids(calm.Update(With(a, c, system), At(3.25))));
        // A pause between two songs is not "Quiet".
        Assert.IsTrue(calm.Update(With(a with { Active = false }, c, system), At(4)).Sources[0].Active);
        Assert.IsFalse(calm.Update(With(a with { Active = false }, c, system), At(6.25)).Sources[0].Active);
    }
}
