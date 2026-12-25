using Microsoft.VisualStudio.TestTools.UnitTesting;
using Somike.Controls;

namespace Somike.Tests;

[TestClass]
public class HotkeyTests
{
    private const uint Alt = HotkeyRules.Alt, Ctrl = HotkeyRules.Control, Shift = HotkeyRules.Shift, Win = HotkeyRules.Win;

    [TestMethod]
    [DataRow(0x70u, 0u)]  // F1
    [DataRow(0x87u, 0u)]  // F24
    [DataRow(0x61u, 0u)]  // number pad
    [DataRow(0x13u, 0u)]  // Pause
    [DataRow(0x91u, Shift)]  // Scroll Lock
    [DataRow(0xB3u, 0u)]  // play/pause
    [DataRow(0x4Du, Ctrl | Alt)]
    [DataRow(0x20u, Ctrl | Shift)]
    [DataRow(0x4Du, Win)]
    public void Allows(uint vk, uint mods) => Assert.AreEqual(HotkeyProblem.None, HotkeyRules.Check(vk, mods));

    [TestMethod]
    [DataRow(0x41u, 0u, HotkeyProblem.NeedsModifier)]
    [DataRow(0x41u, Shift, HotkeyProblem.NeedsModifier)]
    [DataRow(0x20u, 0u, HotkeyProblem.NeedsModifier)]
    [DataRow(0x2Cu, 0u, HotkeyProblem.NeedsModifier)]
    [DataRow(0x11u, Ctrl, HotkeyProblem.ModifierOnly)]
    [DataRow(0xA5u, Alt, HotkeyProblem.ModifierOnly)]
    [DataRow(0x5Bu, Win, HotkeyProblem.ModifierOnly)]
    [DataRow(0x73u, Alt, HotkeyProblem.UsedByWindows)]
    [DataRow(0x09u, Alt | Shift, HotkeyProblem.UsedByWindows)]
    [DataRow(0x2Eu, Ctrl | Alt, HotkeyProblem.UsedByWindows)]
    [DataRow(0x01u, Ctrl, HotkeyProblem.Unusable)]
    [DataRow(0x5Du, Ctrl, HotkeyProblem.Unusable)]
    [DataRow(0xE5u, Ctrl, HotkeyProblem.Unusable)]
    [DataRow(0x00u, Ctrl, HotkeyProblem.Unusable)]
    public void Refuses(uint vk, uint mods, HotkeyProblem expected)
    {
        Assert.AreEqual(expected, HotkeyRules.Check(vk, mods));
        Assert.AreNotEqual("", HotkeyRules.Explain(expected));
    }

    [TestMethod]
    public void TellsTheNumberPadFromTheArrowKeys()
    {
        Assert.IsTrue(HotkeyRules.IsNumberPadOff(0x23, 0x4F, extended: false));   // 1 with Num Lock off
        Assert.IsFalse(HotkeyRules.IsNumberPadOff(0x23, 0x4F, extended: true));   // the End key
        Assert.IsFalse(HotkeyRules.IsNumberPadOff(0x61, 0x4F, extended: false));  // 1 with Num Lock on
    }

    [TestMethod]
    public void WarnsAboutShortcutsOfOtherPrograms()
    {
        Assert.IsTrue(HotkeyRules.TakesCommonShortcut(0x43, Ctrl));
        Assert.IsFalse(HotkeyRules.TakesCommonShortcut(0x43, Ctrl | Alt));
        Assert.IsFalse(HotkeyRules.TakesCommonShortcut(0x70, Ctrl));
    }

    [TestMethod]
    public void NamesKeys()
    {
        var layout = HotkeyKeyboard.CurrentLayout;
        CollectionAssert.AreEqual(new[] { "Ctrl", "Alt", "Shift", "Win", "F13" }, HotkeyKeyboard.Parts(0x7C, Ctrl | Alt | Shift | Win, layout).ToArray());
        Assert.AreEqual("Num +", HotkeyKeyboard.Text(0x6B, 0));
        Assert.AreEqual("", HotkeyKeyboard.Text(0, 0));
        for (var vk = 1u; vk < 0xFF; vk++) Assert.AreNotEqual("", HotkeyKeyboard.KeyName(vk, layout));
    }

    [TestMethod]
    public void CapturePausesHotkeysExactlyOnce()
    {
        var sent = new List<bool>();
        var capture = new HotkeyCapture(sent.Add);
        object a = new(), b = new();
        capture.End(a);
        capture.Begin(a, () => capture.End(a));
        capture.Begin(a, () => capture.End(a));
        capture.Begin(b, () => capture.End(b));  // takes over without a gap
        capture.End(a);
        CollectionAssert.AreEqual(new[] { true }, sent);
        capture.End(b);
        capture.End(b);
        CollectionAssert.AreEqual(new[] { true, false }, sent);
        Assert.IsFalse(capture.IsActive);
    }
}
