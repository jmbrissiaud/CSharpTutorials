namespace Mis.CommonHosting.Security.Vault;

public class FileVaultSecretResolverOptions
{
    public const string SectionName = "Vault";
    
    public string BackupFilePath { get; set; } = string.Empty;
}
