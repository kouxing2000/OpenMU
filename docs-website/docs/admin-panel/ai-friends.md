---
title: AI friends
sidebar_position: 6.7
description: See what the AI teammates of the players remember, and unbind, export, import or delete them.
---

# AI friends

**Navigation:** *AI friends* — route `/ai-friends` (administrators only)

A bot which a player connected with a language model by `/adopt` talks and
remembers, see
[Talking with a language model](../server-features/bots.md#talking-with-a-language-model).
The page lists these friends. An old friend who was several bots is listed once,
with all of them:

* which bot belongs to which character of the player, and who is a teammate now,
* how much the friend remembers, and when they talked the last time,
* the address of the brain, and whether it can be reached. The language model and
  its key are only set in the brain, so the page can't show them.

The page needs the plugin *AI teammate* and a game server in the same process.
Without them, it still shows what is stored.

## What a friend remembers

**Show memory** opens the page of a friend, with everything the two said, what they
experienced, and the notes of the friend. It can be searched, and a wrong entry can
be deleted.

**Unbind** does the same as `/adopt off`: the bot is an ordinary one again, and the
memory is kept.

## Export, import and delete

**Export** downloads one friend as a readable JSON file, with the text about the
friend, the memory and the bots.

**Delete** removes the friend with the whole memory. Before, the same file is saved
on the server. When that fails, nothing is deleted. The folder is `ai-friends` in the
directory of the server, or what the environment variable `TEAMMATE_BACKUP_PATH`
says.

**Import a friend** reads such a file, also on another server. The characters are
found by their names, in the account which you choose. When a bot doesn't exist
there, the friend is kept as an old friend, whom any bot can be with
`/adopt [bot] [friend]`. If the friend is still there, only the missing memories are
added.

All of it works while the game is running, and the game follows at once. Each change
gets an entry in the [audit history](logs-and-monitoring.md), without what was said.
These operations aren't available as [MCP tools](mcp.md), because the conversations
are private.
