namespace WinRelay.Helpers;

/// <summary>
/// Centralized resource key constants for code-behind string lookups via <see cref="ResourceStrings"/>.
/// Every key here must exist in both <c>Strings/en-US/Resources.resw</c> and <c>Strings/pt-BR/Resources.resw</c>.
/// </summary>
public static class ResourceKeys
{
    /// <summary>Application display name.</summary>
    public const string AppDisplayName = "AppDisplayName";

    /// <summary>Application short description.</summary>
    public const string AppDescription = "AppDescription";
}
