using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quai.Core.Models;

namespace Quai.Core.Storage;

/// <summary>Snippets enregistrés.</summary>
public interface ISnippetRepository
{
    /// <summary>Déclenché après chaque ajout, modification ou suppression.</summary>
    event EventHandler? Changed;

    /// <summary>Change à chaque modification, y compris enregistrée par une autre fenêtre de Quai.</summary>
    int Revision { get; }

    /// <summary>Copie de tous les snippets, triés par nom.</summary>
    IReadOnlyList<Snippet> GetAll();

    /// <summary>Ajoute le snippet, ou remplace celui qui porte le même identifiant.</summary>
    void Save(Snippet snippet);

    bool Delete(Guid id);
}

/// <summary>Snippets persistés dans <c>snippets.json</c> (même format et mêmes garde-fous que le carnet).</summary>
public sealed class JsonSnippetRepository : ISnippetRepository
{
    private readonly SharedJsonFile<SnippetDocument> _file;
    private readonly Lock _gate = new();

    public JsonSnippetRepository(AppPaths paths, ILogger<JsonSnippetRepository>? logger = null)
        : this(paths.SnippetsFile, logger)
    {
    }

    public JsonSnippetRepository(string path, ILogger<JsonSnippetRepository>? logger = null)
    {
        _file = new SharedJsonFile<SnippetDocument>(path, QuaiJsonContext.Default.SnippetDocument, logger ?? NullLogger<JsonSnippetRepository>.Instance);
    }

    public event EventHandler? Changed;

    public int Revision
    {
        get
        {
            lock (_gate)
            {
                _file.Read();
                return _file.Revision;
            }
        }
    }

    public IReadOnlyList<Snippet> GetAll()
    {
        lock (_gate)
        {
            return [.. Load()
                .OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(s => s.Clone())];
        }
    }

    public void Save(Snippet snippet)
    {
        ArgumentNullException.ThrowIfNull(snippet);

        var copy = snippet.Clone();
        copy.Normalize();

        lock (_gate)
        {
            var items = Load();
            var index = items.FindIndex(s => s.Id == copy.Id);
            if (index >= 0)
            {
                items[index] = copy;
            }
            else
            {
                items.Add(copy);
            }

            Persist(items);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Delete(Guid id)
    {
        lock (_gate)
        {
            var items = Load();
            if (items.RemoveAll(s => s.Id == id) == 0)
            {
                return false;
            }

            Persist(items);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Contenu à jour, y compris ce qu'une autre fenêtre de Quai vient d'enregistrer.</summary>
    private List<Snippet> Load()
    {
        var items = _file.Read().Snippets ?? [];
        items.RemoveAll(s => s is null);
        return items;
    }

    private void Persist(List<Snippet> items) => _file.Write(new SnippetDocument { Snippets = items });
}
