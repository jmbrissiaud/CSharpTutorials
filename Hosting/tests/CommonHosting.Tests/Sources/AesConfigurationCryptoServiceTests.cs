using System;
using Microsoft.Extensions.Options;
using Mis.CommonHosting.Security.Crypt;
using NUnit.Framework;

namespace Mis.CommonHosting.Tests;

[TestFixture]
public sealed class AesConfigurationCryptoServiceTests
{
    [Test]
    public void EncryptAndDecrypt_RoundTripsPlainText()
    {
        var service = CreateService(new byte[32]);

        string encrypted = service.Encrypt("sample secret");

        Assert.That(encrypted, Is.Not.EqualTo("sample secret"));
        Assert.That(service.Decrypt(encrypted), Is.EqualTo("sample secret"));
    }

    [Test]
    public void EncryptAndDecrypt_EmptyTextRemainsEmpty()
    {
        var service = CreateService(new byte[32]);

        Assert.That(service.Encrypt(string.Empty), Is.Empty);
        Assert.That(service.Decrypt(string.Empty), Is.Empty);
    }

    [Test]
    public void Constructor_RejectsInvalidKeyLength()
    {
        Assert.That(
            () => CreateService(new byte[15]),
            Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public void Decrypt_RejectsCipherTextShorterThanInitializationVector()
    {
        var service = CreateService(new byte[32]);
        string shortCipherText = Convert.ToBase64String(new byte[15]);

        Assert.That(
            () => service.Decrypt(shortCipherText),
            Throws.TypeOf<FormatException>());
    }

    private static AesConfigurationCryptoService CreateService(byte[] key)
        => new(Options.Create(new AesEncryptionOptions
        {
            Key = Convert.ToBase64String(key)
        }));
}
