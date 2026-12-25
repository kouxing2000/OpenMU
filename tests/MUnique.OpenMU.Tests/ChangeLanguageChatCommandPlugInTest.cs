// <copyright file="ChangeLanguageChatCommandPlugInTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Globalization;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.PlugIns.ChatCommands;
using MUnique.OpenMU.GameLogic.Properties;

/// <summary>
/// Tests for the <see cref="ChangeLanguageChatCommandPlugIn"/>.
/// </summary>
[TestFixture]
public class ChangeLanguageChatCommandPlugInTest
{
    /// <summary>
    /// Verifies that the chosen language is stored in the account, so it is still used after the next login.
    /// </summary>
    [Test]
    public async ValueTask ChosenLanguageIsStoredInTheAccountAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LanguageIsoCode = "en";
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/language de").ConfigureAwait(false);

        Assert.That(player.Culture.TwoLetterISOLanguageName, Is.EqualTo("de"));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("de"));
    }

    /// <summary>
    /// Verifies that the messages are still shown in the chosen language after the next login.
    /// This also has to work for a language which just has resources for a specific culture, such as zh-CN.
    /// </summary>
    /// <param name="language">The chosen language.</param>
    /// <param name="expectedCulture">The culture which is expected after the next login.</param>
    [TestCase("en", "en")]
    [TestCase("de", "de")]
    [TestCase("zh", "zh-CN")]
    [TestCase("zh-CN", "zh-CN")]
    public async ValueTask ChosenLanguageIsUsedAfterTheNextLoginAsync(string language, string expectedCulture)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new ChangeLanguageChatCommandPlugIn().HandleCommandAsync(player, $"/language {language}").ConfigureAwait(false);
        var messageBefore = player.GetLocalizedMessage(nameof(PlayerMessage.InventoryFull));

        var account = player.Account!;
        player.Account = null;
        player.Culture = CultureInfo.InvariantCulture;
        player.Account = account;

        Assert.That(player.Culture.Name, Is.EqualTo(expectedCulture));
        Assert.That(player.GetLocalizedMessage(nameof(PlayerMessage.InventoryFull)), Is.EqualTo(messageBefore));
    }

    /// <summary>
    /// Verifies that an unknown language changes neither the culture nor the account.
    /// </summary>
    [Test]
    public async ValueTask UnknownLanguageKeepsTheAccountAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.LanguageIsoCode = "en";
        var cultureBefore = player.Culture;
        var plugin = new ChangeLanguageChatCommandPlugIn();

        await plugin.HandleCommandAsync(player, "/language xx").ConfigureAwait(false);

        Assert.That(player.Culture, Is.EqualTo(cultureBefore));
        Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("en"));
    }
}
