using System;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Mis.CommonHosting.Configuration;
using Mis.Text;
using NUnit.Framework;

namespace Mis.CommonHosting.Tests;

[TestFixture]
public sealed class ConfigurationExtensionsTests
{
    [Test]
    public async Task MapAsync_ResolvesChainedMappings()
    {
        var mapper = new PatternMapper(
            new Regex(@"\[([^\]]+)\]"),
            variable => variable switch
            {
                "first" => "[second]",
                "second" => "resolved",
                _ => null
            });

        string result = await ConfigurationExtensions.MapAsync("value=[first]", [mapper]);

        Assert.That(result, Is.EqualTo("value=resolved"));
    }

    [Test]
    public async Task MapAsync_LeavesUnmappedPlaceholdersUnchanged()
    {
        var mapper = new PatternMapper(
            new Regex(@"\[([^\]]+)\]"),
            _ => null);

        string result = await ConfigurationExtensions.MapAsync("value=[missing]", [mapper]);

        Assert.That(result, Is.EqualTo("value=[missing]"));
    }

    [Test]
    public void MapAsync_ThrowsWhenMappingsCycle()
    {
        var mapper = new PatternMapper(
            new Regex(@"\[([^\]]+)\]"),
            variable => variable == "first" ? "[second]" : "[first]");

        Assert.That(
            async () => await ConfigurationExtensions.MapAsync("value=[first]", [mapper], maxIterations: 3),
            Throws.TypeOf<InvalidOperationException>());
    }
}
