namespace Thambi.Core.Drawing;

/// <summary>Where drawings go. The ask flow shows one and then adds its parts as the voice reaches them.</summary>
public interface IDrawingPresenter
{
    /// <param name="buildsUp">Starts empty; each <see cref="RevealNextStep"/> adds the next part.</param>
    void Show(DrawingDescription drawing, bool buildsUp);
    void RevealNextStep();
    /// <summary>The voice ended, was stopped, or named fewer parts than the drawing has.</summary>
    void RevealAll();
}

/// <summary>What the drawing window is showing (DrawingPanelController's state, without the window).</summary>
public sealed class DrawingBoard : IDrawingPresenter
{
    private readonly object _gate = new();

    public DrawingDescription? Drawing { get; private set; }
    /// <summary>Null is all of it; a number is that many parts, while it builds up with the voice.</summary>
    public int? PartsShown { get; private set; }
    /// <summary>Any thread. True when it is a new drawing, false when another part of the same one shows.</summary>
    public event Action<bool>? Changed;

    public void Show(DrawingDescription drawing, bool buildsUp)
    {
        lock (_gate)
        {
            Drawing = drawing;
            PartsShown = buildsUp && drawing.StepCount > 1 ? 0 : null;
        }
        Changed?.Invoke(true);
    }

    public void RevealNextStep()
    {
        lock (_gate)
        {
            if (Drawing is null || PartsShown is not { } shown) return;
            PartsShown = shown + 1 >= Drawing.StepCount ? null : shown + 1;
        }
        Changed?.Invoke(false);
    }

    public void RevealAll()
    {
        lock (_gate)
        {
            if (PartsShown is null) return;
            PartsShown = null;
        }
        Changed?.Invoke(false);
    }

    /// <summary>For Save: the title without anything a file name cannot hold.</summary>
    public string SuggestedFileName
    {
        get
        {
            var title = Drawing?.Title is { Length: > 0 } given ? given : "Thambi drawing";
            return new string(title.Select(c => c is '/' or ':' or '\\' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? ' ' : c).ToArray()).Trim() + ".png";
        }
    }
}
