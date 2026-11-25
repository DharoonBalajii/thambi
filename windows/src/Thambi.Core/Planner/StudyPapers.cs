using System.Text;
using System.Text.RegularExpressions;
using Thambi.Core.Library;

namespace Thambi.Core.Planner;

public sealed record PaperQuestion(string Text, int? Marks, string? Year, string PaperTitle);

public sealed record RepeatedQuestion
{
    /// <summary>The clearest wording (the longest).</summary>
    public required string Text { get; init; }
    public int AskedCount { get; init; }
    public IReadOnlyList<string> Years { get; init; } = [];
    public int? Marks { get; init; }
    public string? Unit { get; init; }
    public string? Topic { get; init; }

    /// <summary>How much it is worth preparing: how often it comes times what it carries.</summary>
    public int Weight => AskedCount * Math.Max(2, Marks ?? 2);
}

/// <summary>What previous-year papers ask again and again (StudyPapers in StudyPlanner.swift). Free, on this PC.</summary>
public static class StudyPapers
{
    private static readonly Regex QuestionStart = new(
        @"^\s*(?:q\.?\s*)?(?:\d{1,2}\s*[\.\)]|\d{1,2}\s*\(?[a-h]\)|\(?[a-h]\)|\(?(?:i|ii|iii|iv|v|vi)\))\s+", RegexOptions.IgnoreCase);

    private static readonly Regex MarksAtEnd = new(
        @"[\(\[]\s*(\d{1,2})\s*(?:marks?|m)?\s*[\)\]]\s*$|\b(\d{1,2})\s*marks?\s*$", RegexOptions.IgnoreCase);

    private static readonly HashSet<string> TaskWords =
    [
        "explain", "describe", "discuss", "define", "write", "short", "note", "notes", "brief", "briefly",
        "detail", "neat", "diagram", "sketch", "suitable", "example", "examples", "differentiate",
        "distinguish", "compare", "list", "state", "give", "derive", "illustrate", "elaborate", "mention", "draw", "with", "help",
    ];

    public static string? Year(string text)
    {
        var match = Regex.Match(text, @"\b(19[89]\d|20[0-4]\d)\b");
        return match.Success ? match.Value : null;
    }

    /// <summary>Splits a paper's text into questions ("1.", "Q2", "12 (a)", "(b)"), reading marks like "(16)" or "[5 marks]".</summary>
    public static IReadOnlyList<PaperQuestion> Questions(string text, string paperTitle)
    {
        var year = Year(paperTitle) ?? Year(text.Length > 400 ? text[..400] : text);
        var pieces = new List<string>();
        var current = "";
        foreach (var rawLine in text.Split('\n', '\r'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            var match = QuestionStart.Match(line);
            if (match.Success)
            {
                if (current.Length > 0) pieces.Add(current);
                current = line[match.Length..];
            }
            else if (current.Length > 0)
            {
                current += " " + line;
            }
        }
        if (current.Length > 0) pieces.Add(current);

        var questions = new List<PaperQuestion>();
        foreach (var piece in pieces)
        {
            var (cleaned, marks) = RemovingMarks(piece);
            var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (words < 2 || cleaned.Length is < 12 or > 900) continue;
            var lower = cleaned.ToLowerInvariant();
            // Instructions to candidates are not questions.
            if (lower.StartsWith("answer all", StringComparison.Ordinal) || lower.StartsWith("answer any", StringComparison.Ordinal)) continue;
            if (lower.Contains("time:", StringComparison.Ordinal) && lower.Contains("marks", StringComparison.Ordinal) && words < 12) continue;
            questions.Add(new PaperQuestion(cleaned, marks, year, paperTitle));
        }
        return questions;
    }

    public static (string Text, int? Marks) RemovingMarks(string text)
    {
        var trimmed = text.Trim();
        var match = MarksAtEnd.Match(trimmed);
        if (!match.Success) return (trimmed, null);
        var digits = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        var without = trimmed.Remove(match.Index, match.Length).Trim();
        return (Regex.Replace(without, @"\s+", " "), int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The words that carry a question's meaning (no "explain", "with neat diagram").</summary>
    public static IReadOnlySet<string> MeaningWords(string text) =>
        StudyLibrary.SearchWords(text).Where(w => w.Length > 1 && !TaskWords.Contains(w)).ToHashSet();

    /// <summary>Questions grouped by shared words: the same when at least half of their meaning words match.</summary>
    public static IReadOnlyList<RepeatedQuestion> RepeatedQuestions(IReadOnlyList<PaperQuestion> questions, double threshold = 0.5)
    {
        var groups = new List<(HashSet<string> Words, List<PaperQuestion> Members)>();
        foreach (var question in questions)
        {
            var words = MeaningWords(question.Text);
            if (words.Count < 2) continue;
            var index = groups.FindIndex(group =>
            {
                var shared = group.Words.Count(words.Contains);
                return (double)shared / (group.Words.Count + words.Count - shared) >= threshold;
            });
            if (index >= 0)
            {
                groups[index].Members.Add(question);
                groups[index].Words.UnionWith(words);
            }
            else
            {
                groups.Add((words.ToHashSet(), [question]));
            }
        }
        return groups.Select(group => new RepeatedQuestion
        {
            Text = group.Members.MaxBy(m => m.Text.Length)!.Text,
            AskedCount = group.Members.Count,
            Years = group.Members.Select(m => m.Year).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray(),
            Marks = group.Members.Max(m => m.Marks),
        })
        .OrderByDescending(q => q.Weight).ThenByDescending(q => q.AskedCount).ThenBy(q => q.Text, StringComparer.Ordinal)
        .ToArray();
    }

    public const string UnitMappingSystemPrompt = """
        you sort a college student's previous-year exam questions into the units of their syllabus.

        reply with one line per question, in the same order, nothing else:
        number | unit name exactly as listed (or "other") | a topic of two to five words
        """;

    public static string UnitMappingPrompt(IReadOnlyList<RepeatedQuestion> questions, IReadOnlyList<string> units)
    {
        var prompt = new StringBuilder("units:\n" + string.Join('\n', units.Select(u => "- " + u)) + "\n\nquestions:\n");
        for (var i = 0; i < questions.Count; i++)
            prompt.Append($"{i + 1}. {(questions[i].Text.Length > 300 ? questions[i].Text[..300] : questions[i].Text)}\n");
        return prompt.ToString();
    }

    /// <summary>Reads "3 | Unit 2 Transactions | deadlock handling" lines back onto the questions.</summary>
    public static IReadOnlyList<RepeatedQuestion> ApplyUnitMapping(string reply, IReadOnlyList<RepeatedQuestion> questions, IReadOnlyList<string> units)
    {
        var result = questions.ToArray();
        foreach (var line in reply.Split('\n', '\r'))
        {
            var parts = line.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToArray();
            if (parts.Length < 2) continue;
            if (!int.TryParse(new string(parts[0].Where(char.IsAsciiDigit).ToArray()), out var number) || number < 1 || number > result.Length) continue;
            var unit = units.FirstOrDefault(u => string.Equals(u, parts[1], StringComparison.OrdinalIgnoreCase))
                ?? units.FirstOrDefault(u => parts[1].Contains(u, StringComparison.OrdinalIgnoreCase) || (parts[1].Length > 0 && u.Contains(parts[1], StringComparison.OrdinalIgnoreCase)));
            result[number - 1] = result[number - 1] with { Unit = unit, Topic = parts.Length >= 3 && parts[2].Length > 0 ? parts[2] : result[number - 1].Topic };
        }
        return result;
    }

    /// <summary>Marks each unit carries across the papers, highest first. Units no question touched are 0.</summary>
    public static IReadOnlyList<(string Unit, int Marks)> UnitWeights(IReadOnlyList<RepeatedQuestion> questions, IReadOnlyList<string> units) =>
        units.Select(unit => (Unit: unit, Marks: questions.Where(q => q.Unit == unit).Sum(q => q.AskedCount * (q.Marks ?? 2))))
            .OrderByDescending(x => x.Marks).ToArray();
}

public static class StudyUnits
{
    public const int MaximumUnits = 20;

    /// <summary>The units in a pasted syllabus ("Unit 2: Transactions", "Module 4 Networks"); with none named, every line is one.</summary>
    public static IReadOnlyList<string> Parse(string syllabus)
    {
        var lines = syllabus.Split('\n', '\r').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        var named = lines.Where(l => Regex.IsMatch(l, @"^(?:unit|module|chapter)\s*[-:.]?\s*(?:\d{1,2}|[ivx]{1,5})\b", RegexOptions.IgnoreCase)).ToArray();
        var chosen = named.Length > 0 ? named : lines.Select(l => Regex.Replace(l, @"^(?:[-*•]|\d{1,2}[.)])\s*", "")).ToArray();
        var seen = new HashSet<string>();
        return chosen
            .Select(l => Regex.Replace(l, @"\s+", " "))
            .Select(l => (l.Length > 80 ? l[..80] : l).Trim())
            .Where(l => l.Length >= 2 && seen.Add(l.ToLowerInvariant()))
            .Take(MaximumUnits).ToArray();
    }

    /// <summary>Gives each question the unit whose name shares the most words with it. Others are left alone.</summary>
    public static IReadOnlyList<RepeatedQuestion> MatchByWords(IReadOnlyList<RepeatedQuestion> questions, IReadOnlyList<string> units)
    {
        string[] generic = ["unit", "module", "chapter", "introduction", "basic", "concept"];
        var unitWords = units.Select(u => StudyLibrary.SearchWords(u).Except(generic).ToHashSet()).ToArray();
        return questions.Select(question =>
        {
            if (question.Unit is not null) return question;
            var words = StudyPapers.MeaningWords(question.Text);
            var scores = unitWords.Select(w => w.Count(words.Contains)).ToArray();
            if (scores.Length == 0 || scores.Max() == 0) return question;
            return question with { Unit = units[Array.IndexOf(scores, scores.Max())] };
        }).ToArray();
    }
}
