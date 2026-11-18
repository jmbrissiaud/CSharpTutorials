using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Mis.CommonHosting.Security.Crypt;

public class AesConfigurationCryptoService : IConfigurationCryptoService
{
    private readonly byte[] key;

    public AesConfigurationCryptoService(IOptions<AesEncryptionOptions> options)
    {
        var base64Key = options.Value.Key;
        
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new InvalidOperationException("The AES encryption/decryption key is missing from the configuration.");
        }

        key = Convert.FromBase64String(base64Key);
        
        if (key.Length != 32 && key.Length != 16 && key.Length != 24)
        {
            throw new ArgumentException("The AES key length must be 128, 192, or 256 bits.");
        }
    }

    public string Encrypt(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
            return plainText;

        using var aes = Aes.Create();
        aes.Key = key;
        aes.GenerateIV(); // Generates a unique random initialization vector for each encryption

        using var encryptor = aes.CreateEncryptor(aes.Key, aes.IV);
        using var ms = new MemoryStream();
        
        // Prefix the stream with the IV (16 bytes)
        ms.Write(aes.IV, 0, aes.IV.Length);

        using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
        using (var sw = new StreamWriter(cs, Encoding.UTF8))
        {
            sw.Write(plainText);
        }

        // Encode everything (IV + cipher bytes) as Base64
        return Convert.ToBase64String(ms.ToArray());
    }

    public string Decrypt(string cipherText)
    {
        if (string.IsNullOrEmpty(cipherText))
            return cipherText;

        byte[] fullCipherBytes = Convert.FromBase64String(cipherText);

        if (fullCipherBytes.Length < 16)
        {
            throw new FormatException("The encrypted text is invalid or too short.");
        }

        using var aes = Aes.Create();
        aes.Key = key;

        // Extract the IV from the first 16 bytes
        byte[] iv = new byte[16];
        byte[] cipherBytes = new byte[fullCipherBytes.Length - 16];

        Buffer.BlockCopy(fullCipherBytes, 0, iv, 0, 16);
        Buffer.BlockCopy(fullCipherBytes, 16, cipherBytes, 0, cipherBytes.Length);

        aes.IV = iv;

        using var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
        using var ms = new MemoryStream(cipherBytes);
        using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
        using var sr = new StreamReader(cs, Encoding.UTF8);

        return sr.ReadToEnd();
    }
}