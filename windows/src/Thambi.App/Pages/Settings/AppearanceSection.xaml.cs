using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Thambi.Core.Design;

namespace Thambi.App.Pages.SettingsSections;

/// <summary>Settings: the study window light, dark, or as Windows is set. MainWindow hears the setting change and shows it.</summary>
public sealed partial class AppearanceSection : UserControl
{
    /// <summary>False while the section itself sets the choice.</summary>
    private readonly bool _isReady;

    public AppearanceSection()
    {
        InitializeComponent();
        foreach (var appearance in ThambiAppearanceRules.All) Choices.Items.Add(appearance.Title());
        Choices.SelectedIndex = Math.Max(0, ThambiAppearanceRules.All.ToList().IndexOf(App.Host.Settings.Current.Appearance));
        _isReady = true;
    }

    private void OnChosen(object sender, SelectionChangedEventArgs e)
    {
        // Moving from one to the other can report "none" in between.
        if (!_isReady || Choices.SelectedIndex < 0) return;
        var chosen = ThambiAppearanceRules.All[Choices.SelectedIndex];
        if (chosen == App.Host.Settings.Current.Appearance) return;
        try
        {
            App.Host.Settings.Update(s => s with { Appearance = chosen });
            ProblemText.Visibility = Visibility.Collapsed;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ProblemText.Text = "That couldn't be saved. Check there is free space on this PC, then try again.";
            ProblemText.Visibility = Visibility.Visible;
        }
    }
}
