namespace Mis.CommonHosting.Security.Crypt;

public class AesEncryptionOptions
{
    public const string SectionName = "Encryption:Aes";
    
    /// <summary>
    /// Base64-encoded AES secret key (e.g. 256 bits / 32 bytes).
    /// </summary>
    public string Key { get; set; } = string.Empty;
}
