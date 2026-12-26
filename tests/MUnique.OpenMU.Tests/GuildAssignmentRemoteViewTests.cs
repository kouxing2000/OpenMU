// <copyright file="GuildAssignmentRemoteViewTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameServer.RemoteView.Guild;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Tests for the packet which tells the client the guilds of the players around (<see cref="AssignPlayersToGuildPlugIn"/>).
/// </summary>
[TestFixture]
public class GuildAssignmentRemoteViewTests
{
    private const uint OwnGuildId = 1;

    private const uint RivalGuildId = 2;

    private const uint OtherGuildId = 3;

    /// <summary>
    /// The client gets to know who is a rival, so that they can be attacked like monsters, without
    /// holding the control key. All other players are no enemies.
    /// </summary>
    /// <param name="ownGuildId">The guild of the receiving player; zero, if the player is in no guild.</param>
    /// <param name="guildId">The guild of the visible player.</param>
    /// <param name="expected">The expected relationship.</param>
    [TestCase(OwnGuildId, RivalGuildId, GuildRelationship.Rival)]
    [TestCase(OwnGuildId, OtherGuildId, GuildRelationship.None)]
    [TestCase(OwnGuildId, OwnGuildId, GuildRelationship.None)]
    [TestCase(0U, RivalGuildId, GuildRelationship.None)]
    public async Task RivalsAreMarkedAsync(uint ownGuildId, uint guildId, GuildRelationship expected)
    {
        var (observer, output) = PlayerTestHelper.CreateRemotePlayer();
        Mock.Get((IGameServerContext)observer.GameContext)
            .Setup(context => context.AreGuildsRival(OwnGuildId, RivalGuildId))
            .Returns(true);
        observer.GuildStatus = ownGuildId == 0 ? null : new GuildMemberStatus(ownGuildId, GuildPosition.GuildMaster);
        var member = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        member.Id = 0x1234;
        member.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.NormalMember);

        await new AssignPlayersToGuildPlugIn(observer).AssignPlayersToGuildAsync([member], true).ConfigureAwait(false);
        await new AssignPlayersToGuildPlugIn(observer).AssignPlayerToGuildAsync(member, false).ConfigureAwait(false);

        var data = output.ToArray();
        var expectedMember = new byte[] { (byte)guildId, 0, 0, 0, 0, 0, (byte)expected };
        Assert.That(data, Is.EqualTo(new byte[] { 0xC2, 0, 14, 0x65, 1 }
            .Concat(expectedMember).Concat(new byte[] { 0x92, 0x34 })
            .Concat(new byte[] { 0xC2, 0, 14, 0x65, 1 })
            .Concat(expectedMember).Concat(new byte[] { 0x12, 0x34 })));
    }
}
