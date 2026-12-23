using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Quai.Core.Storage;

/// <summary>Date et taille d'un fichier : différentes, il a été réécrit.</summary>
internal readonly record struct FileStamp(DateTime LastWriteTimeUtc, long Length);

/// <summary>Lecture / écriture JSON avec remplacement atomique du fichier (format : <see cref="QuaiJsonContext"/>).</summary>
internal static class JsonFile
{
    /// <summary>Date et taille du fichier, ou <c>null</c> s'il n'existe pas.</summary>
    public static FileStamp? StampOf(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new FileStamp(file.LastWriteTimeUtc, file.Length) : null;
    }

    public static T? Read<T>(string path, JsonTypeInfo<T> typeInfo)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, typeInfo);
    }

    /// <returns>Date et taille du fichier écrit.</returns>
    public static FileStamp? Write<T>(string path, T value, JsonTypeInfo<T> typeInfo)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Écriture dans un fichier temporaire puis remplacement : pas de fichier à moitié écrit en cas de coupure.
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, value, typeInfo);
        }

        // Relevé avant le renommage, qui ne le change pas : ce qu'une autre fenêtre écrirait juste après ne passera pas pour nôtre.
        var stamp = StampOf(temp);
        File.Move(temp, path, overwrite: true);
        return stamp;
    }

    /// <summary>Met de côté un fichier illisible pour ne pas l'écraser.</summary>
    public static string? Quarantine(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var target = $"{path}.corrompu-{DateTime.Now:yyyyMMdd-HHmmss}";
        File.Move(path, target, overwrite: true);
        return target;
    }
}
