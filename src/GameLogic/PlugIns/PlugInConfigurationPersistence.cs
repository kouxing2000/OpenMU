// <copyright file="PlugInConfigurationPersistence.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using MUnique.OpenMU.PlugIns;

/// <summary>
/// Stores the configuration of a plugin which the game changed itself, so that it survives a restart.
/// </summary>
internal static class PlugInConfigurationPersistence
{
    /// <summary>
    /// Stores the configuration of a plugin in its <see cref="PlugInConfiguration"/>.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="plugInType">The type of the plugin.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="logger">The logger.</param>
    /// <returns><c>true</c>, if the configuration was stored; otherwise, <c>false</c>.</returns>
    public static async ValueTask<bool> TryPersistAsync(IGameContext gameContext, Type plugInType, object configuration, ILogger logger)
    {
        try
        {
            // Load the configuration through a fresh context so the PlugInConfiguration entity is tracked
            // and the change is actually persisted - the in-memory cached config graph is not tracked.
            using var context = gameContext.PersistenceContextProvider.CreateNewContext();
            var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).FirstOrDefault();
            var entity = gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == plugInType.GUID);
            if (entity is null)
            {
                logger.LogWarning("Could not find the configuration row of the plugin {PlugIn} to persist.", plugInType.Name);
                return false;
            }

            entity.SetConfiguration(configuration, gameContext.PlugInManager.CustomConfigReferenceHandler);
            await context.SaveChangesAsync().ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to persist the configuration of the plugin {PlugIn}.", plugInType.Name);
            return false;
        }
    }
}
