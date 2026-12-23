using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quai.Core.Models;

namespace Quai.Core.Storage;

/// <summary>Carnet de connexions persistant dans <c>connections.json</c>.</summary>
public sealed class JsonConnectionRepository : IConnectionRepository
{
    private readonly SharedJsonFile<ConnectionDocument> _file;
    private readonly Lock _gate = new();

    public JsonConnectionRepository(AppPaths paths, ILogger<JsonConnectionRepository>? logger = null)
        : this(paths.ConnectionsFile, logger)
    {
    }

    public JsonConnectionRepository(string path, ILogger<JsonConnectionRepository>? logger = null)
    {
        _file = new SharedJsonFile<ConnectionDocument>(path, QuaiJsonContext.Default.ConnectionDocument, logger ?? NullLogger<JsonConnectionRepository>.Instance);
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

    public IReadOnlyList<ConnectionProfile> GetAll()
    {
        lock (_gate)
        {
            return [.. Load()
                .OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(p => p.Host, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Clone())];
        }
    }

    public ConnectionProfile? Find(Guid id)
    {
        lock (_gate)
        {
            return Load().FirstOrDefault(p => p.Id == id)?.Clone();
        }
    }

    public void Save(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var copy = profile.Clone();
        copy.Normalize();

        lock (_gate)
        {
            var items = Load();
            var index = items.FindIndex(p => p.Id == copy.Id);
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
            if (items.RemoveAll(p => p.Id == id) == 0)
            {
                return false;
            }

            Persist(items);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Contenu à jour, y compris ce qu'une autre fenêtre de Quai vient d'enregistrer.</summary>
    private List<ConnectionProfile> Load()
    {
        var items = _file.Read().Connections ?? [];
        items.RemoveAll(p => p is null);
        return items;
    }

    private void Persist(List<ConnectionProfile> items) => _file.Write(new ConnectionDocument { Connections = items });
}
