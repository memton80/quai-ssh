namespace Quai.Core.Models;

public enum AppTheme
{
    /// <summary>Suit le thème de Windows.</summary>
    System,
    Light,
    Dark,
}

/// <summary>Réglages de l'application (fichier <c>settings.json</c>).</summary>
public sealed class AppSettings
{
    public const string DefaultTerminalFontFamily = "Cascadia Mono";

    /// <summary>Taille en points, comme dans Windows Terminal (même valeur par défaut).</summary>
    public const int DefaultTerminalFontSize = 12;
    public const int MinTerminalFontSize = 8;
    public const int MaxTerminalFontSize = 32;

    /// <summary>Intervalle des messages de maintien de connexion SSH (keepalive), en secondes ; 0 = désactivé.</summary>
    public const int DefaultKeepAliveSeconds = 30;
    public const int MinKeepAliveSeconds = 5;
    public const int MaxKeepAliveSeconds = 600;

    public AppTheme Theme { get; set; } = AppTheme.System;

    public string TerminalFontFamily { get; set; } = DefaultTerminalFontFamily;

    public int TerminalFontSize { get; set; } = DefaultTerminalFontSize;

    /// <summary>
    /// Fond du terminal à la couleur de surface de Windows 11 (celle de l'onglet actif) plutôt que le fond
    /// classique de Windows Terminal. Opaque : le moteur ne sait pas dessiner un fond transparent.
    /// </summary>
    public bool TerminalFluentBackground { get; set; } = true;

    /// <summary>
    /// Message envoyé au serveur à cet intervalle (secondes) quand la session est inactive : la connexion n'est pas
    /// coupée par un pare-feu ou un routeur, et une coupure est détectée. 0 = jamais.
    /// </summary>
    public int KeepAliveSeconds { get; set; } = DefaultKeepAliveSeconds;

    /// <summary>Connexion SSH perdue (réseau, mise en veille) : nouvelles tentatives automatiques, espacées.</summary>
    public bool AutoReconnect { get; set; } = true;

    /// <summary>
    /// Shell ouvert par le bouton « Terminal local » (identifiant de <see cref="Local.LocalShellCatalog"/> : « pwsh »,
    /// « cmd », « wsl:Ubuntu »…). Vide, ou shell désinstallé : le premier shell détecté (PowerShell en priorité).
    /// </summary>
    public string LocalShell { get; set; } = string.Empty;

    /// <summary>Au démarrage, demander à GitHub si une version plus récente est publiée.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Dernière version dont la page « Nouveautés » a été vue (« 1.2.7 ») : une version plus récente y met un point.
    /// Vide tant que Quai n'a pas encore démarré avec cette page.
    /// </summary>
    public string LastSeenNotes { get; set; } = string.Empty;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    /// <summary>Ramène les valeurs dans leurs bornes (fichier modifié à la main, ancienne version…).</summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(Theme))
        {
            Theme = AppTheme.System;
        }

        TerminalFontFamily = string.IsNullOrWhiteSpace(TerminalFontFamily)
            ? DefaultTerminalFontFamily
            : TerminalFontFamily.Trim();
        LocalShell = LocalShell?.Trim() ?? string.Empty;
        LastSeenNotes = LastSeenNotes?.Trim() ?? string.Empty;
        TerminalFontSize = Math.Clamp(TerminalFontSize, MinTerminalFontSize, MaxTerminalFontSize);
        KeepAliveSeconds = KeepAliveSeconds <= 0 ? 0 : Math.Clamp(KeepAliveSeconds, MinKeepAliveSeconds, MaxKeepAliveSeconds);
    }

    /// <summary>Intervalle à donner à SSH.NET (<see cref="Timeout.InfiniteTimeSpan"/> = désactivé).</summary>
    public TimeSpan KeepAliveInterval => KeepAliveSeconds <= 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(KeepAliveSeconds);
}
