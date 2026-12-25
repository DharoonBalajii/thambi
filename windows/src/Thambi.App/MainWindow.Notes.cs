using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.App.Controls;
using Thambi.App.Pages;
using Thambi.Core.Notes;
using Thambi.Services.Library;

namespace Thambi.App;

/// <summary>
/// What the study window does for notes: shows those Thambi wrote, keeps one on top of other apps,
/// and sees to it that nothing typed is lost when a save fails, the window is closed or Thambi quits.
/// </summary>
public sealed partial class MainWindow
{
    private NotesBoxWindow? _notesBox;
    /// <summary>The student is working in this window now.</summary>
    private bool _isActive;

    private void StartNotes()
    {
        Activated += (_, args) => _isActive = args.WindowActivationState != WindowActivationState.Deactivated;
        var again = DispatcherQueue.CreateTimer();
        again.Interval = TimeSpan.FromSeconds(30);
        again.IsRepeating = false;
        again.Tick += OnSaveNotesAgain;
        // Comes from any thread, and after every save, also one that failed.
        _host.Desk.Changed += () => DispatcherQueue.TryEnqueue(() =>
        {
            if (_host.Desk.HasUnsaved && !again.IsRunning) again.Start();
        });
    }

    /// <summary>The disk was full, or a virus scanner held the file: perhaps not any more.</summary>
    private void OnSaveNotesAgain(DispatcherQueueTimer sender, object args) => _ = SaveNotesAsync();

    /// <summary>True when nothing is left that is only in memory. What goes wrong is said on the Notes page.</summary>
    private async Task<bool> SaveNotesAsync()
    {
        if (_host.IsErasing) return true;
        try
        {
            if (ContentFrame.Content is NotesPage page && !await page.SaveAsync()) return false;
            return !_host.Desk.HasUnsaved || await Task.Run(() => _host.Desk.Save());
        }
        catch (Exception error)
        {
            _host.Log.Warn($"Saving the notes failed: {error.GetType().Name}");
            return false;
        }
    }

    /// <summary>
    /// The notes the student asked for are in the list from now on. They are shown there when the
    /// student is looking at it and not writing; otherwise in the box, which takes no key from
    /// whatever they are doing.
    /// </summary>
    public async void ShowNotes(string markdown)
    {
        Guid? id = null;
        try { id = await Task.Run(() => _host.Desk.AddWritten(markdown)); }
        catch (Exception error) { _host.Log.Warn($"Notes Thambi wrote could not be saved: {error.GetType().Name}"); }

        if (id is { } saved && _isActive && ContentFrame.Content is NotesPage { IsBeingTyped: false } page)
        {
            page.ShowWritten(saved);
            return;
        }
        if (id is null) ShowNotice(NoteDesk.WrittenNotSaved);
        var (title, text) = NoteFileRules.FromWritten(markdown);
        KeepOnTop(id, title, text, takesKeyboard: false);
    }

    /// <summary>A note in the small window above the other apps, in place of the one that is there.</summary>
    public void KeepOnTop(Guid? id, string title, string text, bool takesKeyboard) =>
        (_notesBox ??= new NotesBoxWindow(_host)).ShowNote(id, title, text, takesKeyboard);

    /// <summary>Saves what was typed. When that can't be done, the student decides what becomes of it.</summary>
    public async Task<bool> MayQuitAsync()
    {
        if (await SaveNotesAsync()) return true;
        ShowAndFocus(false);
        ShowNotice(NoteDesk.CouldNotSave);
        var question = new ContentDialog
        {
            Title = "Your last note isn't saved",
            Content = new TextBlock { Text = "Thambi couldn't write it to the disk. You can copy it and paste it somewhere else, or keep Thambi open and make some space first.", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "Copy and quit",
            SecondaryButtonText = "Quit without it",
            CloseButtonText = "Keep Thambi open",
            DefaultButton = ContentDialogButton.Close,
        };
        // When another question is open, this one can't be asked, and Thambi stays open.
        switch (await PageDialog.ShowAsync(Root, question))
        {
            case ContentDialogResult.Primary:
                if (ClipboardCopy.CopyToKeep(_host.Desk.UnsavedText())) return true;
                ShowNotice("The note couldn't be copied, so Thambi stays open. Close other programs, then try again.");
                return false;
            case ContentDialogResult.Secondary:
                return true;
            default:
                return false;
        }
    }
}
