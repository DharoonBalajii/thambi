namespace Thambi.Core.ComputerControl;

/// <summary>What the small card says while Thambi works (ControlCardPanelController.swift).</summary>
public sealed record ControlCard(string Headline, string? Detail, string StepText, bool IsRunning, bool IsWaiting, bool IsRisky)
{
    public const string RiskyLine = "Check this one before you allow it.";

    public static ControlCard For(ControlAgent agent)
    {
        static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
        string Step(int number) => $"Step {number} of {agent.MaximumSteps}";
        return agent.Phase switch
        {
            ControlPhase.Looking p => new("Looking at your screen", agent.TaskText.Split('\n')[0], Step(p.Step), true, false, false),
            ControlPhase.WaitingForApproval p => new(p.Description + "?", p.Why.Length == 0 ? null : Sentence(p.Why), Step(p.Step), true, true, p.IsRisky),
            ControlPhase.Acting p => new(p.Description, null, Step(p.Step), true, false, false),
            ControlPhase.Finished p => new(Sentence(p.Message), null, "", false, false, false),
            _ => new("Ready", null, "", false, false, false),
        };
    }
}
