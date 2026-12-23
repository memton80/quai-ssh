using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Quai.Core.Storage;

/// <summary>Lecture / écriture JSON avec remplacement atomique du fichier (format : <see cref="QuaiJsonContext"/>).</summary>
internal static class JsonFile
{
    /// <summary>Contenu du fichier, ou <c>null</c> s'il n'existe pas. Le lire n'empêche personne de le remplacer au même moment.</summary>
    public static byte[]? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[stream.Length];
        stream.ReadExactly(content);
        return content;
    }

    /// <returns>Contenu écrit.</returns>
    public static byte[] Write<T>(string path, T value, JsonTypeInfo<T> typeInfo)
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Écriture dans un fichier temporaire puis remplacement : pas de fichier à moitié écrit en cas de coupure.
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, content);
        File.Move(temp, path, overwrite: true);
        return content;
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
