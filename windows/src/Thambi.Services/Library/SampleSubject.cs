using Thambi.Core;
using Thambi.Core.Study;
using Thambi.Services.Practice;
using Thambi.Services.Storage;

namespace Thambi.Services.Library;

/// <summary>
/// The sample subject to try Thambi with (StudySample.swift): its file is written to the Sample
/// folder and added like any other, and taking it out leaves nothing of it behind.
/// </summary>
public sealed class SampleSubject(string sampleDirectory, StudyLibraryStore library, PracticeStore practice, PlanStore plans, InsightsStore insights, IThambiLog? log = null)
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public bool IsAdded => library.Materials.Any(m => m.Subject == StudySample.Subject);

    /// <summary>False when it could not be written or read. Adding it twice still gives one.</summary>
    public async Task<bool> AddAsync(CancellationToken cancellationToken = default)
    {
        var file = Path.Combine(sampleDirectory, StudySample.FileName);
        try { DataFiles.Write(file, StudySample.Text); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The sample subject could not be written: {error.GetType().Name}");
            return false;
        }
        var result = await library.AddFilesAsync([file], StudySample.Subject, null, cancellationToken).ConfigureAwait(false);
        return result.Added.Count == 1;
    }

    /// <summary>Takes out its material, and the cards, the plan and the answers made from it.</summary>
    public void Remove()
    {
        foreach (var material in library.Materials.Where(m => m.Subject == StudySample.Subject)) library.Remove(material.Id);
        foreach (var card in practice.Cards(StudySample.Subject)) practice.Delete(card.Id);
        foreach (var plan in plans.Plans.Where(p => p.Subject == StudySample.Subject)) plans.Remove(plan.Id);
        insights.Forget(StudySample.Subject);
        try
        {
            if (Directory.Exists(sampleDirectory)) Directory.Delete(sampleDirectory, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The Sample folder could not be deleted: {error.GetType().Name}");
        }
    }
}
