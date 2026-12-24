namespace Thambi.Core.Dictation;

/// <summary>How typing went. When it stops part-way, what was already typed stays; the rest is dropped.</summary>
public enum TypingOutcome
{
    Typed,
    CouldNotType,
    /// <summary>A password field had the keyboard, at the start or part-way through.</summary>
    PasswordField,
    /// <summary>The student moved to another program while the words were being typed.</summary>
    MovedAway,
}

/// <summary>
/// Typing that keeps looking where the words are going (DictationTextInserter.swift). The keyboard
/// can move while a long sentence is typed: to a password field, or to another program the words
/// were not meant for.
/// </summary>
public static class GuardedTyping
{
    /// <summary>The most characters typed between two looks.</summary>
    public const int PieceLength = 16;
    public static readonly TimeSpan BetweenPieces = TimeSpan.FromMilliseconds(8);
    /// <summary>One odd answer can be a window redrawing itself, so it is asked again before giving up.</summary>
    public static readonly TimeSpan BeforeSecondLook = TimeSpan.FromMilliseconds(60);

    /// <summary>Why to stop, or null to carry on.</summary>
    public static TypingOutcome? ReasonToStop(int? startedInApp, int? appNow, bool isPasswordField)
    {
        if (isPasswordField) return TypingOutcome.PasswordField;
        return startedInApp == appNow ? null : TypingOutcome.MovedAway;
    }

    /// <summary>Pieces of at most <see cref="PieceLength"/> characters, never cutting an emoji in half.</summary>
    public static IReadOnlyList<string> Pieces(string text)
    {
        var pieces = new List<string>();
        for (var start = 0; start < text.Length;)
        {
            var length = Math.Min(PieceLength, text.Length - start);
            if (start + length < text.Length && char.IsHighSurrogate(text[start + length - 1])) length--;
            pieces.Add(text.Substring(start, length));
            start += length;
        }
        return pieces;
    }

    /// <param name="look">Asked before every piece: why to stop, or null.</param>
    /// <param name="send">Types one piece. False when Windows refused it.</param>
    public static async Task<TypingOutcome> TypeAsync(string text, Func<TypingOutcome?> look, Func<string, bool> send,
        Func<TimeSpan, CancellationToken, Task> delay, CancellationToken cancellationToken)
    {
        foreach (var piece in Pieces(text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (look() is not null)
            {
                await delay(BeforeSecondLook, cancellationToken).ConfigureAwait(false);
                if (look() is { } reason) return reason;
            }
            if (!send(piece)) return TypingOutcome.CouldNotType;
            await delay(BetweenPieces, cancellationToken).ConfigureAwait(false);
        }
        return TypingOutcome.Typed;
    }
}
