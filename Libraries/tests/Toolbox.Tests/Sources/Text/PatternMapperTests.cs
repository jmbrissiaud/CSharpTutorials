using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Mis.Text.Tests;

[TestFixture]
public class PatternMapperTests
{
    [Test]
    public void Constructor_NullSyncMapper_ThrowsArgumentNullException()
    {
        var regex = new Regex(@"\{(\w+)\}");
        Func<string, string?>? nullMapper = null;

        Assert.Throws<ArgumentNullException>(() => new PatternMapper(regex, nullMapper!));
    }

    [Test]
    public void Constructor_NullAsyncMapper_ThrowsArgumentNullException()
    {
        var regex = new Regex(@"\{(\w+)\}");
        Func<string, CancellationToken, Task<string?>>? nullMapper = null;

        Assert.Throws<ArgumentNullException>(() => new PatternMapper(regex, nullMapper!));
    }

    [TestCase(@"abc")]               // 0 groupe de capture
    [TestCase(@"(a)(b)")]            // 2 groupes de capture
    [TestCase(@"(?<g1>a)(?<g2>b)")]  // 2 groupes nommés
    public void Constructor_InvalidPattern_ThrowsArgumentException(string patternString)
    {
        // Arrange
        var regex = new Regex(patternString);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => new PatternMapper(regex, s => s));
    }

    [Test]
    public void Constructor_ValidPattern_Succeeds()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}"); // 1 seul groupe valide

        // Act
        var mapper = new PatternMapper(regex, s => s);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(mapper, Is.Not.Null);
            Assert.That(mapper.IsAsync, Is.False);
        });
    }

    [TestCase(null, null)]
    [TestCase("", "")]
    public void Map_NullOrEmptyInput_ReturnsInputAsIs(string? input, string? expected)
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, s => s);

        // Act
        var result = mapper.Map(input!);

        // Assert
        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void Map_SyncMapper_ReplacesValuesCorrectly()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, variableName => variableName switch
        {
            "nom" => "Alice",
            "ville" => "Paris",
            _ => null // Doit conserver la balise d'origine si non trouvée
        });

        string input = "Bonjour {nom}, bienvenue à {ville} dans le {departement}.";

        // Act
        string result = mapper.Map(input);

        // Assert
        Assert.That(result, Is.EqualTo("Bonjour Alice, bienvenue à Paris dans le {departement}."));
    }

    [TestCase(null, null)]
    [TestCase("", "")]
    public async Task MapAsync_NullOrEmptyInput_ReturnsInputAsIs(string? input, string? expected)
    {
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (s, ct) => await Task.FromResult(s));

        var result = await mapper.MapAsync(input!);

        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public async Task MapAsync_NoMatchesFound_ReturnsInputAsIs()
    {
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (s, ct) => await Task.FromResult(s.ToUpper()));

        string input = "Texte sans balises";
        string result = await mapper.MapAsync(input);

        Assert.That(result, Is.EqualTo(input));
    }

    [Test]
    public async Task MapAsync_AsyncMapper_ReplacesValuesCorrectly()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (variableName, ct) =>
        {
            // Simulation d'un appel asynchrone (ex: BDD, API)
            await Task.Delay(10, ct);
            return variableName.ToUpper();
        });

        string input = "Hello {world} and {universe}";

        // Act
        string result = await mapper.MapAsync(input);

        // Assert
        Assert.That(result, Is.EqualTo("Hello WORLD and UNIVERSE"));
    }

    [Test]
    public async Task MapAsync_WithSyncMapper_DelegatesSuccessfully()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, variableName => $"val_{variableName}");

        string input = "Test {key}";

        // Act
        string result = await mapper.MapAsync(input);

        // Assert
        Assert.That(result, Is.EqualTo("Test val_key"));
    }

    [Test]
    public async Task MapAsync_CancellationRequested_ThrowsOperationCanceledException()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (variableName, ct) =>
        {
            await Task.Delay(100, ct);
            return variableName;
        });

        using var cts = new CancellationTokenSource();
        cts.Cancel(); // Annulation immédiate

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await mapper.MapAsync("Hello {world}", cts.Token);
        });
    }

    [Test]
    public async Task MapAsync_AsyncMapperReturnsNull_KeepsOriginalMatch()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (variableName, ct) =>
        {
            await Task.Delay(1, ct);
            return variableName == "connu" ? "ValeurRésolue" : null;
        });

        string input = "Test {connu} et {inconnu}";

        // Act
        string result = await mapper.MapAsync(input);

        // Assert
        Assert.That(result, Is.EqualTo("Test ValeurRésolue et {inconnu}"));
    }

    [Test]
    public void Map_CallingSyncOnAsyncMapperReturningNull_KeepsOriginalMatch()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (variableName, ct) =>
        {
            await Task.Delay(1, ct);
            return variableName == "connu" ? "ValeurRésolue" : null;
        });

        string input = "Test {connu} et {inconnu}";

        // Act
        string result = mapper.Map(input);

        // Assert
        Assert.That(result, Is.EqualTo("Test ValeurRésolue et {inconnu}"));
    }

    [Test]
    public void Map_CallingSyncOnAsyncMapper_ExecutesSuccessfully()
    {
        // Arrange
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, async (variableName, ct) =>
        {
            await Task.Delay(1, ct);
            return $"async_{variableName}";
        });

        // Act
        string result = mapper.Map("Config {setting}");

        // Assert
        Assert.That(result, Is.EqualTo("Config async_setting"));
    }

    [Test]
    public void Map_NoMatchesAndCancellationRequested_ThrowsOperationCanceledException()
    {
        var regex = new Regex(@"\{(\w+)\}");
        var mapper = new PatternMapper(regex, variableName => variableName);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            mapper.Map("No placeholders", cts.Token));
    }
}
