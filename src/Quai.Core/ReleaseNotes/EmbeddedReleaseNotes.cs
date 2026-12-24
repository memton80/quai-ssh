namespace Quai.Core.ReleaseNotes;

/// <summary>Notes livrées avec l'application : <c>CHANGELOG.md</c>, embarqué dans la bibliothèque à la compilation.</summary>
public static class EmbeddedReleaseNotes
{
    private const string ResourceName = "CHANGELOG.md";

    public static IReadOnlyList<ReleaseNote> Read()
    {
        using var stream = typeof(EmbeddedReleaseNotes).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"{ResourceName} n'est pas embarqué.");
        using var reader = new StreamReader(stream);
        return ReleaseNotesParser.Parse(reader.ReadToEnd());
    }
}
