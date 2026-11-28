namespace Thambi.Core;

/// <summary>
/// Which built features ship (ThambiFeatures.swift on the Mac). A feature switched off here keeps
/// all its code and tests, so it can come back later; futureimplementations.md says what it needs.
/// </summary>
public static class ThambiFeatures
{
    /// <summary>"Do it for me": Thambi clicking and typing on the PC. Not shipped: no setting, no
    /// hand-over, and the AI is never told it can operate the computer.</summary>
    public static bool ComputerControl => false;
}
