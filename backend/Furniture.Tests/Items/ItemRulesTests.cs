using Furniture.Application.Common;

namespace Furniture.Tests.Items;

/// <summary>Item code, unit and quantity rules (pure rules, no database).</summary>
public sealed class ItemRulesTests
{
    [Theory]
    [InlineData("sofa-3s", "SOFA-3S")]
    [InlineData("  Sofa 3S  ", "SOFA-3S")]
    [InlineData("bed/q.01_a", "BED/Q.01_A")]
    public void Codes_are_trimmed_uppercased_and_spaces_become_dashes(string input, string expected)
    {
        Assert.Equal(expected, ItemRules.NormalizeCode(input));
        Assert.True(ItemRules.IsValidCode(expected));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]                                 // too short
    [InlineData("-SOFA")]                             // must start with a letter or digit
    [InlineData("SOFA#1")]                            // symbol not allowed
    [InlineData("SOFA'; DROP TABLE Items;--")]
    [InlineData("सोफा-1")]                            // only plain letters and digits
    public void Invalid_codes_are_rejected(string input)
    {
        Assert.False(ItemRules.IsValidCode(ItemRules.NormalizeCode(input)));
    }

    [Fact]
    public void Code_longer_than_50_characters_is_rejected()
    {
        Assert.False(ItemRules.IsValidCode(new string('A', 51)));
        Assert.True(ItemRules.IsValidCode(new string('A', 50)));
    }

    [Theory]
    [InlineData("PCS", "pcs")]
    [InlineData("  Sq   Ft ", "sq ft")]
    [InlineData("kg", "kg")]
    public void Units_are_cleaned_up(string input, string expected)
    {
        var unit = ItemRules.NormalizeUnit(input);

        Assert.Equal(expected, unit);
        Assert.True(ItemRules.IsValidUnit(unit));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("this unit name is far too long")]
    [InlineData("pcs; DROP")]
    public void Invalid_units_are_rejected(string input)
    {
        Assert.False(ItemRules.IsValidUnit(ItemRules.NormalizeUnit(input)));
    }

    [Theory]
    [InlineData(12.375, 3, true)]
    [InlineData(12.3755, 3, false)]
    [InlineData(10.50, 2, true)]
    [InlineData(10.505, 2, false)]
    public void Decimal_places_are_checked(double value, int decimals, bool expected)
    {
        Assert.Equal(expected, ItemRules.HasAtMostDecimals((decimal)value, decimals));
    }

    [Theory]
    [InlineData(12, "12")]
    [InlineData(12.5, "12.5")]
    [InlineData(12.375, "12.375")]
    public void Quantities_are_shown_without_trailing_zeros(double value, string expected)
    {
        Assert.Equal(expected, ItemRules.FormatQuantity((decimal)value));
    }
}
