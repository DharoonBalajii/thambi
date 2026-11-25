using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Thambi.Core;
using Thambi.Core.ComputerControl;
using Thambi.Platform.Windows.Shell;
using Windows.Graphics;

namespace Thambi.App;

/// <summary>
/// The small card shown while Thambi works: what the next step is, why, and whether it waits for
/// Enter. It floats above other apps without taking the keyboard, is left out of screenshots, and
/// moves to the other end of the screen when the spot about to be clicked is under it.
/// </summary>
public sealed partial class ControlCardWindow : Window
{
    private const int CardWidth = 400, CardHeight = 150, Margin = 14;
    private readonly ControlAgent _agent;
    private readonly DispatcherQueueTimer _goAway;
    private bool _isAtBottom;

    public ControlCardWindow(ControlAgent agent)
    {
        _agent = agent;
        InitializeComponent();
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        }
        AppWindow.IsShownInSwitchers = false;
        FloatingWindow.Prepare(WinRT.Interop.WindowNative.GetWindowHandle(this));
        _goAway = DispatcherQueue.CreateTimer();
        _goAway.Interval = TimeSpan.FromSeconds(6);
        _goAway.IsRepeating = false;
        _goAway.Tick += (_, _) => AppWindow.Hide();
        _agent.PhaseChanged += _ => DispatcherQueue.TryEnqueue(Update);
        // Moved before the click, not after: wait until it has happened.
        _agent.TargetChosen += point =>
        {
            using var moved = new ManualResetEventSlim();
            if (DispatcherQueue.TryEnqueue(() => { KeepClearOf(point); moved.Set(); })) moved.Wait(300);
        };
    }

    private void Update()
    {
        var card = ControlCard.For(_agent);
        HeadlineText.Text = card.Headline;
        DetailText.Text = card.Detail ?? "";
        DetailText.Visibility = card.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        RiskyText.Text = ControlCard.RiskyLine;
        RiskyText.Visibility = card.IsRisky ? Visibility.Visible : Visibility.Collapsed;
        StepText.Text = card.StepText;
        Actions.Visibility = card.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        AllowButton.Visibility = card.IsWaiting ? Visibility.Visible : Visibility.Collapsed;

        _goAway.Stop();
        if (_agent.Phase is ControlPhase.Idle)
        {
            AppWindow.Hide();
            return;
        }
        if (!card.IsRunning) _goAway.Start();
        // Quiet mode: the card stays away unless a step is waiting.
        if (!card.IsWaiting && !App.Host.Settings.Current.ControlStepsVisible)
        {
            AppWindow.Hide();
            return;
        }
        if (_agent.Phase is ControlPhase.Looking { Step: 1 }) _isAtBottom = false;
        Place();
        AppWindow.Show(activateWindow: false);
    }

    private void Place()
    {
        var scale = Root.XamlRoot?.RasterizationScale ?? 1;
        var area = DisplayArea.GetFromPoint(FloatingWindow.PointerPosition() is var (x, y) ? new PointInt32(x, y) : default, DisplayAreaFallback.Primary).WorkArea;
        var (width, height, gap) = ((int)(CardWidth * scale), (int)(CardHeight * scale), (int)(Margin * scale));
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, _isAtBottom ? area.Y + area.Height - height - gap : area.Y + gap, width, height));
    }

    private void KeepClearOf(PointD point)
    {
        if (!AppWindow.IsVisible) return;
        var frame = new RectD(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height).Inflate(24);
        if (!frame.Contains(point)) return;
        _isAtBottom = !_isAtBottom;
        Place();
    }

    private void OnStop(object sender, RoutedEventArgs e) => _agent.Stop();
    private void OnAllow(object sender, RoutedEventArgs e) => _agent.Approve();
}
