using System.Xml.Linq;
using Quai.Core.ReleaseNotes;

namespace Quai.Core.Tests.ReleaseNotes;

public class ReleaseNotesParserTests
{
    private const string Sample = """
        # Notes de version

        Présentation, ignorée par l'application.

        ## 1.3.0 · Un titre · avec un point

        *2 janvier 2027*

        Une phrase avec du `code` et du **gras**.

        ### Nouveautés

        - **Sujet.** Explication avec `Ctrl+Maj+1` : voilà.
        - Sans sujet en gras.

        ### Corrections

        - **Seul le sujet**

        > Une remarque
        > sur deux lignes.

        ## 1.2.0 · Sans date

        Premier paragraphe.
        """;

    [Fact]
    public void Each_version_has_its_number_title_and_date()
    {
        var notes = ReleaseNotesParser.Parse(Sample);

        Assert.Equal(["1.3.0", "1.2.0"], notes.Select(n => n.Version));
        Assert.Equal("Un titre · avec un point", notes[0].Title);
        Assert.Equal("2 janvier 2027", notes[0].Date);
        Assert.Equal("Sans date", notes[1].Title);
        Assert.Equal(string.Empty, notes[1].Date);
        Assert.Equal("Premier paragraphe.", Text(Assert.IsType<NoteParagraph>(Assert.Single(notes[1].Blocks)).Runs));
    }

    [Fact]
    public void The_content_is_split_into_paragraphs_sections_items_and_remarks()
    {
        var blocks = ReleaseNotesParser.Parse(Sample)[0].Blocks;

        Assert.Collection(
            blocks,
            b => Assert.Equal(
                [new("Une phrase avec du "), new("code", IsCode: true), new(" et du "), new("gras", IsBold: true), new(".")],
                Assert.IsType<NoteParagraph>(b).Runs),
            b => Assert.Equal("Nouveautés", Assert.IsType<NoteSection>(b).Title),
            b =>
            {
                var item = Assert.IsType<NoteItem>(b);
                Assert.Equal("Sujet", item.Title);
                Assert.Equal([new("Explication avec "), new("Ctrl+Maj+1", IsCode: true), new(" : voilà.")], item.Runs);
            },
            b =>
            {
                var item = Assert.IsType<NoteItem>(b);
                Assert.Equal(string.Empty, item.Title);
                Assert.Equal("Sans sujet en gras.", Text(item.Runs));
            },
            b => Assert.Equal("Corrections", Assert.IsType<NoteSection>(b).Title),
            b =>
            {
                var item = Assert.IsType<NoteItem>(b);
                Assert.Equal("Seul le sujet", item.Title);
                Assert.Empty(item.Runs);
            },
            b => Assert.Equal("Une remarque sur deux lignes.", Text(Assert.IsType<NoteRemark>(b).Runs)));
    }

    [Theory]
    [InlineData("Nouveautés")]
    [InlineData("Améliorations")]
    [InlineData("Corrections")]
    [InlineData("Sécurité")]
    [InlineData("Autre chose")]
    public void Every_section_has_an_icon(string title) => Assert.Equal(1, new NoteSection(title).Glyph.Length);

    [Fact]
    public void Links_images_and_html_never_come_through()
    {
        var notes = ReleaseNotesParser.Parse("""
            ## 1.0.0 · Un [titre](https://example.org/piege)

            Voir [cette page](https://example.org/piege), <https://example.org/auto> ![image](https://example.org/i.png) <b>fin</b>.

            <script>alert(1)</script>

            ```
            du code en bloc
            ```
            """);

        var note = Assert.Single(notes);
        Assert.Equal("Un titre", note.Title);
        var text = string.Join("\n", note.Blocks.OfType<NoteParagraph>().Select(p => Text(p.Runs)));
        Assert.StartsWith("Voir cette page, https://example.org/auto ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("piege", text, StringComparison.Ordinal);
        Assert.DoesNotContain("i.png", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.DoesNotContain("alert", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Page d'erreur</body></html>")]
    [InlineData("# Titre\n\ntexte")]
    [InlineData("## Sans numéro\n\ntexte")]
    [InlineData("## 1.x · Pas une version\n\ntexte")]
    public void A_text_without_any_version_gives_nothing(string markdown) => Assert.Empty(ReleaseNotesParser.Parse(markdown));

    [Fact]
    public void An_unknown_heading_does_not_leak_into_the_previous_version()
    {
        var notes = ReleaseNotesParser.Parse("## 1.1.0 · A\n\nà garder\n\n## À venir\n\nà ignorer\n\n## 1.0.0\n\nfin");

        Assert.Equal(["1.1.0", "1.0.0"], notes.Select(n => n.Version));
        Assert.Equal("à garder", Text(Assert.IsType<NoteParagraph>(Assert.Single(notes[0].Blocks)).Runs));
        Assert.Equal(string.Empty, notes[1].Title);
    }

    [Fact]
    public void The_same_version_written_twice_is_kept_once()
    {
        Assert.Equal("A", Assert.Single(ReleaseNotesParser.Parse("## 1.0.0 · A\n\n## 1.0.0 · B")).Title);
    }

    [Fact]
    public void Nested_lists_are_flattened()
    {
        var blocks = ReleaseNotesParser.Parse("## 1.0.0 · A\n\n- **Un.** Texte\n  - dessous\n- deux")[0].Blocks;

        Assert.Equal(["Texte", "dessous", "deux"], blocks.OfType<NoteItem>().Select(i => Text(i.Runs)));
    }

    /// <summary>Le fichier embarqué est bien CHANGELOG.md, et tout ce qu'il contient s'affiche.</summary>
    [Fact]
    public void The_embedded_file_is_complete_and_well_formed()
    {
        var notes = EmbeddedReleaseNotes.Read();

        Assert.Equal(File.ReadLines(Path.Combine(Root(), "CHANGELOG.md")).Count(l => l.StartsWith("## ", StringComparison.Ordinal)), notes.Count);
        Assert.Equal("1.0.0", notes[^1].Version);
        Assert.All(notes, n =>
        {
            Assert.NotEmpty(n.Title);
            Assert.NotEmpty(n.Date);
            Assert.NotEmpty(n.Blocks);
        });
        Assert.All(notes.SelectMany(n => n.Blocks).OfType<NoteItem>(), i => Assert.NotEmpty(i.Title));

        string[] known = ["Nouveautés", "Améliorations", "Corrections", "Sécurité"];
        Assert.All(notes.SelectMany(n => n.Blocks).OfType<NoteSection>(), s => Assert.Contains(s.Title, known));
    }

    /// <summary>Garde-fou : monter la version sans écrire ses notes fait échouer le CI, donc la release.</summary>
    [Fact]
    public void The_prepared_version_has_its_notes()
    {
        var version = XDocument.Load(Path.Combine(Root(), "Directory.Build.props")).Descendants("Version").Single().Value;

        Assert.True(
            EmbeddedReleaseNotes.Read()[0].Version == version,
            $"CHANGELOG.md doit commencer par la version préparée dans Directory.Build.props ({version}).");
    }

    private static string Text(IEnumerable<NoteRun> runs) => string.Concat(runs.Select(r => r.Text));

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Quai.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Quai.sln introuvable.");
    }
}
