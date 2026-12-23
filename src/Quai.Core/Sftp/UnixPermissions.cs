using System.Globalization;

namespace Quai.Core.Sftp;

/// <summary>
/// Droits POSIX : lecture / écriture / exécution pour propriétaire, groupe et autres, plus les bits spéciaux
/// (setuid, setgid, sticky), affichés et conservés mais jamais modifiés par Quai.
/// </summary>
public static class UnixPermissions
{
    public const int SetUserId = 0x800;
    public const int SetGroupId = 0x400;
    public const int Sticky = 0x200;
    public const int OwnerRead = 0x100;
    public const int OwnerWrite = 0x080;
    public const int OwnerExecute = 0x040;
    public const int GroupRead = 0x020;
    public const int GroupWrite = 0x010;
    public const int GroupExecute = 0x008;
    public const int OthersRead = 0x004;
    public const int OthersWrite = 0x002;
    public const int OthersExecute = 0x001;

    /// <summary>Les neuf bits rwx, les seuls que l'éditeur de droits modifie.</summary>
    public const int Mask = 0x1FF;

    /// <summary>Les trois bits spéciaux.</summary>
    public const int SpecialMask = SetUserId | SetGroupId | Sticky;

    /// <summary>
    /// « rwxr-xr-x », précédé de « d » (dossier), « l » (lien) ou « - ». Bits spéciaux à la place du x, comme
    /// <c>ls -l</c> : « s » (setuid, setgid) ou « t » (sticky), en majuscule si le droit d'exécution manque.
    /// </summary>
    public static string ToSymbolic(int mode, bool isDirectory = false, bool isLink = false)
    {
        Span<char> text = stackalloc char[10];
        text[0] = isLink ? 'l' : isDirectory ? 'd' : '-';
        const string Letters = "rwxrwxrwx";
        for (var i = 0; i < 9; i++)
        {
            text[i + 1] = (mode & (OwnerRead >> i)) != 0 ? Letters[i] : '-';
        }

        MarkSpecial(text, 3, (mode & SetUserId) != 0, 's');
        MarkSpecial(text, 6, (mode & SetGroupId) != 0, 's');
        MarkSpecial(text, 9, (mode & Sticky) != 0, 't');
        return new string(text);
    }

    /// <summary>Notation octale de rwx sur trois chiffres : « 755 » (sans les bits spéciaux).</summary>
    public static string ToOctal(int mode) =>
        Convert.ToString(mode & Mask, 8).PadLeft(3, '0');

    public static bool TryParseOctal(string? text, out int mode)
    {
        mode = 0;
        var value = text?.Trim() ?? string.Empty;
        if (value.Length is < 3 or > 4 || value.Any(c => c is < '0' or > '7'))
        {
            return false;
        }

        // Quatre chiffres : le premier (bits spéciaux) doit être 0, on ne les gère pas.
        if (value.Length == 4)
        {
            if (value[0] != '0')
            {
                return false;
            }

            value = value[1..];
        }

        mode = Convert.ToInt32(value, 8);
        return true;
    }

    /// <summary>
    /// Valeur attendue par SSH.NET : les chiffres octaux lus comme un nombre décimal (0o755 → 755, 0o2755 → 2755).
    /// Bits spéciaux compris : SSH.NET prend un premier chiffre absent pour un zéro et les effacerait.
    /// </summary>
    public static short ToSshNetMode(int mode) =>
        short.Parse(Convert.ToString(mode & (Mask | SpecialMask), 8), CultureInfo.InvariantCulture);

    private static void MarkSpecial(Span<char> text, int position, bool isSet, char letter)
    {
        if (isSet)
        {
            text[position] = text[position] == 'x' ? letter : char.ToUpperInvariant(letter);
        }
    }
}
