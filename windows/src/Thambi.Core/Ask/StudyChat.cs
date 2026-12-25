using System.Text.RegularExpressions;
using Thambi.Core.Ai;
using Thambi.Core.Library;
using Thambi.Core.Study;

namespace Thambi.Core.Ask;

/// <summary>What goes with a typed question besides its words (StudyChatModel.ask in StudyChat.swift).</summary>
public sealed record StudyChatContext
{
    /// <summary>Earlier questions and answers, from <see cref="StudyChatRules.History"/>.</summary>
    public IReadOnlyList<ConversationTurn> History { get; init; } = [];
    /// <summary>All the questions before this one, oldest first: "go on" searches with the last of them that
    /// asked for something.</summary>
    public IReadOnlyList<string> EarlierQuestions { get; init; } = [];
    public StudyLanguage Language { get; init; } = StudyLanguage.SameAsQuestion;
    /// <summary>The marks chosen above the question box, or those of the answer that goes on. Marks named in
    /// the question win.</summary>
    public StudyAnswerFormat Format { get; init; } = StudyAnswerFormat.Normal;
    /// <summary>The text of a file the student added (<see cref="OpenDocument.PromptSection"/>).</summary>
    public string? AttachedText { get; init; }
    public IReadOnlyList<LabeledImage> Pictures { get; init; } = [];
    /// <summary>The passages that were found, before the answer begins.</summary>
    public Action<IReadOnlyList<StudySource>>? OnSources { get; init; }
    /// <summary>The whole answer so far, each time some of it arrives. Not on the window's thread.</summary>
    public Action<string>? OnText { get; init; }
}

/// <summary>One question or answer on the Ask page (StudyChatMessage on the Mac).</summary>
public sealed record StudyChatMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required bool IsStudent { get; init; }
    public required string Text { get; init; }
    public IReadOnlyList<StudySource> Sources { get; init; } = [];
    public IReadOnlyList<int> CitedNumbers { get; init; } = [];
    public bool IsStreaming { get; init; }
    public string? ErrorText { get; init; }
    public string? SavedNotePath { get; init; }
    public StudyMode ModeUsed { get; init; } = StudyMode.Write;
    /// <summary>The subject the question was limited to, or null for all of them.</summary>
    public string? Subject { get; init; }
    public StudyAnswerFormat Format { get; init; } = StudyAnswerFormat.Normal;
    public double? CostRupees { get; init; }
    /// <summary>A model on a Mac wrote it, in a conversation that came from there.</summary>
    public string? LocalModel { get; init; }
    /// <summary>Asked about the screen and spoken, not answered from the notes.</summary>
    public bool IsAboutScreen { get; init; }
    /// <summary>With an answer that may be shown again when the same question is asked (<see cref="EarlierAnswer"/>).</summary>
    public AskedWith? AskedWith { get; init; }
    /// <summary>Shown again from an earlier conversation: when it was written.</summary>
    public DateTimeOffset? WrittenAt { get; init; }
    /// <summary>A sum that was worked out on this PC.</summary>
    public bool IsSum { get; init; }
    /// <summary>It reached the most it may be long, so it stops in the middle. Only known until the
    /// conversation is closed.</summary>
    public bool WasCutOff { get; init; }

    /// <summary>The quiet line under an answer that no AI was asked for, or null.</summary>
    public string? HereLine => IsSum ? "Worked out on this PC." : WrittenAt is { } at ? EarlierAnswer.Line(at) : null;

    /// <summary>The passages the answer named, in the order it named them.</summary>
    public IReadOnlyList<StudySource> CitedSources =>
        CitedNumbers.Select(number => Sources.FirstOrDefault(source => source.Number == number)).OfType<StudySource>().ToArray();
}

/// <summary>
/// The typed conversation as rules (StudyChat.swift): what goes along with the next question, what is
/// kept, and how an answer becomes a note.
/// </summary>
public static class StudyChatRules
{
    /// <summary>pairsForHistory(maximumPairs: 4) on the Mac.</summary>
    public const int MaximumPairs = 4;
    /// <summary>With a whole subject in memory the passages are only needed to name pages.</summary>
    public const int SourcesWithSubjectMemory = 3;

    /// <summary>For study modes that may not write. The Mac's words.</summary>
    public const string NoWritingRule = "\n- the student's study mode does not let you write for them: don't produce essays, full assignment answers or code to submit. explain and guide instead.";

    private static readonly Regex SourceNumber = new(@"\[\d{1,2}\]", RegexOptions.CultureInvariant);
    private static readonly Regex LineBreaks = new(@"\s*[\r\n]+\s*", RegexOptions.CultureInvariant);

    public static StudyAnswerFormat FormatFor(string question, StudyAnswerFormat chosen) => StudyAnswerFormatRules.Detected(question) ?? chosen;

    /// <summary>
    /// What Enter does with the typed words (send in AskPage.swift). "/quiz me osmosis" asks with that
    /// skill's words; "/qui" only completes the name, when one skill fits; anything else is asked as it is.
    /// </summary>
    /// <returns>The question to ask, or what the box should hold instead. Both null when nothing was typed.</returns>
    public static (string? Question, string? Completed) OnEnter(string typed, IReadOnlyList<StudySkill> skills, string? subject)
    {
        if (string.IsNullOrWhiteSpace(typed)) return (null, null);
        if (StudySkill.Matches(typed, skills) is not { } fitting) return (typed, null);
        var name = typed[1..].Trim();
        var named = fitting.FirstOrDefault(skill => skill.TopicIn(typed) is not null || string.Equals(name, skill.Name, StringComparison.OrdinalIgnoreCase));
        if (named is not null) return (named.Filled(named.TopicIn(typed), subject), null);
        return fitting.Count == 1 ? (null, $"/{fitting[0].Name} ") : (typed, null);
    }

    /// <summary>The question, with the shape of the answer behind it when marks were chosen or named.</summary>
    public static string UserPrompt(string question, StudyAnswerFormat format) =>
        format.Instruction() is { } shape ? $"{question}\n\n({shape})" : question;

    /// <summary>
    /// The last few complete questions with their answers, the answers shortened, so that a follow-up
    /// like "give an example" works. Source numbers belong to the passages of that answer and the next
    /// question gets new ones, so they are taken out.
    /// </summary>
    /// <param name="keepsTheEndOfTheLast">The student wants the last answer continued: its end goes along.</param>
    public static IReadOnlyList<ConversationTurn> History(IEnumerable<StudyChatMessage> earlier, bool keepsTheEndOfTheLast = false)
    {
        var pairs = new List<ConversationTurn>();
        string? question = null;
        foreach (var message in earlier)
        {
            if (message.IsStudent)
            {
                question = message.Text;
                continue;
            }
            if (question is not null && !string.IsNullOrWhiteSpace(message.Text) && message.ErrorText is null)
                pairs.Add(new ConversationTurn(question, SourceNumber.Replace(message.Text, "")));
            question = null;
        }
        var sent = pairs.TakeLast(MaximumPairs).ToArray();
        for (var i = 0; i < sent.Length; i++)
            sent[i] = sent[i] with { AssistantText = HistoryPlan.Shortened(sent[i].AssistantText, keepsTheEndOfTheLast && i == sent.Length - 1) };
        return sent;
    }

    /// <summary>The conversation as it is kept, or null while there is no answer: a question that failed on its own
    /// is not worth keeping, nor are sums, nor an answer that is in the list already.</summary>
    public static SavedConversation? Kept(Guid id, DateTimeOffset startedAt, DateTimeOffset now, IReadOnlyList<StudyChatMessage> messages)
    {
        var kept = messages.Where(message => !message.IsStreaming && message.ErrorText is null && message.Text.Length > 0).ToArray();
        if (kept.All(message => message.IsStudent || message.HereLine is not null)) return null;
        return new SavedConversation
        {
            Id = id,
            Subject = kept.LastOrDefault(message => message.IsStudent)?.Subject,
            CreatedAt = startedAt,
            UpdatedAt = now,
            Messages = kept.Select(message => new ConversationMessage
            {
                IsStudent = message.IsStudent,
                Text = message.Text,
                Sources = message.Sources,
                CitedNumbers = message.CitedNumbers,
                Subject = message.Subject,
                Format = message.Format,
                CostRupees = message.CostRupees,
                SavedNotePath = message.SavedNotePath,
                LocalModel = message.LocalModel,
                AskedWith = message.AskedWith,
                WrittenAt = message.WrittenAt,
                IsSum = message.IsSum,
            }).ToArray(),
        };
    }

    /// <summary>A kept conversation back on the page.</summary>
    /// <param name="noteIsThere">Whether a note still has its file: one that was deleted can be saved again.</param>
    public static IReadOnlyList<StudyChatMessage> Opened(SavedConversation conversation, Func<string, bool> noteIsThere) =>
        conversation.Messages.Select(message => new StudyChatMessage
        {
            IsStudent = message.IsStudent,
            Text = message.Text,
            Sources = message.Sources,
            CitedNumbers = message.CitedNumbers,
            Subject = message.Subject,
            Format = message.Format ?? StudyAnswerFormat.Normal,
            CostRupees = message.CostRupees,
            SavedNotePath = message.SavedNotePath is { } path && noteIsThere(path) ? path : null,
            LocalModel = message.LocalModel,
            AskedWith = message.AskedWith,
            WrittenAt = message.WrittenAt,
            IsSum = message.IsSum,
        }).ToArray();

    /// <summary>An answer as a note: the question is its title, and the passages it named stand at the end.</summary>
    public static (string Title, string Markdown) AsNote(string question, StudyChatMessage answer)
    {
        var line = LineBreaks.Replace(question.Trim(), " ");
        var markdown = $"# {ReadableText.Prefix(line, 80)}\n\n{answer.Text}";
        var cited = answer.Sources.Where(source => answer.CitedNumbers.Contains(source.Number)).ToArray();
        if (cited.Length > 0) markdown += "\n\n## Sources\n" + string.Join('\n', cited.Select(source => $"- [{source.Number}] {source.PlaceLabel}"));
        return (ReadableText.Prefix(line, 60), markdown);
    }
}
