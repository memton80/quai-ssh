using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace Quai.Core.Storage;

/// <summary>
/// Fichier JSON gardé en mémoire et relu dès qu'il a changé sur le disque : plusieurs fenêtres de Quai se partagent les
/// mêmes fichiers, et aucune ne doit enregistrer à partir d'une copie périmée (elle effacerait ce que les autres ont fait).
/// À utiliser sous le verrou de l'appelant.
/// </summary>
internal sealed class SharedJsonFile<T>(string path, JsonTypeInfo<T> typeInfo, ILogger logger)
    where T : class, new()
{
    private T? _content;
    private FileStamp? _seen;

    /// <summary>Augmente chaque fois que le contenu change, ici ou dans une autre fenêtre (constaté à la lecture).</summary>
    public int Revision { get; private set; }

    /// <summary>
    /// Contenu à jour, vide si le fichier n'existe pas. Illisible à la première lecture, il est mis de côté ; abîmé, verrouillé
    /// ou supprimé ensuite, ce qui est en mémoire fait foi et sera réécrit au prochain enregistrement.
    /// </summary>
    public T Read()
    {
        var current = JsonFile.StampOf(path);
        if (_content is not null && (current is null || current == _seen))
        {
            return _content;
        }

        try
        {
            _content = JsonFile.Read(path, typeInfo) ?? new T();
            _seen = current;
            Revision++;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            if (_content is null)
            {
                var backup = JsonFile.Quarantine(path);
                logger.LogWarning(ex, "{File} illisible, mis de côté dans {Backup}", Path.GetFileName(path), backup);
                _content = new T();
            }
            else
            {
                logger.LogWarning("{File} abîmé pendant que Quai tourne : contenu en mémoire conservé", Path.GetFileName(path));
                _seen = current;
            }
        }
        catch (Exception ex) when (_content is not null && ex is IOException or UnauthorizedAccessException)
        {
            // Verrouillé un instant (antivirus, autre fenêtre en train d'enregistrer) : relu à la prochaine occasion.
            logger.LogInformation("{File} momentanément illisible ({Error})", Path.GetFileName(path), ex.GetType().Name);
        }

        return _content;
    }

    /// <summary>Enregistre ce contenu ; en cas d'échec, il reste en vigueur en mémoire.</summary>
    public void Write(T content)
    {
        _content = content;
        Revision++;
        _seen = JsonFile.Write(path, content, typeInfo);
    }
}
