using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Quai.Core.ReleaseNotes;
using Quai.Core.Updates;
using Quai.Core.ViewModels;

namespace Quai.App.Views;

/// <summary>« Nouveautés » : notes de chaque version, lues dans <c>CHANGELOG.md</c> et affichées en contrôles natifs.</summary>
public sealed partial class NewsPage : UserControl
{
    // Retrait des changements : ils s'alignent sous le titre de la rubrique, après son icône.
    private static readonly Thickness ItemMargin = new(28, 0, 0, 4);

    public NewsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<NewsViewModel>();
        ViewModel.Load();
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NewsViewModel.SelectedVersion))
            {
                ShowSelectedVersion();
            }
        };
        ShowSelectedVersion();
    }

    public NewsViewModel ViewModel { get; }

    /// <summary>Titre et nombre d'éléments affichés (test de fumée).</summary>
    internal (string Heading, int Blocks) ShownForTest => (VersionHeading.Text, BlockList.Children.Count);

    private void ShowSelectedVersion()
    {
        // Plus de sélection (Ctrl+clic sur la ligne) : le dernier détail reste affiché.
        if (ViewModel.SelectedVersion is not { } version)
        {
            return;
        }

        VersionHeading.Text = version.Heading;
        VersionDate.Text = version.Date;
        VersionDate.Visibility = UiHelpers.VisibleIf(version.Date.Length > 0);
        BlockList.Children.Clear();
        foreach (var block in version.Blocks)
        {
            BlockList.Children.Add(CreateBlock(block));
        }

        VersionList.ScrollIntoView(version);
        DetailScroller.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void OnViewOnGitHubClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedVersion is { } version)
        {
            App.Current.Services.GetRequiredService<IUpdateInstaller>().OpenReleasePage(version.GitHubPage);
        }
    }

    private FrameworkElement CreateBlock(NoteBlock block) => block switch
    {
        NoteSection section => CreateSection(section),
        NoteItem item => CreateItem(item),
        NoteRemark remark => CreateRemark(remark),
        NoteParagraph paragraph => CreateText(paragraph.Runs),
        _ => throw new ArgumentOutOfRangeException(nameof(block), block, "Élément de notes inconnu."),
    };

    private StackPanel CreateSection(NoteSection section)
    {
        var title = new TextBlock { Text = section.Title, Style = FindStyle("NoteSubjectStyle") };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level3);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { new FontIcon { Glyph = section.Glyph, Style = FindStyle("NoteGlyphStyle") }, title },
        };
    }

    private StackPanel CreateItem(NoteItem item)
    {
        var panel = new StackPanel { Margin = ItemMargin };
        if (item.Title.Length > 0)
        {
            panel.Children.Add(new TextBlock { Text = item.Title, Style = FindStyle("NoteSubjectStyle") });
        }

        if (item.Runs.Count > 0)
        {
            panel.Children.Add(CreateText(item.Runs));
        }

        return panel;
    }

    private Border CreateRemark(NoteRemark remark)
    {
        var text = CreateText(remark.Runs);
        Grid.SetColumn(text, 1);
        return new Border
        {
            Style = FindStyle("NoteRemarkStyle"),
            Child = new Grid
            {
                ColumnSpacing = 12,
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
                Children =
                {
                    new FontIcon { Glyph = "\uE946", Style = FindStyle("NoteGlyphStyle"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) },
                    text,
                },
            },
        };
    }

    private TextBlock CreateText(IReadOnlyList<NoteRun> runs)
    {
        var text = new TextBlock { Style = FindStyle("NoteTextStyle") };
        foreach (var run in runs)
        {
            var inline = new Run { Text = run.Text };
            if (run.IsBold)
            {
                inline.FontWeight = FontWeights.SemiBold;
            }

            if (run.IsCode)
            {
                inline.FontFamily = (FontFamily)Application.Current.Resources["CodeFontFamily"];
            }

            text.Inlines.Add(inline);
        }

        return text;
    }

    private Style FindStyle(string key) => (Style)Resources[key];
}
