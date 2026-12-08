using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WaffleMeter.App.Core;

namespace WaffleMeter.App.Wpf;

/// <summary>
/// One-time post-update patch-note popup. Renders a single version's RELEASE_NOTES section (<c>## [태그] 제목</c>
/// sub-headings + <c>"- "</c> bullets, from <see cref="App.Core.PatchNotesProvider"/>) into a scrollable, skinned
/// list (<see cref="PatchNotesRenderer"/>). Purely informational: closing dismisses it, and the caller has already recorded the version so it never
/// re-pops. Never throws into startup (the App guards the show call).
/// </summary>
public partial class PatchNotesWindow : Window
{
    public PatchNotesWindow(string version, string notesMarkdown, bool isLight = false)
    {
        InitializeComponent();
        TitleText.Text = $"v{version} 업데이트됨";
        new PatchNotesRenderer(NotesPanel, isLight).Render(notesMarkdown);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
