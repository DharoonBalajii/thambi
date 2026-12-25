using System.Globalization;
using System.Text;
using Thambi.Core.Ask;
using Thambi.Core.Library;

namespace Thambi.Core.Study;

/// <summary>
/// Kept with an answer that may be shown again: one from the AI, whole, to the first question of a
/// conversation. With the question's subject and the answer's marks this is all it depended on.
/// </summary>
/// <param name="Mode">The study mode by its name on the Mac, so an unknown one never spoils a conversation.</param>
/// <param name="Language">The answer language, the same way.</param>
/// <param name="Materials"><see cref="EarlierAnswer.Fingerprint"/> of the materials that were searched.</param>
public sealed record AskedWith(DateTimeOffset At, string Mode, string Language, string Materials)
{
    public static AskedWith Now(DateTimeOffset now, StudyMode mode, StudyLanguage language, IEnumerable<StudyMaterial> materials) =>
        new(now, NameOf(mode.ToString()), NameOf(language.ToString()), EarlierAnswer.Fingerprint(materials.Select(material => (material.Id, material.PassageCount))));

    /// <summary>"SameAsQuestion" is "sameAsQuestion" on the Mac.</summary>
    private static string NameOf(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}

/// <summary>
/// The same typed question again (EarlierAnswer.swift on the Mac): the answer the student already has, from
/// a kept conversation, instead of one more question to the AI. Only when nothing it depended on has
/// changed: the subject, the study mode, the marks, the language and the materials. Only the first
/// question of a conversation, because a later one means something only after the ones before it.
///
/// Both apps are held to the same table, Tests/fixtures/local-answers.json.
/// </summary>
public static class EarlierAnswer
{
    public static readonly TimeSpan MaximumAge = TimeSpan.FromDays(90);
    public const int FewestWords = 3;

    /// <summary>The materials a question is answered from, in a few letters that change when one is added,
    /// removed, moved or read again. Of the ids only, so it says nothing about what they are.</summary>
    public static string Fingerprint(IEnumerable<(Guid Id, int Passages)> materials)
    {
        // FNV-1a: short, and the same on both computers.
        var lines = materials.Select(m => m.Id.ToString("D").ToUpperInvariant() + ":" + m.Passages.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal);
        var hash = 0xcbf2_9ce4_8422_2325UL;
        foreach (var letter in Encoding.UTF8.GetBytes(string.Join('\n', lines))) hash = unchecked((hash ^ letter) * 0x0000_0100_0000_01b3UL);
        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>The newest answer to the same question. Null when the AI has to answer.</summary>
    /// <param name="asked">How the question would be asked now.</param>
    public static ConversationMessage? Find(string question, string? subject, StudyAnswerFormat format, AskedWith asked, IEnumerable<SavedConversation> conversations)
    {
        var words = LocalReply.Prepare(question);
        if (words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < FewestWords) return null;
        ConversationMessage? newest = null;
        foreach (var conversation in conversations)
        {
            for (var place = 1; place < conversation.Messages.Count; place++)
            {
                var before = conversation.Messages[place - 1];
                var answer = conversation.Messages[place];
                if (!before.IsStudent || answer.IsStudent || answer.AskedWith is not { } marked) continue;
                if (marked.Mode != asked.Mode || marked.Language != asked.Language || marked.Materials != asked.Materials) continue;
                if (before.Subject != subject || (answer.Format ?? StudyAnswerFormat.Normal) != format) continue;
                if (marked.At > asked.At || asked.At - marked.At > MaximumAge || marked.At <= newest?.AskedWith?.At) continue;
                if (LocalReply.Prepare(before.Text) == words) newest = answer;
            }
        }
        return newest;
    }

    /// <summary>"From your conversation on 12 December."</summary>
    public static string Line(DateTimeOffset at, TimeZoneInfo? zone = null) =>
        $"From your conversation on {TimeZoneInfo.ConvertTime(at, zone ?? TimeZoneInfo.Local).ToString("d MMMM", CultureInfo.InvariantCulture)}.";
}
