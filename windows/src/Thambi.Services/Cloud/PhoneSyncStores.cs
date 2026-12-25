using Thambi.Core;
using Thambi.Core.Library;
using Thambi.Core.Planner;
using Thambi.Core.Sync;
using Thambi.Services.Library;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Cloud;

/// <summary>
/// This PC's side of "Send to my phone": hands the flashcards, notes, exam plans and study days to
/// PhoneSync.cs, and puts into the stores what came back. What comes from the phone is not a review of
/// this PC, so nothing here counts for the streak a second time.
/// </summary>
internal sealed class PhoneSyncStores : IDisposable
{
    private readonly PracticeStore _practice;
    private readonly PlanStore _plans;
    private readonly StudyProgressStore _progress;
    private readonly StudyLibraryStore _library;
    /// <summary>The files themselves and not the library's list: a note that is missing from the list is not deleted.</summary>
    private readonly PhoneSyncNotes _notes;
    private readonly string _scans;
    private readonly IThambiLog _log;

    /// <summary>The cards of the last snapshot. A card that changed since then is not written over.</summary>
    private Dictionary<string, SyncCard> _cards = [];

    public PhoneSyncStores(AppPaths paths, PracticeStore practice, PlanStore plans, StudyProgressStore progress, StudyLibraryStore library, Action<string> delete, IThambiLog log)
    {
        _practice = practice;
        _plans = plans;
        _progress = progress;
        _library = library;
        _notes = new PhoneSyncNotes(paths.NotesDirectory, delete);
        HadNotesFolder = !paths.NotesFolderWasMissing;
        _scans = paths.FromPhoneDirectory;
        _log = log;
        // The library's list changes whenever a note was saved or deleted.
        _practice.Changed += SomethingChanged;
        _plans.Changed += SomethingChanged;
        _progress.Changed += SomethingChanged;
        _library.Changed += SomethingChanged;
    }

    /// <summary>Something changed that may have to be sent. Comes on any thread, and often.</summary>
    public event Action? Changed;

    /// <summary>Whether the note in this file has edits that are not saved yet.</summary>
    public Func<string, bool>? IsNoteBeingEdited { get; set; }

    /// <summary>Whether the stores found their files at the start. Without them they are empty, and that is no deletion.</summary>
    public bool CardsWereRead => _practice.FileAtStart == StoreFile.Read;
    public bool PlansWereRead => _plans.FileAtStart == StoreFile.Read;
    public bool HadNotesFolder { get; }

    /// <summary>The folder can go at any time.</summary>
    public bool HasNotesFolder => _notes.Exists;

    private void SomethingChanged() => Changed?.Invoke();

    // ---------------------------------------------------------------- what is here

    /// <summary>Everything that can be sent, of these kinds. A part that can't be read is null, which is not the same as empty.</summary>
    public SyncSnapshot Snapshot(IReadOnlySet<SyncGroup> kinds, SyncState state)
    {
        List<SyncCard>? cards = null;
        // A file that is there and could not be read: what is in it isn't known until the next start.
        if (kinds.Contains(SyncGroup.Cards) && _practice.FileAtStart != StoreFile.OutOfReach) cards = _practice.Cards().Select(SyncCard.From).ToList();
        _cards = [];
        foreach (var card in cards ?? []) _cards.TryAdd(card.Id, card);

        var plans = kinds.Contains(SyncGroup.Plans) && _plans.FileAtStart != StoreFile.OutOfReach ? PlansIn(state) : null;
        var (reviews, minutes) = _progress.OwnDays;
        return new SyncSnapshot
        {
            Cards = cards,
            Notes = kinds.Contains(SyncGroup.Notes) ? _notes.Read(PhoneSyncRules.KnownNotes(state), IsEdited) : null,
            Plans = plans,
            Days = plans is null ? [] : SyncDay.Own(state.Device, reviews, minutes),
        };
    }

    /// <summary>Null when a plan that was sent can't be put into words any more: it must not look deleted.</summary>
    private List<SyncLocalPlan>? PlansIn(SyncState state)
    {
        var plans = new List<SyncLocalPlan>();
        foreach (var plan in _plans.Plans)
        {
            var days = plan.Days.Select(day => new SyncPlanDay(day.Key, day.Tasks)).ToList();
            if (SyncLocalPlan.From(plan.Id, plan.Subject, StudyDay.Key(plan.ExamDate), plan.Units, days, plan.Questions, plan.DoneTaskIds, plan.CreatedAt) is { } local) plans.Add(local);
            else if (PhoneSyncRules.Knows(plan.Id, state)) return null;
        }
        return plans;
    }

    /// <summary>When it can't be said, the note counts as being edited: then it is left alone.</summary>
    private bool IsEdited(string path)
    {
        try { return IsNoteBeingEdited?.Invoke(path) ?? false; }
        catch (Exception error)
        {
            _log.Warn($"Send to my phone: whether a note is being edited isn't known: {error.GetType().Name}");
            return true;
        }
    }

    // ---------------------------------------------------------------- what came back

    /// <summary>
    /// Carries out everything but scans, right after a snapshot. Gives back the names of notes that had to
    /// be called something else. Throws <see cref="PhoneSyncChangedMeanwhile"/>, or what the disk said;
    /// no note was lost then, and all of it may come again.
    /// </summary>
    public IReadOnlyDictionary<string, string> Perform(IReadOnlyList<SyncAction> actions)
    {
        if (actions.Count == 0) return new Dictionary<string, string>();
        // The notes last: the names they get are only known here, so nothing may fail after them.
        var changed = actions.OfType<SyncAction.PutCard>().Select(action => action.Card).ToList();
        var removed = actions.OfType<SyncAction.RemoveCard>().Select(action => action.Id).ToHashSet();
        if (!_practice.TakeFromPhone(changed, removed, _cards)) throw new PhoneSyncChangedMeanwhile();
        _plans.TakeFromPhone(actions.OfType<SyncAction.SetTick>().ToList());
        try { return _notes.Perform(actions); }
        finally
        {
            // The library hears of every file that did change, also when one of them could not be.
            _library.NoteFilesChanged(_notes.Changes.Written, _notes.Changes.Removed);
        }
    }

    /// <summary>Whether everything the stores hold is on the disk. What isn't would look deleted after the next start.</summary>
    public bool IsSaved() => _practice.IsSaved() && _plans.IsSaved();

    /// <summary>Puts the pages into the library as one PDF, the way the student adds a file.</summary>
    public async Task<PhoneSyncScanResult> KeepAsync(SyncScan scan, CancellationToken cancellationToken)
    {
        var file = PhoneSyncScan.FileFor(scan, _scans);
        if (PhoneSyncScan.Write(scan, file) is var result and not PhoneSyncScanResult.Kept) return result;
        var subject = StudyLibrary.CleanedSubjectName(scan.Subject ?? "");
        subject = _library.Subjects.FirstOrDefault(known => string.Equals(known, subject, StringComparison.OrdinalIgnoreCase)) ?? subject;
        var added = (await _library.AddFilesAsync([file], subject, null, cancellationToken).ConfigureAwait(false)).Added;
        // The pages leave the server after this, so they have to be on this PC, and listed.
        return added.Count == 1 && _library.IsListed(added[0].Id) ? PhoneSyncScanResult.Kept : PhoneSyncScanResult.NotSaved;
    }

    /// <summary>The study days of the student's other devices, for the streak.</summary>
    public void Show(IReadOnlyCollection<SyncDay> days) => _progress.ShowOtherDevices(days);

    public void Dispose()
    {
        _practice.Changed -= SomethingChanged;
        _plans.Changed -= SomethingChanged;
        _progress.Changed -= SomethingChanged;
        _library.Changed -= SomethingChanged;
    }
}
