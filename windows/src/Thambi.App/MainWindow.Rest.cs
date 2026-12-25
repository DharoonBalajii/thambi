using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Thambi.App.Pages;

namespace Thambi.App;

/// <summary>
/// What becomes of the pages while the window is closed. Thambi then waits in the notification area for
/// days, and a page with all its rows and pictures would lie in memory for nobody. So half a minute after
/// closing, the page goes, if it can be made again without the student missing anything
/// (<see cref="IMadeAgain"/>), and it is made again before the window is seen.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Who closes the window by mistake finds everything where it was.</summary>
    private static readonly TimeSpan RestsAfter = TimeSpan.FromSeconds(30);

    private DispatcherQueueTimer? _restTimer;
    /// <summary>The page that is to be made again, or null when the page is there.</summary>
    private Type? _restingPage;
    /// <summary>The question that was heard last, for the Ask page when that is made again.</summary>
    private string? _heardQuestion;

    private void RestSoon()
    {
        if (_restTimer is null)
        {
            _restTimer = DispatcherQueue.CreateTimer();
            _restTimer.Interval = RestsAfter;
            _restTimer.IsRepeating = false;
            _restTimer.Tick += OnTimeToRest;
        }
        _restTimer.Start();
    }

    private void OnTimeToRest(DispatcherQueueTimer sender, object args)
    {
        if (_closingForReal || AppWindow.IsVisible || Palette.IsOpen) return;
        // A question that waits for an answer, or a menu, belongs to the page.
        if (Root.XamlRoot is not { } root || VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count > 0) return;
        if (ContentFrame.Content is not IMadeAgain { IsAsNew: true } page) return;
        _heardQuestion = (page as AskPage)?.HeardQuestion;
        _restingPage = page.GetType();
        ContentFrame.Content = null;
        // Nothing else happens now that would make .NET look for what is not needed any more.
        // Behind everything else, so that the page has been told that it is gone.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false));
    }

    /// <summary>Before the window is shown, and before anything goes to another page.</summary>
    private void EndRest()
    {
        _restTimer?.Stop();
        if (_restingPage is not { } page) return;
        _restingPage = null;
        var depth = ContentFrame.BackStackDepth;
        ContentFrame.Navigate(page, this);
        // It is the same place as before, and not one to go back to.
        if (ContentFrame.BackStackDepth > depth) ContentFrame.BackStack.RemoveAt(ContentFrame.BackStackDepth - 1);
        if (_heardQuestion is { } heard) (ContentFrame.Content as AskPage)?.ShowHeardQuestion(heard);
        _heardQuestion = null;
    }
}
