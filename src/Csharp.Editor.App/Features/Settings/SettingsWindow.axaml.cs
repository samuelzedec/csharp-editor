using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Settings;

internal sealed partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        Opened += (_, _) =>
        {
            if (DataContext is SettingsViewModel settings)
                ShowSection(settings.PendingSection);
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is SettingsViewModel settings)
                settings.SectionRequested += ShowSection;
        };
        Closed += (_, _) =>
        {
            if (DataContext is SettingsViewModel settings)
                settings.SectionRequested -= ShowSection;
        };
    }

    private void ShowSection(SettingsSection section)
    {
        Control target = section switch
        {
            SettingsSection.Editor => EditorSection,
            SettingsSection.Shortcuts => ShortcutsSection,
            _ => GeneralSection,
        };
        target.BringIntoView();
    }
}