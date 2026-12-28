// <copyright file="McpTeammateBrain.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.TeammateBrain;

using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using MUnique.OpenMU.GameLogic.Bots.Teammates;
using Nito.AsyncEx;

/// <summary>
/// Reaches a brain which is an MCP server with the tool <c>think</c>, and maybe <c>get_friend</c>. The contract is described in the Readme.md of this project.
/// </summary>
public sealed class McpTeammateBrain : ITeammateBrain, IAsyncDisposable
{
    /// <summary>
    /// The name of the tool which the brain offers.
    /// </summary>
    public const string ToolName = "think";

    /// <summary>
    /// The name of the tool which returns what the player wrote about an old friend. A brain doesn't need to have it.
    /// </summary>
    public const string FriendToolName = "get_friend";

    private const string ClientName = "OpenMU";

    private readonly ILoggerFactory _loggerFactory;
    private readonly AsyncLock _connectLock = new();
    private Connection? _connection;

    /// <summary>
    /// Initializes a new instance of the <see cref="McpTeammateBrain"/> class.
    /// </summary>
    /// <param name="loggerFactory">The logger factory.</param>
    public McpTeammateBrain(ILoggerFactory loggerFactory)
    {
        this._loggerFactory = loggerFactory;
    }

    /// <summary>
    /// Gets the options with which the situation is written as JSON.
    /// </summary>
    public static JsonSerializerOptions SerializerOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <inheritdoc />
    public async ValueTask<string> ThinkAsync(Uri address, string instructions, TeammateSituation situation, CancellationToken cancellationToken)
    {
        var arguments = new Dictionary<string, object?>
        {
            ["instructions"] = instructions,
            ["situation"] = JsonSerializer.SerializeToElement(situation, SerializerOptions),
        };
        return await this.CallToolAsync(address, ToolName, arguments, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<string?> GetFriendAsync(Uri address, string name, CancellationToken cancellationToken)
    {
        var tools = await this.UseAsync(address, client => client.ListToolsAsync(cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        if (tools.All(tool => tool.Name != FriendToolName))
        {
            return null;
        }

        var text = await this.CallToolAsync(address, FriendToolName, new Dictionary<string, object?> { ["name"] = name }, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <inheritdoc />
    public async ValueTask CheckAsync(Uri address, CancellationToken cancellationToken)
    {
        var tools = await this.UseAsync(address, client => client.ListToolsAsync(cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        if (tools.All(tool => tool.Name != ToolName))
        {
            throw new InvalidOperationException($"The MCP server has no tool '{ToolName}', so it isn't a brain.");
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        using var l = await this._connectLock.LockAsync().ConfigureAwait(false);
        await this.DisconnectAsync().ConfigureAwait(false);
    }

    private async ValueTask<string> CallToolAsync(Uri address, string toolName, IReadOnlyDictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        var result = await this.UseAsync(address, client => client.CallToolAsync(toolName, arguments, cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        if (result.IsError is true)
        {
            throw new InvalidOperationException($"The brain reported an error: {text}");
        }

        return text.Length > 0 ? text : result.StructuredContent?.GetRawText() ?? string.Empty;
    }

    /// <summary>
    /// Calls the brain. If an existing connection fails, it tries it again with a new one: the brain may have been restarted.
    /// </summary>
    private async ValueTask<T> UseAsync<T>(Uri address, Func<McpClient, ValueTask<T>> call, CancellationToken cancellationToken)
    {
        var connection = this._connection;
        if (connection?.Address == address)
        {
            try
            {
                return await call(connection.Client).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                this._loggerFactory.CreateLogger<McpTeammateBrain>().LogDebug(ex, "The connection to the brain is lost, connecting again.");
            }
        }

        var newConnection = await this.ConnectAsync(address, connection, cancellationToken).ConfigureAwait(false);
        return await call(newConnection.Client).ConfigureAwait(false);
    }

    private async ValueTask<Connection> ConnectAsync(Uri address, Connection? failedConnection, CancellationToken cancellationToken)
    {
        using var l = await this._connectLock.LockAsync(cancellationToken).ConfigureAwait(false);
        if (this._connection is { } current && current.Address == address && !ReferenceEquals(current, failedConnection))
        {
            return current;
        }

        await this.DisconnectAsync().ConfigureAwait(false);

        // A brain on the same computer is never behind a proxy. And a model may need long to answer, so only the caller limits the time.
        var httpClient = new HttpClient(new SocketsHttpHandler { UseProxy = !address.IsLoopback }) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = address, TransportMode = HttpTransportMode.StreamableHttp, Name = ClientName },
            httpClient,
            this._loggerFactory,
            true);
        try
        {
            var client = await McpClient.CreateAsync(
                transport,
                new McpClientOptions { ClientInfo = new Implementation { Name = ClientName, Version = TeammateSituation.CurrentVersion.ToString() } },
                this._loggerFactory,
                cancellationToken).ConfigureAwait(false);
            return this._connection = new Connection(address, client, transport);
        }
        catch
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async ValueTask DisconnectAsync()
    {
        if (Interlocked.Exchange(ref this._connection, null) is not { } connection)
        {
            return;
        }

        try
        {
            await connection.Client.DisposeAsync().ConfigureAwait(false);
            await connection.Transport.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._loggerFactory.CreateLogger<McpTeammateBrain>().LogDebug(ex, "The connection to the brain couldn't be closed properly.");
        }
    }

    private sealed record Connection(Uri Address, McpClient Client, HttpClientTransport Transport);
}
