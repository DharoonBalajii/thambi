namespace Thambi.App.Pages;

/// <summary>
/// A page that can be handed something to show: <c>App.Main.Open("notes", new OpenNote(path))</c>.
/// <see cref="Show"/> can come before the page has loaded, and again while it is open.
/// </summary>
public interface IShowsRequest
{
    void Show(object what);
}

// What can be handed to a page. Small records, one per thing to show.

/// <summary>Notes: open this note (its file).</summary>
public sealed record OpenNote(string Path);

/// <summary>Source: a file of the library at one page, with the passage an answer used.</summary>
public sealed record OpenSource(Guid MaterialId, int? Page, string Passage);

/// <summary>Ask: put this question in the box, for a subject when there is one. Nothing is sent, unless
/// <paramref name="AskNow"/>: the student wrote it and pressed Ask on Today.</summary>
public sealed record AskAbout(string Question, string? Subject = null, bool AskNow = false);

/// <summary>Ask: open a saved conversation.</summary>
public sealed record OpenConversation(Guid Id);

/// <summary>Practice: the quiz set-up for this subject, or for one of its materials. Nothing is sent before the student starts it.</summary>
public sealed record StartQuiz(string? Subject, Guid? MaterialId = null);

/// <summary>Practice: the set-up for making flashcards from one material. Nothing is sent before the student starts it.</summary>
public sealed record StartCards(Guid MaterialId);

/// <summary>Practice: review the cards that are due, of one subject or of all.</summary>
public sealed record StartReview(string? Subject);

/// <summary>
/// A page the window may let go of while it is closed (MainWindow.Rest.cs). A page without this stays:
/// then what is typed or chosen on it is still there when the student comes back.
/// </summary>
public interface IMadeAgain
{
    /// <summary>Made again now, it would show the same. False as soon as the student typed or chose something that is only on the page.</summary>
    bool IsAsNew { get; }
}
