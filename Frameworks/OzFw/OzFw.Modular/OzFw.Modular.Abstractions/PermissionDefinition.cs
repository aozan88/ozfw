namespace OzFw.Modular;

/// <summary>Bir modülün tanımladığı yetki. Kod: "modul.kaynak.islem".</summary>
public sealed record PermissionDefinition(string Code, string Module, string DisplayName);

public static class Permissions
{
    /// <summary>Tüm izinleri kapsayan joker (yönetici rolü).</summary>
    public const string All = "*";
}
