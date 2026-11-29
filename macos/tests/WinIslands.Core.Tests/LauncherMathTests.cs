using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>#34 launcher smart-input logic (calculator + unit conversion).</summary>
public class LauncherMathTests
{
    [Theory]
    [InlineData("2+3*4", "14")]
    [InlineData("(2+3)*4", "20")]
    [InlineData("=10/4", "2.5")]
    [InlineData("2 + 2", "4")]
    [InlineData("-3+1", "-2")]
    [InlineData("10%3", "1")]
    [InlineData("1.5*2", "3")]
    [InlineData("（2＋3）×4", "20")]
    public void TryCalculate_EvaluatesExpressions(string input, string expected)
    {
        Assert.True(LauncherMath.TryCalculate(input, out var result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("12")]
    [InlineData("2+")]
    [InlineData("(2+3")]
    [InlineData("2+3)")]
    [InlineData("2^3")]
    [InlineData("1/0")]
    [InlineData("0/0")]
    [InlineData("2;3")]
    public void TryCalculate_RejectsInvalidInput(string input)
    {
        Assert.False(LauncherMath.TryCalculate(input, out _));
    }

    [Fact]
    public void TryCalculate_DoesNotExecuteArbitraryText()
    {
        Assert.False(LauncherMath.TryCalculate("System.IO.File.Delete(1)", out _));
        Assert.False(LauncherMath.TryCalculate("2+3; rm -rf /", out _));
    }

    [Theory]
    [InlineData("10 km to mi", "10 km = 6.213711922373 mi")]
    [InlineData("5 mi to km", "5 mi = 8.04672 km")]
    [InlineData("100 c to f", "100 c = 212 f")]
    [InlineData("32 f to c", "32 f = 0 c")]
    [InlineData("1 kg to lb", "1 kg = 2.204622621849 lb")]
    [InlineData("1 gal to l", "1 gal = 3.785411784 l")]
    public void TryConvertUnit_ConvertsCompatibleUnits(string input, string expected)
    {
        Assert.True(LauncherMath.TryConvertUnit(input, out var result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("1 kg to m")]
    [InlineData("abc to km")]
    [InlineData("1 km to")]
    [InlineData("")]
    public void TryConvertUnit_RejectsInvalidOrIncompatibleInput(string input)
    {
        Assert.False(LauncherMath.TryConvertUnit(input, out _));
    }
}
