namespace Quai.Core.ReleaseNotes;

/// <summary>Notes d'une version, telles qu'affichées sur la page « Nouveautés ».</summary>
/// <param name="Date">Date telle qu'écrite dans le fichier (« 23 décembre 2026 »), vide si elle manque.</param>
public sealed record ReleaseNote(string Version, string Title, string Date, IReadOnlyList<NoteBlock> Blocks);

/// <summary>Morceau de texte d'un seul style.</summary>
public sealed record NoteRun(string Text, bool IsBold = false, bool IsCode = false);

/// <summary>Élément affiché l'un sous l'autre dans le détail d'une version.</summary>
public abstract record NoteBlock;

public sealed record NoteParagraph(IReadOnlyList<NoteRun> Runs) : NoteBlock;

/// <summary>Rubrique (« Nouveautés », « Corrections »…).</summary>
public sealed record NoteSection(string Title) : NoteBlock
{
    /// <summary>Icône Segoe Fluent de la rubrique.</summary>
    public string Glyph => Title switch
    {
        "Nouveautés" => "\uE734",     // étoile
        "Améliorations" => "\uE74A",  // flèche vers le haut
        "Corrections" => "\uE90F",    // clé
        "Sécurité" => "\uEA18",       // bouclier
        _ => "\uE8FD",                // liste
    };
}

/// <summary>Un changement : sujet en gras (vide s'il n'y en a pas), puis explication.</summary>
public sealed record NoteItem(string Title, IReadOnlyList<NoteRun> Runs) : NoteBlock;

/// <summary>Remarque mise à part (citation Markdown).</summary>
public sealed record NoteRemark(IReadOnlyList<NoteRun> Runs) : NoteBlock;
