using OpenTabletArtist.Services;
using OtdHealth;
using Xunit;

namespace OpenTabletArtist.Tests;

public class PenOutputSettingsTests
{
    [Theory]
    [InlineData(null, PenOutputPreference.Automatic)]
    [InlineData("", PenOutputPreference.Automatic)]
    [InlineData("Automatic", PenOutputPreference.Automatic)]
    [InlineData("PenPointer", PenOutputPreference.PenPointer)]
    [InlineData("penpointer", PenOutputPreference.PenPointer)]
    [InlineData("VMultiWindowsInk", PenOutputPreference.VMultiWindowsInk)]
    [InlineData("1", PenOutputPreference.Automatic)]   // numbers never force a method
    [InlineData("42", PenOutputPreference.Automatic)]
    [InlineData("Something", PenOutputPreference.Automatic)]
    public void Parse_AcceptsOnlyKnownNames(string? stored, PenOutputPreference expected) =>
        Assert.Equal(expected, PenOutputSettings.Parse(stored));
}
