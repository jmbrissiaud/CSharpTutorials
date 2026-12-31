namespace Mis.CommonHosting.Security.Crypt;

public interface IConfigurationCryptoService
{
    string Encrypt(string plainText);
    string Decrypt(string cipherText);
}
