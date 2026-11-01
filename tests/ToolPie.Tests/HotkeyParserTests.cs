using ToolPie.Core.Keys;
using Xunit;

namespace ToolPie.Tests;

public class HotkeyParserTests
{
    [Fact]
    public void ParsesWinAltSpace()
    {
        Assert.True(HotkeyParser.TryParse("Win+Alt+Space", out var mods, out var vk));
        Assert.Equal(Win + Alt, mods);
        Assert.Equal(0x20u, vk);
    }

    [Fact]
    public void ParsesCtrlAltF12()
    {
        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+F12", out var mods, out var vk));
        Assert.Equal(Ctrl + Alt, mods);
        Assert.Equal(0x7Bu, vk);
    }

    [Fact]
    public void ParsesSingleLetterAndDigit()
    {
        Assert.True(HotkeyParser.TryParse("Ctrl+Shift+A", out var mods, out var vkA));
        Assert.Equal(Ctrl + Shift, mods);
        Assert.Equal((uint)'A', vkA);

        Assert.True(HotkeyParser.TryParse("Win+1", out _, out var vk1));
        Assert.Equal((uint)'1', vk1);
    }

    [Fact]
    public void RejectsUnknownModifierOrEmpty()
    {
        Assert.False(HotkeyParser.TryParse("Foo+Space", out _, out _));
        Assert.False(HotkeyParser.TryParse("", out _, out _));
        Assert.False(HotkeyParser.TryParse(null, out _, out _));
    }

    private const uint Alt = HotkeyParser.ModAlt;
    private const uint Ctrl = HotkeyParser.ModControl;
    private const uint Shift = HotkeyParser.ModShift;
    private const uint Win = HotkeyParser.ModWin;
}
