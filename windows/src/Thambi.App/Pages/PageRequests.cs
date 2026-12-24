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

/// <summary>Ask: put this question in the box, for a subject when there is one. Nothing is sent.</summary>
public sealed record AskAbout(string Question, string? Subject = null);

/// <summary>Ask: open a saved conversation.</summary>
public sealed record OpenConversation(Guid Id);

/// <summary>Practice: the quiz set-up for this subject. Nothing is sent before the student starts it.</summary>
public sealed record StartQuiz(string? Subject);

/// <summary>Practice: review the cards that are due, of one subject or of all.</summary>
public sealed record StartReview(string? Subject);
