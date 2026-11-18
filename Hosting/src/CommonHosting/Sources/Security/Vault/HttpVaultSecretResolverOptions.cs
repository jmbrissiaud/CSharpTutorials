namespace Mis.CommonHosting.Security.Vault;

public class HttpVaultSecretResolverOptions
{
    public const string SectionName = "Vault";
    
    public string Url { get; set; } = string.Empty;
    public string? Token { get; set; }
}
