namespace Quai.Core.Sftp;

/// <summary>
/// Un fichier porte déjà ce nom dans la destination, et l'utilisateur n'a pas accepté de le remplacer : il est arrivé après
/// la vérification faite au lancement du transfert. Il n'a pas été touché.
/// </summary>
public sealed class DestinationExistsException(string name) : IOException($"« {name} » existe déjà dans la destination.")
{
    public string Name { get; } = name;
}
