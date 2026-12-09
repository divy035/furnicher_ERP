using System.Text;
using Furniture.Application.Common;

namespace Furniture.Tests.Reports;

/// <summary>CSV output is safe to open in Excel (pure rules, no database).</summary>
public sealed class CsvWriterTests
{
    private static string Decode(CsvWriter csv) => new UTF8Encoding(false).GetString(csv.ToBytes())[1..]; // skip the BOM char

    [Theory]
    [InlineData("=SUM(1+1)", "'=SUM(1+1)")]
    [InlineData("+91 98765", "'+91 98765")]
    [InlineData("-5+3", "'-5+3")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("  =1+1", "'  =1+1")] // leading spaces do not hide a formula
    [InlineData("\t=1", "'\t=1")]
    [InlineData("=HYPERLINK(\"http://x\",\"y\")", "\"'=HYPERLINK(\"\"http://x\"\",\"\"y\"\")\"")]
    public void Text_that_looks_like_a_formula_is_neutralised(string input, string expected)
    {
        Assert.Equal(expected, CsvWriter.Text(input));
    }

    [Theory]
    [InlineData("Ramesh Kumar", "Ramesh Kumar")]
    [InlineData("Shop 4, Main Road", "\"Shop 4, Main Road\"")]
    [InlineData("He said \"hi\"", "\"He said \"\"hi\"\"\"")]
    [InlineData("Line1\nLine2", "\"Line1\nLine2\"")]
    [InlineData(" padded ", "\" padded \"")]
    [InlineData("", "")]
    [InlineData("रमेश कुमार", "रमेश कुमार")]
    public void Cells_are_quoted_only_when_needed(string input, string expected)
    {
        Assert.Equal(expected, CsvWriter.Text(input));
    }

    [Fact]
    public void Numbers_dates_and_flags_are_written_in_one_format_on_every_computer()
    {
        var csv = new CsvWriter().Row("Name", "Amount", "Date", "Active", "Count", "Empty", "Advance")
            .Row("Ramesh", 1234.5m, new DateOnly(2026, 4, 5), true, 7, null, -500m);

        Assert.Equal("Name,Amount,Date,Active,Count,Empty,Advance\r\nRamesh,1234.50,2026-04-05,Yes,7,,-500.00\r\n", Decode(csv));
    }

    [Fact]
    public void A_negative_number_is_a_number_not_text()
    {
        // Only text is neutralised, so an advance balance stays a real negative number in the spreadsheet.
        Assert.Equal("-500.00", CsvWriter.Format(-500m));
        Assert.Equal("'-500", CsvWriter.Format("-500"));
    }

    [Fact]
    public void The_file_starts_with_a_utf8_byte_order_mark_so_excel_reads_rupee_and_hindi_correctly()
    {
        var bytes = new CsvWriter().Row("₹", "रमेश").ToBytes();

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Contains("₹,रमेश", Encoding.UTF8.GetString(bytes));
    }
}
