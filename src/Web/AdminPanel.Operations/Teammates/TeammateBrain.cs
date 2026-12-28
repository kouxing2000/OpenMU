// <copyright file="TeammateBrain.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Web.AdminPanel.Operations.Teammates;

/// <summary>The program which thinks for the friends.</summary>
/// <param name="Address">The address, without anything which could be a secret.</param>
/// <param name="IsReachable">Whether it can be reached.</param>
public sealed record TeammateBrain(string Address, bool IsReachable);
