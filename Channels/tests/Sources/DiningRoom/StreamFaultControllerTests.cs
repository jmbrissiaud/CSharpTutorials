using NUnit.Framework;

namespace Mis.Channels.DiningRoom.Tests;

[TestFixture]
public sealed class StreamFaultControllerTests
{
    [Test]
    public void StreamFaultController_DisconnectRotatesTokenAndPreservesReason()
    {
        var controller = new StreamFaultController();
        var initialToken = controller.DisconnectToken;

        controller.Disconnect("Simulated HTTP/2 reset");

        Assert.That(initialToken.IsCancellationRequested, Is.True);
        Assert.That(controller.DisconnectToken.IsCancellationRequested, Is.False);
        Assert.That(controller.LastReason, Is.EqualTo("Simulated HTTP/2 reset"));
    }
}
