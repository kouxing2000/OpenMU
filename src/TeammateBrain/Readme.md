# AI teammates

A player can connect one computer-controlled member of the party with a language model: `/adopt [name]`. This teammate
then talks with its own words, remembers everything which was said, comments on what happens, and can be talked into
decisions about its build and its outfit. It still fights, heals and shops like every other bot, so a slow or missing
language model never disturbs the game.

The server doesn't talk to a language model itself, and it has no setting for a key. It calls the **brain**, a program of
the player, which can use whatever it likes: a command line tool, a local model, or an API.

| Part | Where |
|---|---|
| When it talks, its memory and its decisions | `AiTeammatePlugIn` in `src/GameLogic/Bots/Teammates` |
| The connection to the brain | `McpTeammateBrain` in this project |
| The storage of the memory | the schema `teammate`, see `TeammateRepository` in `src/Persistence/EntityFramework/Teammates` |
| The page which shows, exports, imports and deletes it | `AiFriends` in `src/Web/AdminPanel/Pages`, `TeammateOperations` in `src/Web/AdminPanel.Operations/Teammates` |

Only the all-in-one startup registers these services. In the distributed deployment, the teammates have no brain yet.

## The contract

The brain is an MCP server with the Streamable HTTP transport, by default at `http://127.0.0.1:5077/mcp`. It needs one tool,
`think`, with two arguments:

* `instructions` (string): who the teammate is, the rules, and the format of the answer, in the language of the player. It can
  be used as the system prompt as it is.
* `situation` (object): what just happened and what the teammate knows. These are the properties of `TeammateSituation` in
  camel case. Properties without a value are left out.

The simplest brain sends both to a language model, and returns its text.

The result is a JSON object as text. Everything in it is optional, and `{}` means that the teammate says nothing. A text
which isn't JSON is what it says.

```json
{
  "say": "Fine, I'll get a shield right away.",
  "gesture": "smile",
  "remember": ["He thinks that a knight needs a shield"],
  "choose": { "weapons": "shield" }
}
```

* `say` is split into at most three lines, because the game client has only room for 85 bytes per line.
* `gesture` is one of `limits.gestures`.
* `remember` contains up to three facts, which are in `memory.notes` from now on.
* `choose` contains the `id` of an option by the `name` of a decision, both from `decisions`. Everything else is ignored.

When the brain returns an error or needs longer than the configured time, the teammate says nothing, and it talks like the
other bots for the next minute. There is never more than one question at a time per teammate.

## Old friends

With `/adopt [name] [old friend]`, the teammate is an old friend of the player from now on. The game then calls a second tool
of the brain, `get_friend`, with the argument `name`. It returns what the player wrote about this friend as text, or an empty
text if there is nothing. The game stores the first 6000 characters in the profile and sends them with every question, as
`memory.background`. A brain without this tool works as well, but only for `/adopt [name]`. When the brain doesn't know the
friend, but the player already had this friend, the game keeps what it stored.

An old friend is a person and not a character. All bots which were the same friend for the same account share one memory, no
matter which character the player used. The build and the outfit belong to each bot. A line in `memory.related` and
`memory.recent` has a `myCharacter` or a `friendCharacter` if the teammate or the player had another character at that
time. One bot can also be several friends, one after the other, and they never know what the others heard. Without the name of a
friend, `/adopt [name]` brings back whoever this bot was the last time.

## Changes

New kinds of occasions and new properties can be added at any time, and a brain should ignore what it doesn't know. The
`version` only increases when an existing brain would stop working.
