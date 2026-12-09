using Furniture.Application.Common;

namespace Furniture.Tests.Customers;

/// <summary>Phone normalisation and text clean-up (pure rules, no database).</summary>
public sealed class PhoneAndTextRulesTests
{
    [Theory]
    [InlineData("9876543210", "9876543210")]
    [InlineData("98765 43210", "9876543210")]
    [InlineData("98765-43210", "9876543210")]
    [InlineData("+91 98765 43210", "9876543210")]
    [InlineData("+91-9876543210", "9876543210")]
    [InlineData("919876543210", "9876543210")]
    [InlineData("09876543210", "9876543210")]
    [InlineData("(011) 2345 6789", "01123456789")]
    [InlineData("0141 2345678", "01412345678")]
    [InlineData("+44 20 7946 0958", "+442079460958")]
    public void Valid_phone_numbers_are_normalised(string input, string expected)
    {
        Assert.True(PhoneNumber.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345")]           // too short
    [InlineData("1234567890")]      // 10 digits but not a mobile (must start 6-9)
    [InlineData("98765432101")]     // 11 digits, no leading 0
    [InlineData("98765abc10")]      // letters
    [InlineData("9876543210; DROP TABLE Customers")]
    [InlineData("++919876543210")]  // two plus signs
    [InlineData("98+76543210")]     // plus in the middle
    [InlineData("+0123456789")]     // country code cannot start with 0
    public void Invalid_phone_numbers_are_rejected(string input)
    {
        Assert.False(PhoneNumber.TryNormalize(input, out _));
    }

    [Fact]
    public void Single_line_text_is_trimmed_and_spaces_collapsed()
    {
        Assert.Equal("Ramesh Kumar", TextInput.CleanLine("  Ramesh    Kumar  "));
        Assert.Null(TextInput.CleanLine("   "));
    }

    [Fact]
    public void Multiline_text_keeps_line_breaks()
    {
        Assert.Equal("Shop 4,\nMain Road", TextInput.CleanMultiline("  Shop 4,\r\nMain Road  "));
    }

    [Fact]
    public void Control_characters_are_detected()
    {
        Assert.True(TextInput.HasControlCharacters("Bad\u0000Name"));
        Assert.False(TextInput.HasControlCharacters("Line 1\nLine 2", allowLineBreaks: true));
        Assert.True(TextInput.HasControlCharacters("Line 1\nLine 2"));
    }
}
