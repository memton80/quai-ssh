using System.Text;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Semver;

namespace Quai.Core.ReleaseNotes;

/// <summary>
/// Lit <c>CHANGELOG.md</c> : « ## 1.2.7 · Titre », la date en italique, puis paragraphes, rubriques (« ### Corrections »),
/// listes et remarques. Le fichier peut venir du réseau : seul le texte est repris, jamais une adresse, une image ou du
/// HTML ; ce qui n'a pas la forme attendue est ignoré, sans erreur.
/// </summary>
public static class ReleaseNotesParser
{
    private const string TitleSeparator = "·";

    public static IReadOnlyList<ReleaseNote> Parse(string markdown)
    {
        var notes = new List<ReleaseNote>();
        List<Block>? content = null;
        (string Version, string Title) current = (string.Empty, string.Empty);

        foreach (var block in Markdown.Parse(markdown ?? string.Empty))
        {
            if (block is HeadingBlock { Level: <= 2 } heading)
            {
                Complete();
                content = TryReadVersion(heading, out current) ? [] : null;
            }
            else
            {
                content?.Add(block);
            }
        }

        Complete();
        return notes;

        void Complete()
        {
            if (content is not null && !notes.Exists(n => n.Version == current.Version))
            {
                notes.Add(ReadNote(current.Version, current.Title, content));
            }
        }
    }

    private static bool TryReadVersion(HeadingBlock heading, out (string Version, string Title) result)
    {
        var parts = PlainText(ReadRuns(heading.Inline)).Split(TitleSeparator, 2, StringSplitOptions.TrimEntries);
        result = (parts[0], parts.Length > 1 ? parts[1] : string.Empty);
        return heading.Level == 2 && SemVersion.TryParse(result.Version, SemVersionStyles.Strict, out _);
    }

    private static ReleaseNote ReadNote(string version, string title, List<Block> content)
    {
        var date = string.Empty;
        if (content.Count > 0 && content[0] is ParagraphBlock { Inline: { } first }
            && first.FirstChild is EmphasisInline { DelimiterCount: 1, NextSibling: null } emphasis)
        {
            date = PlainText(ReadRuns(emphasis));
            content.RemoveAt(0);
        }

        var blocks = new List<NoteBlock>();
        foreach (var block in content)
        {
            ReadBlock(block, blocks);
        }

        return new ReleaseNote(version, title, date, blocks);
    }

    private static void ReadBlock(Block block, List<NoteBlock> blocks)
    {
        switch (block)
        {
            case HeadingBlock heading when PlainText(ReadRuns(heading.Inline)) is { Length: > 0 } title:
                blocks.Add(new NoteSection(title));
                break;

            case ParagraphBlock paragraph when ReadRuns(paragraph.Inline) is { Count: > 0 } runs:
                blocks.Add(new NoteParagraph(runs));
                break;

            case QuoteBlock quote:
                foreach (var paragraph in quote.OfType<ParagraphBlock>())
                {
                    if (ReadRuns(paragraph.Inline) is { Count: > 0 } remark)
                    {
                        blocks.Add(new NoteRemark(remark));
                    }
                }

                break;

            case ListBlock list:
                foreach (var child in list.OfType<ListItemBlock>().SelectMany(item => item))
                {
                    if (child is ParagraphBlock paragraph)
                    {
                        blocks.Add(ReadItem(paragraph));
                    }
                    else
                    {
                        ReadBlock(child, blocks);
                    }
                }

                break;
        }
    }

    /// <summary>« **Sujet.** Explication » : le sujet est affiché seul sur sa ligne, donc sans son point final.</summary>
    private static NoteItem ReadItem(ParagraphBlock paragraph)
    {
        var runs = ReadRuns(paragraph.Inline);
        if (runs.Count == 0 || !runs[0].IsBold)
        {
            return new NoteItem(string.Empty, runs);
        }

        var rest = runs.Skip(1).ToList();
        if (rest.Count > 0)
        {
            rest[0] = rest[0] with { Text = rest[0].Text.TrimStart() };
        }

        return new NoteItem(runs[0].Text.TrimEnd('.', ' '), [.. rest.Where(r => r.Text.Length > 0)]);
    }

    private static List<NoteRun> ReadRuns(ContainerInline? container)
    {
        var runs = new List<NoteRun>();
        if (container is not null)
        {
            Append(container, isBold: false, runs);
        }

        // Une image ou une balise retirée peut laisser un espace au bout.
        if (runs.Count > 0)
        {
            runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd() };
        }

        runs.RemoveAll(r => r.Text.Length == 0);
        return runs;
    }

    private static void Append(ContainerInline container, bool isBold, List<NoteRun> runs)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    Add(new NoteRun(literal.Content.ToString(), isBold));
                    break;
                case HtmlEntityInline entity:
                    Add(new NoteRun(entity.Transcoded.ToString(), isBold));
                    break;
                case CodeInline code:
                    Add(new NoteRun(code.Content, isBold, IsCode: true));
                    break;
                case AutolinkInline link:
                    Add(new NoteRun(link.Url, isBold));
                    break;
                case LineBreakInline:
                    Add(new NoteRun(" ", isBold));
                    break;
                case LinkInline { IsImage: true }:
                    break;
                case EmphasisInline emphasis:
                    Append(emphasis, isBold || emphasis.DelimiterCount >= 2, runs);
                    break;
                case ContainerInline other:
                    Append(other, isBold, runs);
                    break;
            }
        }

        void Add(NoteRun run)
        {
            // Markdig coupe le texte à chaque caractère spécial : un seul morceau par style.
            if (runs.Count > 0 && runs[^1] is var last && last.IsBold == run.IsBold && last.IsCode == run.IsCode)
            {
                runs[^1] = last with { Text = last.Text + run.Text };
            }
            else
            {
                runs.Add(run);
            }
        }
    }

    private static string PlainText(List<NoteRun> runs) =>
        runs.Aggregate(new StringBuilder(), (text, run) => text.Append(run.Text)).ToString().Trim();
}
