// <copyright file="LookChatCommandTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.GameLogic.Views.Inventory;
using MUnique.OpenMU.GameServer.RemoteView;
using MUnique.OpenMU.GameServer.RemoteView.Inventory;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Network.Packets.ServerToClient;
using MUnique.OpenMU.Network.PlugIns;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.PlugIns;
using BasicModel = MUnique.OpenMU.Persistence.BasicModel;

/// <summary>
/// Tests for the chat command which shows the equipment of another player.
/// </summary>
[TestFixture]
internal class LookChatCommandTest
{
    /// <summary>
    /// Tests that the player who was named is shown, wherever that player is.
    /// </summary>
    [Test]
    public async ValueTask NamedPlayerIsShownAsync()
    {
        var (environment, player) = await CreateAsync().ConfigureAwait(false);
        await AddEquippedPlayerAsync(environment, "Near", new Point(101, 100)).ConfigureAwait(false);
        var far = await AddEquippedPlayerAsync(environment, "Far", new Point(200, 200)).ConfigureAwait(false);

        await new LookChatCommandPlugIn().HandleCommandAsync(player, "/look Far").ConfigureAwait(false);

        GetView<IShowPlayerEquipmentPlugIn>(player).Verify(view => view.ShowPlayerEquipmentAsync(far), Times.Once);
        GetView<IShowPlayerEquipmentPlugIn>(player).VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that the nearest player is shown when nobody was named, but never the player itself.
    /// </summary>
    [Test]
    public async ValueTask NearestPlayerIsShownAsync()
    {
        var (environment, player) = await CreateAsync().ConfigureAwait(false);
        await AddEquippedPlayerAsync(environment, "Second", new Point(104, 100)).ConfigureAwait(false);
        var nearest = await AddEquippedPlayerAsync(environment, "Nearest", new Point(102, 100)).ConfigureAwait(false);

        await new LookChatCommandPlugIn().HandleCommandAsync(player, "/look").ConfigureAwait(false);

        GetView<IShowPlayerEquipmentPlugIn>(player).Verify(view => view.ShowPlayerEquipmentAsync(nearest), Times.Once);
        GetView<IShowPlayerEquipmentPlugIn>(player).VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that a message is shown when nobody is near, or when the other player wears nothing.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="message">The part of the expected message.</param>
    [TestCase("/look", "nobody")]
    [TestCase("/look Naked", "Naked wears nothing")]
    public async ValueTask MessageIsShownWhenThereIsNothingToSeeAsync(string command, string message)
    {
        var (environment, player) = await CreateAsync().ConfigureAwait(false);
        var naked = await AddPlayerAsync(environment, "Naked").ConfigureAwait(false);
        await naked.MoveAsync(new Point(200, 200)).ConfigureAwait(false);

        await new LookChatCommandPlugIn().HandleCommandAsync(player, command).ConfigureAwait(false);

        GetView<IShowPlayerEquipmentPlugIn>(player).VerifyNoOtherCalls();
        GetView<IShowMessagePlugIn>(player).Verify(view => view.ShowMessageAsync(It.Is<string>(text => text.Contains(message, StringComparison.InvariantCultureIgnoreCase)), It.IsAny<MessageType>()), Times.Once);
    }

    /// <summary>
    /// Tests that the class, the level and the spent stat points of the other player are shown as well, in the
    /// language of the player who asked.
    /// </summary>
    /// <param name="language">The language.</param>
    /// <param name="leadership">The leadership, which only the Dark Lord has.</param>
    /// <param name="message">The expected message.</param>
    [TestCase("en", 0, "Other: Lord, level 185, strength 54, agility 812, vitality 120, energy 90.")]
    [TestCase("en", 300, "Other: Lord, level 185, strength 54, agility 812, vitality 120, energy 90, command 300.")]
    [TestCase("zh-CN", 0, "Other：圣导师，185 级，力量 54，敏捷 812，体力 120，智力 90。")]
    [TestCase("zh-CN", 300, "Other：圣导师，185 级，力量 54，敏捷 812，体力 120，智力 90，统率 300。")]
    public async ValueTask LevelAndStatsAreShownAsync(string language, int leadership, string message)
    {
        var (environment, player) = await CreateAsync().ConfigureAwait(false);
        player.Culture = new CultureInfo(language);
        var other = await AddEquippedPlayerAsync(environment, "Other", new Point(101, 100)).ConfigureAwait(false);
        other.SelectedCharacter!.CharacterClass!.Name = "Lord||zh-CN=圣导师";
        foreach (var (stat, value) in new[] { (Stats.Level, 185), (Stats.BaseStrength, 54), (Stats.BaseAgility, 812), (Stats.BaseVitality, 120), (Stats.BaseEnergy, 90) })
        {
            other.Attributes!.SetStatAttribute(stat, value);
        }

        other.Attributes!.AddElement(new SimpleElement(leadership, AggregateType.AddRaw), Stats.BaseLeadership);

        await new LookChatCommandPlugIn().HandleCommandAsync(player, "/look Other").ConfigureAwait(false);

        GetView<IShowMessagePlugIn>(player).Verify(view => view.ShowMessageAsync(message, MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// Tests that the packet contains the equipped items, but not the ones in the backpack.
    /// </summary>
    [Test]
    public async ValueTask PacketContainsOnlyEquippedItemsAsync()
    {
        var (environment, _) = await CreateAsync().ConfigureAwait(false);
        var other = await AddEquippedPlayerAsync(environment, "Other", new Point(101, 100)).ConfigureAwait(false);
        await other.Inventory!.AddItemAsync(20, CreateItem(7, 1)).ConfigureAwait(false);
        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IViewPlugIn, ItemSerializerExtended>();
        manager.RegisterPlugIn<IViewPlugIn, ShowPlayerEquipmentExtendedPlugIn>();
        var (viewer, output) = PlayerTestHelper.CreateRemotePlayer(manager, new ClientVersion(106, 3, ClientLanguage.Invariant));

        await viewer.InvokeViewPlugInAsync<IShowPlayerEquipmentPlugIn>(view => view.ShowPlayerEquipmentAsync(other)).ConfigureAwait(false);

        var bytes = output.ToArray();
        PlayerEquipmentExtended packet = bytes.AsMemory();
        Assert.Multiple(() =>
        {
            Assert.That(packet.Header.Length, Is.EqualTo(bytes.Length));
            Assert.That(packet.CharacterName, Is.EqualTo("Other"));
            Assert.That(packet.ItemCount, Is.EqualTo(1));
            Assert.That(bytes[18], Is.Zero, "The slot of the weapon");
            Assert.That(bytes.Skip(19), Is.EqualTo(new byte[] { 0, 3, 11, 17, 0 }));
        });
    }

    private static async ValueTask<(BotGuildTestEnvironment Environment, Player Player)> CreateAsync()
    {
        var environment = BotGuildTestEnvironment.Create();
        environment.Context.Configuration.InfoRange = 12;
        var player = await AddPlayerAsync(environment, "Hero").ConfigureAwait(false);
        await player.MoveAsync(new Point(100, 100)).ConfigureAwait(false);
        await player.Inventory!.AddItemAsync(0, CreateItem(1, 1)).ConfigureAwait(false);
        return (environment, player);
    }

    private static async ValueTask<Player> AddPlayerAsync(BotGuildTestEnvironment environment, string name)
    {
        var player = await environment.AddHumanAsync(name).ConfigureAwait(false);
        environment.Context.PlayersByCharacterName.TryAdd(name, player);
        return player;
    }

    private static async ValueTask<Player> AddEquippedPlayerAsync(BotGuildTestEnvironment environment, string name, Point position)
    {
        var player = await AddPlayerAsync(environment, name).ConfigureAwait(false);
        await player.MoveAsync(position).ConfigureAwait(false);
        await player.Inventory!.AddItemAsync(0, CreateItem(3, 11)).ConfigureAwait(false);
        return player;
    }

    private static BasicModel.Item CreateItem(short number, byte level) => new()
    {
        Definition = new BasicModel.ItemDefinition { Number = number, Group = 0, Width = 1, Height = 1, Durability = 20 },
        Level = level,
        Durability = 17,
    };

    private static Mock<T> GetView<T>(Player player)
        where T : class, IViewPlugIn
        => Mock.Get(player.ViewPlugIns.GetPlugIn<T>()!);
}
