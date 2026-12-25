using System.Text;
using Thambi.Core.Practice;
using Thambi.Core.Study;

namespace Thambi.Core.Tests;

/// <summary>"Cards as a file" in Tests/study/main.swift, with the same table.</summary>
public class CardExportTests
{
    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("India", TimeSpan.FromMinutes(330), "India", "India");

    private static StudyCard Card(string front, string back, string subject = "OS", long due = 1_800_000_000) =>
        new() { Front = front, Back = back, Subject = subject, Due = DateTimeOffset.FromUnixTimeSeconds(due) };

    public static TheoryData<string, string, string> Fields => new()
    {
        { "Define work", "Define work", "Define work" },
        { "a, b", "a, b", "\"a, b\"" },
        { "say \"hi\"", "\"say \"\"hi\"\"\"", "\"say \"\"hi\"\"\"" },
        { "\"\u0301", "\"\"\"\u0301\"", "\"\"\"\u0301\"" },
        { "a\tb", "\"a\tb\"", "a\tb" },
        { "one\r\ntwo\rthree\nfour", "\"one\ntwo\nthree\nfour\"", "\"one\ntwo\nthree\nfour\"" },
        { "#include <stdio.h>", "\"#include <stdio.h>\"", "#include <stdio.h>" },
        { "<b> & <br>", "<b> & <br>", "<b> & <br>" },
        { "=HYPERLINK(\"x\",\"y\")", "\"=HYPERLINK(\"\"x\"\",\"\"y\"\")\"", "\"'=HYPERLINK(\"\"x\"\",\"\"y\"\")\"" },
        { "+1", "+1", "'+1" },
        { "-1", "-1", "'-1" },
        { "@SUM(A1)", "@SUM(A1)", "'@SUM(A1)" },
        { "\t=1", "\"\t=1\"", "'\t=1" },
        { "\r=1", "\"\n=1\"", "\"'\n=1\"" },
        { "a=b", "a=b", "a=b" },
        { "ஒளிச்சேர்க்கை é", "ஒளிச்சேர்க்கை é", "ஒளிச்சேர்க்கை é" },
        { "$x^2$ costs $5", "x² costs $5", "x² costs $5" },
        { "", "", "" },
    };

    [Theory]
    [MemberData(nameof(Fields))]
    public void EveryFieldComesOutWhole(string text, string anki, string csv)
    {
        Assert.Equal($"#separator:tab\n#html:false\n#deck:OS\n#columns:Front\tBack\n{anki}\tb\n", CardExport.Anki([Card(text, "b")], "OS"));
        Assert.EndsWith($"\na\t{anki}\n", CardExport.Anki([Card("a", text)], "OS"), StringComparison.Ordinal);
        Assert.Equal($"\uFEFFFront,Back,Subject,Due\r\n{csv},b,OS,2027-01-15\r\n", CardExport.Csv([Card(text, "b")], India));
    }

    [Fact]
    public void ADeckHasANameOnOneLine()
    {
        Assert.Equal("#separator:tab\n#html:false\n#deck:My Sub\n#columns:Front\tBack\n", CardExport.Anki([], " My\n Sub "));
        Assert.Contains("#deck:Thambi\n", CardExport.Anki([], " "));
    }

    [Fact]
    public void OfAllSubjectsEveryCardGoesToItsOwnDeck() =>
        Assert.Equal("#separator:tab\n#html:false\n#deck column:3\n#columns:Front\tBack\tDeck\na\tb\tOS\nc\td\tMy Sub\n",
            CardExport.Anki([Card("a", "b"), Card("c", "d", "My\tSub")], deck: null));

    [Fact]
    public void ASubjectIsNotAFormulaEither() =>
        Assert.EndsWith("a,b,'-OS,2027-01-15\r\n", CardExport.Csv([Card("a", "b", "-OS")], India), StringComparison.Ordinal);

    [Fact]
    public void TheDayIsTheStudentsOwn()
    {
        Assert.Contains("2027-01-16", CardExport.Csv([Card("a", "b", due: 1_800_045_000)], India));
        Assert.Contains("2027-01-15", CardExport.Csv([Card("a", "b", due: 1_800_045_000)], TimeZoneInfo.Utc));
    }

    [Fact]
    public void ExcelIsToldThatItIsUtf8() =>
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, new UTF8Encoding(false).GetBytes(CardExport.Csv([])).Take(3).ToArray());
}
