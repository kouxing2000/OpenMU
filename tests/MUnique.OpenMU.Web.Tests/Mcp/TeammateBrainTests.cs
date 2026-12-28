// <copyright file="TeammateBrainTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.Tests.Mcp;

using System.Text.Json;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using MUnique.OpenMU.GameLogic.Bots.Teammates;
using MUnique.OpenMU.TeammateBrain;

/// <summary>
/// Tests for the <see cref="McpTeammateBrain"/> with a real MCP server, which is what a player runs as a brain.
/// </summary>
[TestFixture]
public class TeammateBrainTests
{
    /// <summary>
    /// Tests that the brain gets the situation with the documented names, and that a restart of the brain doesn't matter.
    /// </summary>
    [Test]
    public async Task BrainGetsTheSituationAsync()
    {
        var arguments = new List<(string Instructions, JsonElement Situation)>();
        var app = await StartAsync(
            "think",
            (string instructions, JsonElement situation) =>
            {
                arguments.Add((instructions, situation.Clone()));
                return """{"say": "你好"}""";
            },
            0,
            name => name == "小明" ? "小明 played a wizard." : string.Empty).ConfigureAwait(false);
        var address = new Uri(app.Urls.Single() + "/mcp");
        await using var brain = new McpTeammateBrain(NullLoggerFactory.Instance);
        await brain.CheckAsync(address, CancellationToken.None).ConfigureAwait(false);
        var answer = await brain.ThinkAsync(address, "Be nice.", CreateSituation(), CancellationToken.None).ConfigureAwait(false);
        Assert.That(TeammateAnswer.Parse(answer).Say, Is.EqualTo("你好"));

        var (instructions, situation) = arguments.Single();
        Assert.That(instructions, Is.EqualTo("Be nice."));
        Assert.That(situation.GetProperty("version").GetInt32(), Is.EqualTo(1));
        Assert.That(situation.GetProperty("occasion").GetProperty("kind").GetString(), Is.EqualTo("friend_spoke"));
        Assert.That(situation.GetProperty("occasion").GetProperty("isAnswerExpected").GetBoolean(), Is.True);
        Assert.That(situation.GetProperty("friend").GetProperty("stats").GetProperty("力量").GetInt32(), Is.EqualTo(28));
        Assert.That(situation.GetProperty("friend").TryGetProperty("money", out _), Is.False);
        Assert.That(situation.GetProperty("memory").GetProperty("recent")[0].GetProperty("who").GetString(), Is.EqualTo("friend"));
        Assert.That(situation.GetProperty("decisions")[0].GetProperty("options")[0].GetProperty("id").GetString(), Is.EqualTo("a"));
        Assert.That(situation.GetProperty("limits").GetProperty("maximumCharacters").GetInt32(), Is.EqualTo(60));

        Assert.That(await brain.GetFriendAsync(address, "小明", CancellationToken.None).ConfigureAwait(false), Is.EqualTo("小明 played a wizard."));
        Assert.That(await brain.GetFriendAsync(address, "nobody", CancellationToken.None).ConfigureAwait(false), Is.Null);

        await app.DisposeAsync().ConfigureAwait(false);
        Assert.That(async () => await brain.ThinkAsync(address, "Hello?", CreateSituation(), CancellationToken.None).ConfigureAwait(false), Throws.Exception);

        await using var restarted = await StartAsync("think", (string instructions, JsonElement situation) => "I'm back.", address.Port).ConfigureAwait(false);
        Assert.That(await brain.ThinkAsync(address, "Hello?", CreateSituation(), CancellationToken.None).ConfigureAwait(false), Is.EqualTo("I'm back."));
    }

    /// <summary>
    /// Tests that a failing model isn't taken for an answer, and that another MCP server isn't taken for a brain.
    /// </summary>
    [Test]
    public async Task FailuresAreNoticedAsync()
    {
        await using var app = await StartAsync("think", string (string instructions, JsonElement situation) => throw new InvalidOperationException("The model is gone."), 0).ConfigureAwait(false);
        await using var other = await StartAsync("search", (string instructions, JsonElement situation) => string.Empty, 0).ConfigureAwait(false);
        await using var brain = new McpTeammateBrain(NullLoggerFactory.Instance);

        Assert.That(async () => await brain.ThinkAsync(new Uri(app.Urls.Single() + "/mcp"), "Hello?", CreateSituation(), CancellationToken.None).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(await brain.GetFriendAsync(new Uri(app.Urls.Single() + "/mcp"), "小明", CancellationToken.None).ConfigureAwait(false), Is.Null, "Not every brain knows old friends.");
        Assert.That(async () => await brain.CheckAsync(new Uri(other.Urls.Single() + "/mcp"), CancellationToken.None).ConfigureAwait(false), Throws.InvalidOperationException);
    }

    private static TeammateSituation CreateSituation()
        => new()
        {
            Occasion = new TeammateOccasion(TeammateOccasionKind.FriendSpoke, "在吗？", "party", true),
            Me = new TeammateCharacter { Name = "Me", Level = 10 },
            Friend = new TeammateCharacter { Name = "Friend", Level = 12, Stats = new Dictionary<string, int> { ["力量"] = 28 } },
            Memory = new TeammateRecollection { Recent = [new TeammateMemoryLine(DateTime.UtcNow, "friend", "在吗？")] },
            Decisions = [new TeammateDecision("build", "Build", null, [new TeammateOption("a", "A"), new TeammateOption("b", "B")])],
            Limits = new TeammateLimits("zh-CN", 60, ["smile"]),
        };

    private static async Task<WebApplication> StartAsync(string toolName, Func<string, JsonElement, string> think, int port, Func<string, string>? getFriend = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var tools = new List<McpServerTool> { McpServerTool.Create(think, new McpServerToolCreateOptions { Name = toolName }) };
        if (getFriend is not null)
        {
            // The names of the parameters belong to the contract.
            tools.Add(McpServerTool.Create((string name) => getFriend(name), new McpServerToolCreateOptions { Name = "get_friend" }));
        }

        builder.Services
            .AddMcpServer()
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools(tools);
        var app = builder.Build();
        app.MapMcp("/mcp");
        app.Urls.Add($"http://127.0.0.1:{port}");
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }
}
