using CrispShot.Core.Hotkeys;
using Xunit;

namespace CrispShot.Tests.Hotkeys;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+PrintScreen", HotkeyModifiers.Ctrl, 0x2C)]
    [InlineData("Ctrl+Shift+PrintScreen", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x2C)]
    [InlineData("alt + prtscn", HotkeyModifiers.Alt, 0x2C)]
    [InlineData("Shift+PrtSc", HotkeyModifiers.Shift, 0x2C)]
    [InlineData("PrintScreen", HotkeyModifiers.None, 0x2C)]
    [InlineData("Control+Windows+S", HotkeyModifiers.Ctrl | HotkeyModifiers.Win, 0x53)]
    [InlineData("Win+Shift+F12", HotkeyModifiers.Win | HotkeyModifiers.Shift, 0x7B)]
    [InlineData("Ctrl+Alt+D5", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x35)]
    [InlineData("Ctrl+NumPad7", HotkeyModifiers.Ctrl, 0x67)]
    [InlineData("Ctrl++", HotkeyModifiers.Ctrl, 0xBB)]
    [InlineData("Ctrl+OemMinus", HotkeyModifiers.Ctrl, 0xBD)]
    [InlineData("Ctrl+Snapshot", HotkeyModifiers.Ctrl, 0x2C)]
    [InlineData("Ctrl+Next", HotkeyModifiers.Ctrl, 0x22)]
    public void ParsesValidGestures(string text, HotkeyModifiers mods, int vk)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var g));
        Assert.Equal(mods, g!.Modifiers);
        Assert.Equal(vk, g.VirtualKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+A+B")]
    [InlineData("A+Ctrl")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Hyper+A")]
    public void RejectsInvalidGestures(string? text) => Assert.False(HotkeyGesture.TryParse(text, out _));

    [Fact]
    public void ToStringIsCanonicalAndRoundTrips()
    {
        var g = HotkeyGesture.Parse("shift+win+ctrl+alt+prtscn");
        Assert.Equal("Ctrl+Alt+Shift+Win+PrintScreen", g.ToString());
        Assert.Equal("Ctrl+Alt+Shift+Win+PrtScn", g.ToDisplayString());
        Assert.Equal(g, HotkeyGesture.Parse(g.ToString()));
        Assert.Equal(g, HotkeyGesture.Parse(g.ToDisplayString()));
    }

    [Fact]
    public void EveryKeyRoundTripsThroughItsNames()
    {
        for (int vk = 0; vk < 256; vk++)
        {
            if (!VirtualKeys.IsSupported(vk)) continue;
            var g = new HotkeyGesture(HotkeyModifiers.Ctrl, vk);
            Assert.Equal(g, HotkeyGesture.Parse(g.ToString()));
            if (!VirtualKeys.GetDisplayName(vk).Contains("+")) Assert.Equal(g, HotkeyGesture.Parse(g.ToDisplayString()));
        }
    }

    [Fact]
    public void ModifierKeysAreNotHotkeyKeys()
    {
        Assert.True(VirtualKeys.IsModifierKey(0x10));
        Assert.True(VirtualKeys.IsModifierKey(0xA3));
        Assert.True(VirtualKeys.IsModifierKey(0x5B));
        Assert.False(VirtualKeys.IsModifierKey(0x2C));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new HotkeyGesture(HotkeyModifiers.Ctrl, 0x11));
    }

    [Fact]
    public void EqualityIgnoresTextForm()
    {
        Assert.Equal(HotkeyGesture.Parse("Ctrl+Shift+A"), HotkeyGesture.Parse("shift+ctrl+a"));
        Assert.Equal(HotkeyGesture.Parse("Ctrl+Shift+A").GetHashCode(), HotkeyGesture.Parse("shift+ctrl+a").GetHashCode());
        Assert.NotEqual(HotkeyGesture.Parse("Ctrl+A"), HotkeyGesture.Parse("Alt+A"));
    }
}
