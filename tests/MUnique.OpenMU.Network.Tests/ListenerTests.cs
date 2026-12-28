// <copyright file="ListenerTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Network.Tests;

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests for the <see cref="Listener"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ListenerTests
{
    private string? _originalListenIp;

    /// <summary>
    /// Captures the environment variable which is changed by the tests.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._originalListenIp = Environment.GetEnvironmentVariable(Listener.ListenIpVariableName);
    }

    /// <summary>
    /// Restores the environment variable.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(Listener.ListenIpVariableName, this._originalListenIp);
    }

    /// <summary>
    /// Tests that the listener is bound to the configured address, and to all addresses without a configuration.
    /// </summary>
    /// <param name="configuredAddress">The configured address.</param>
    /// <param name="expectedAddress">The expected address.</param>
    [TestCase(null, "0.0.0.0")]
    [TestCase("", "0.0.0.0")]
    [TestCase("127.0.0.1", "127.0.0.1")]
    public void ListensOnConfiguredAddress(string? configuredAddress, string expectedAddress)
    {
        Environment.SetEnvironmentVariable(Listener.ListenIpVariableName, configuredAddress);
        var port = GetFreePort();
        var listener = new Listener(port, null, null, NullLoggerFactory.Instance);
        listener.Start();
        try
        {
            var addresses = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Where(endPoint => endPoint.Port == port)
                .Select(endPoint => endPoint.Address.ToString());
            Assert.That(addresses, Is.EqualTo(new[] { expectedAddress }));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Tests that the listener doesn't start with an invalid address, instead of accepting connections on all addresses.
    /// </summary>
    [Test]
    public void InvalidAddressDoesNotOpenPort()
    {
        Environment.SetEnvironmentVariable(Listener.ListenIpVariableName, "only me");
        var listener = new Listener(GetFreePort(), null, null, NullLoggerFactory.Instance);

        Assert.That(() => listener.Start(), Throws.InvalidOperationException.With.Message.Contains("only me"));
        Assert.That(listener.IsBound, Is.False);
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
