namespace Quai.Core.ReleaseNotes;

/// <summary>Où lire les notes d'une version publiée, pas encore installée.</summary>
public interface IReleaseNotesSource
{
    /// <summary>Contenu de <c>CHANGELOG.md</c> à l'étiquette <paramref name="tag"/> (« v1.2.0 »), ou <c>null</c> s'il n'y existe pas.</summary>
    Task<string?> GetAsync(string tag, CancellationToken cancellationToken = default);
}
