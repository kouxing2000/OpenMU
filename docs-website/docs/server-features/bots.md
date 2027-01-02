---
title: Server-side AI bots
sidebar_label: Bots
sidebar_position: 1
description: Persistent, autonomous characters which populate a server like real players.
---

# Server-side AI bots

Bots are persistent, autonomous characters which populate a server like real
players: they hunt with the skills of their class, level up, spend their points,
keep their buffs up, pick up and wear better gear, restock in town, group up,
defend themselves, and come and go over the day. A player who meets one should
not be able to tell it apart from a quiet human player.

They are driven entirely by the server. No game client is involved and no
packets are exchanged: a bot is a connection-less `OfflinePlayer` — the same
class which keeps a character playing after its owner logs out — with a
navigator on top which gives it a life of its own.

The feature is disabled by default. Enabling it is always a deliberate act of
the server admin.

## How it works

**Bots are ordinary accounts.** Each one is a regular `Account` with the `IsBot`
flag, holding up to five characters with generated names, levels, classes,
stats, skills and starter gear. They are created once, saved like any other
character, and reloaded on every start — a bot's progress belongs to the
server's data, not to a process. Every bot animates one character in its own
persistence context, so the characters of one account can play at the same time.
Names mix the styles players pick — fantasy names, compound names like
"DarkBlade" and short handles like "xRavenx" — so the bots don't stand out as
one family. Names which look nearly the same, like "Hex" and "Hexx" or "Brodan"
and "Broaedan", are drawn again: they would read like one player's alts. The
elves and the summoners are women, and all other classes are men, so names which
only suit one of them, like "Freya" or "MrVlad", go to the right ones. A server can
define its own names, too: one list for everybody, one for men and one for women.

**Two ticks make up the mind of a bot.** The offline MU Helper AI runs twice a
second and does what it does for a human's offline session: attack, heal, buff,
pick items up. On top of it, a bot navigator runs twice a second as well and
decides the things an offline session never had to: where to hunt, when to travel
or warp, when to go shopping, whom to follow. A bot travels in short hops, so it
can stop for a monster on the way; the navigator starts the next hop as soon as
one ends. Everything a bot changes about itself —
equipping, jewels, resets, master points — is queued into the AI tick, so it
never runs while the combat handler is working on the same character.

**Bots act through the regular player actions.** Moving an item, talking to a
merchant, consuming a jewel, entering an event: a bot goes through the same
actions with the same validations a client's packet would trigger. It cannot do
anything a player could not do, and rule changes apply to bots for free.

**The population is split over the game servers.** Bots count towards the player
count of their server exactly like players do, and a server which reached its
maximum player count turns new clients away — so a population large enough to
fill a server would lock the players out of it. `Bot capacity %` (60 by default)
is the share of a server's player limit its bots may occupy; the rest stays
reserved for the players. Which accounts a server animates is a pure function of
the account index and the set of configured game servers, so every server
computes the same split without asking the others — which also holds when each
game server runs as its own process. Exactly one server generates the
population, so accounts and character names are never created twice. Accounts
which do not fit stay offline until the deployment offers the room for them.

## Configuration

The *Bots* feature plugin, in the "Feature Plugins" section of the
[Plugins page](../admin-panel/plugins.md) of the admin panel:

- **`Enabled`** — spawns the bots after the server has started. Off by default.
- **`Number of accounts`** — how many bot accounts to maintain.
- **`Characters per account`** — how many characters each account animates at
  once (at most five).
- **`Bot capacity %`** — the share of a game server's maximum player count its
  bots may occupy; the rest is reserved for the players.
- **`Presence rotation`** — bots log in and out over the day instead of all
  being online around the clock.
- **`Min. online share %`** — how much of the population stays online at the
  quietest hour.
- **`Bots pay reset costs`** — whether bots pay the configured zen and item
  costs for their resets. Off by default: they take no part in the economy those
  costs are balanced for.
- **`Start as fresh characters`** — newly generated bots start like freshly
  created player characters: at level 1 with level-0 starter equipment, no reset
  history and only the skills their level-1 stats allow, instead of with a
  random level and upgraded gear. Only affects bots which are generated from now
  on - an existing population keeps its state until it is regenerated (see
  `Reset bots`).
- **`Jewel stock per kind`** — how many Jewels of Bless, Soul, Life and Chaos a
  bot keeps of each kind (Chaos only with a lucky piece to mix). Above it, it
  stops picking them up and sells what it already carries. Depends on the
  server's drop rates: on high rates a small stock keeps the backpack free, on
  low rates a larger one is never reached anyway.
- **`Maps forbidden for bots`** — maps bots never warp to, picked from the
  configured maps: they don't hunt there, don't follow a party leader there and
  don't enter events held there, and a bot which logs in on one leaves it.
  Players are not affected. Empty by default; servers use it for maps where bots
  get in the players' way, like the Arena or Crywolf.
- **`Potion stock charges`** — how many charges of healing and of mana potions a
  bot restocks to at a merchant. Depends on what the shops sell: a server whose
  potions come in stacks of 255 fills the target in a single purchase.
- **`Bots follow players`** — which bots come on their own to the map on which a
  player stays: none (the default), the ones which are strong enough for the
  map, or all of them. See [Coming to the player](#coming-to-the-player). Applied
  without a restart.
- **`Companions up to level`** — keeps more bots of different classes ready, up to this
  level, for the [teams](#a-team-at-once) of the players. 0, the default, means none.
- **`Companions per stage`** — how many of them are kept ready for each stage: 25 by default.
  The stages are the levels 1 to 50, 51 to 100, 101 to 200, 201 to 300 and 301 to 400. Each
  account has one character per stage. After a change, the missing ones are created at the next
  start of the server, or at the next hourly check.
- **`Reset bots`** — deletes the whole population and generates it again, then
  clears itself. With the number of accounts set to zero it deletes without
  generating anything.
- **`Purge bots`** — deletes the whole population WITHOUT generating a new one,
  and switches the feature off. It works with the feature enabled or disabled;
  the switch-off is what makes it a purge, since the same pass would otherwise
  create the population again right after deleting it. Clears itself afterwards.

## What a bot does

### Hunting and travelling

A bot hunts where the monsters actually are: it scans its surroundings for live
monsters instead of walking to a spawn point which may be empty. Long distances
are covered with a cached route over the whole map, walked a few steps at a
time, so the bot can stop and fight on the way.

It only engages what it can survive. The decision is made against the monster's
real damage, defense and attack rate versus the bot's own defense, health and
chance to be hit — a monster's nominal level says little about its punch on the
high-end maps. An agility build's dodge therefore counts as the defense it
really is, and better gear opens tougher maps, exactly like for a player.

Map access follows the game's warp list, and a bot travels on a player's terms:
it enters a map only if its level may legally warp there, it meets the
requirements of the map and of the warp, and it pays the warp's fare out of its
own Zen. A bot which finds
itself on a map it may not be on (after a reset, for instance) leaves for the
best map it may use. The map it reached is persisted, so a restarted bot wakes up
where it stopped.

A map is judged per warp entry, by the monsters closest to that entry on foot.
Some maps hold parts which can't be walked between at all - the seven floors of
the Lost Tower, the three parts of the Dungeon - and even a map which can be walked
through in one piece has very different monsters near its entries: in Elvenland
the first entry leads to level 4 to 13, the third to level 30 to 48, about 180
steps away. So a bot enters through the entry next to the monsters it came for,
may warp to a better floor or zone of the map it is already on, and only picks
hunting grounds it can walk to. The split of each map is computed from its terrain
once and kept for the lifetime of the server, so terrain edited in the admin panel
needs a restart to be taken into account.

Which map it goes to is drawn rather than maximized. The maps of a level band
differ by a few monster levels, so always taking the strongest one made it every
bot's answer and left the rest of the band deserted. The best map still wins
about a third of the picks and the runners-up split the rest, so the population
spreads over the maps a player of that band would choose between. Every map in
the draw is one the bot may legally reach, can afford, and which is better than
where it stands - the draw only decides between improvements. Maps whose monsters have less
than two thirds of the level of those on the best one are left out, so a player with a new
character doesn't meet bots of the highest levels on the first maps, except in the towns.

A map can pass every check and still pay nothing: the monsters the bot may fight
are a rare kind among ones it must refuse, or other hunters empty the grounds
first. The bot notices the way a player would, by having landed no hit in
minutes, and steps down to easier ground one notch at a time until it finds
something it can farm; the regular map choice carries it back up as its level and
gear recover. It tries all the other maps which suit it before it goes any lower. A bot which cannot afford any trip at all walks home to its class
town for free, so it is never stranded on ground it cannot earn on.

The survival check judges one monster at a time, so ground with dense packs can
pass it and still be too much. A bot which dies to monsters three times within ten
minutes in the zone of one warp entry keeps away from that zone for half an hour:
it neither warps there nor picks its hunting grounds or targets there, and settles
for the next best zone - another floor of the same map or another map. In a party
only the leader's own deaths count, as the leader decides where the party hunts.

### Fighting and progressing

A bot fights with the strongest skill of its class it has learned and can pay
for; casters keep their distance and drink mana. Between skills worth about the
same it takes the one with the longer reach - the flat bonus of a spell is a
rounding error next to a high-level character's own damage, while three tiles of
range are three tiles at any level. Skills the game only activates during a
castle siege are left out, and so are a pet's skills unless the pet is actually
equipped: Plasma Storm draws its damage from the Fenrir, but the attribute behind
it is derived from the character's own stats, so nothing but the pet slot tells a
mounted character from one riding nothing. Mount-bound skills stay out entirely
instead: bots neither learn nor use them (even if a looted pet ends up in the
pet slot). Skills are learned like a human
player learns them: a freshly generated bot starts with the skills its start
level and stats entitle it to (a fresh level-1 character almost none, a veteran
a plausible kit up to its level), and from then on it loots skill orbs and
scrolls from the ground and consumes them - never granted magically on level-up.
A scroll which does not drop yet where the bot hunts stays unknown until the bot
gets there, and skill-orb pickup follows the same upgrade-items toggle as gear.
Once learned, the class buffs are kept up on their own. Mount-bound previously
learned skills go quiet on their own (they are never selected), but scroll skills
a character learned too early keep working - regenerating the population with
`Reset bots` is the way to a clean slate.

While a bot just hunts, it doesn't use the strongest skill all the time. Each day it
likes three to five of its attack skills, which follow from its name and the date, so
nothing is saved. It stays with one of them for up to 45 seconds and then changes to
another one; the better a skill is, the more often and the longer it is used. A skill
which does less than 40 % of the damage per second of the best one is not used. Against
players, in a castle siege, in the soccer match and in the events, the bot uses the strongest one.

An area skill of a hunting bot hits the same monsters as that of a player: its area, the
number of hits and the maximum number of targets come from the settings of the skill. In the
events and in a castle siege, it hits every monster within the range of the skill around the
target once, because teams of bots would be too weak for the highest events otherwise. A Dark
Lord doesn't use Electric Spike next to other party members, because it costs their health.

A skill the character cannot currently cast is passed over, in the attack
rotation and in the buffs alike. That is not the same as not having learned it: a
reset keeps every skill but takes back the level which unlocked it, so a veteran
back at level 12 still owns Swell Life, which asks for level 120. The game
refuses such a cast silently, so a character which kept trying would simply stand
there — buffing something that never takes effect, and never getting as far as
attacking.

Level-up points follow a per-class build from the community stat guides,
independent of the server type: the class decides the stats, and on reset
servers the vitality a character actually receives is capped at a modest,
per-bot target — shield and agility-based defense tank there, while classic
servers keep the guide's plain vitality percentage. Each class has two
archetypes (a warrior or a wizard Magic Gladiator, an agile or a sturdy Blade
Knight, an archer or a supporter Elf, a sturdy or an agile Soul Master or Summoner, a commander or
a warrior Dark Lord, a strong or a sturdy Rage Fighter) with two or three variations each. A bot rolls
one of them, and its shares are up to 15 % higher or lower than those of the guide, so hardly two bots
spend their points the same way. A stat which hits a server's maximum overflows into the rest of the
build. All of this follows from the name of the bot, so it never changes its mind.
The build's proportions apply to everything a character has invested, not to
each level-up's handful of points on its own, so the small shares — a wizard's
strength, a supporter's agility — grow over the levels too, and a character
which is off its build (from before this rule, or from a reset which keeps the
stats) is evened out over its next level-ups: its stats above their share wait
until the others caught up.

Before the build gets its points, the skills and the gear do. A build with 2 %
energy, like that of a Dark Lord, would never learn more than the first skill of
its class. So a bot first keeps the energy, leadership and so on which its
skills and their orbs and scrolls require, the cheapest ones first, as long as
that takes no more than 15 % of all its points beyond what the build invests
anyway. Only skills which suit the build count (no spells for a Magic Gladiator
with a sword), and the main stat of the build is left to the build. Then comes
the gear. A bot keeps the strength, agility, energy or vitality its worn weapon,
shield and armor require one item level up — it takes a piece off to apply a
jewel and has to be able to put it back on — and plans for the best weapon and
armor it can find at its level: monster drops whose drop level and level
requirement it reaches. Of those, it takes what fits its [personal
style](#items-and-money), and none which would take more than half of all its
points beyond what the build invests anyway, or more points than it has. That is
why a supporter Elf invests the agility of an armor set, and why a top set out
of reach (a Titan Armor at level 150) doesn't swallow a knight's build. Wings,
pets and jewelry need only a level and play no part in it.

Every third supporter Elf is a pure one. Nine of ten points go into her energy, and she has
strength and agility only for a light armor: Wind, Spirit or Guardian, whichever she likes
most among those for which she has the points, and Vine or Silk before that. A few more points
are kept as a reserve for the upgrades.
The merchants sell no excellent or ancient armor, so she does what a player would do: she buys
the normal parts and the jewels which make all of them excellent, or in every second case
ancient. She pays the jewels with her own money, also when she is in the team of a player, and
once she wears her set, she takes no other armor from the ground.

Bots evolve like players do. The second-generation class change happens at level
200 — the same assignment the class-change quest performs — the rewards of the
quest 'Gain Hero Status' come at level 220 (another point for each level, and
the permission to learn Strike of Destruction), and the master class at the
game's maximum level, followed by a relog, because the master attributes only
mount when a character enters the world. Master points go into the master skill
tree through the regular action, with its rank gates and skill requirements,
preferring passives which boost a stat and strengtheners of skills the bot
actually uses; a bonus tied to a weapon type the bot does not fight with is
never bought. On a server with the reset feature, a bot only masters once its
reset limit is exhausted — while resets remain, resetting is what players do, so
the bots do it too.

A mastered bot changes what it hunts. Master experience is only granted for
monsters of at least the configured
[minimum monster level for master experience](../admin-panel/game-configuration.md#general)
(95 in the default configuration), and a character at the maximum level earns
nothing else — so below that line a kill pays a mastered bot nothing at all. It
therefore looks for maps which hold such monsters, and takes the weakest ones
above the line rather than the strongest: master experience hardly grows with
the monster's level, so the cheapest kill above it is the best one. Those
monsters carry 40.000+ health, well beyond the hit budget a bot's usual gear
affords, so the budget is stretched for them — a slow fight it survives beats a
quick one worth nothing. What is not stretched is its survivability: a monster
whose hits the bot cannot take is refused, mastered or not.

### Items and money

Dropped gear is judged before it is picked up: a bot collects what it can wear
and what is worth money, and leaves the rest lying. An upgrade is put on through
the regular move-item action, with the whole swap planned first — which slot,
and which pieces have to come off, including the other hand for a two-handed
weapon. If the engine refuses the equip after all, the old gear goes straight
back on. The replaced piece stays in the backpack and is sold on the next trip
to town, rather than being dropped where the next bot would pick it up again.

An excellent or ancient item always drops at level 0, while the gear of the merchants gets upgraded.
So when a bot compares one with a normal item, the levels up to +6 don't count: it puts the found item
on at once, unless what it wears is above +9.

Otherwise, and always for the teammates of a player, an excellent or ancient item is judged without its
level, because it can be upgraded. When it only becomes better than the worn one that way, the bot carries
it to town first. Before that, it does the sums: with the plugin `Guaranteed success`, it knows
how many Jewels of Bless and Soul it takes until the item is better than the worn one. They must not cost more
than a half of its money, and when the bot is going to buy something better within 30 levels
anyway, it doesn't upgrade the item beyond +6.

A player gets the first chance: when it killed the monster, alone or with its party, the bots
leave every jewel, and every excellent or ancient item for its class, on the ground for 20
seconds, as long as it stays within 12 tiles. When several bots of a party would wear an excellent or ancient item, the one whom it
suits best has another 10 seconds before the others take it. Gear which several classes share
goes to the Dark Wizard, Dark Knight, Fairy Elf or Summoner before the Magic Gladiator, Dark
Lord or Rage Fighter, who have their own; after that, it goes to the one with the weaker gear.

With the setting `Excellent jewelry`, every bot gets an excellent pendant and two excellent
rings as soon as its level allows it. Which ones, and which options they have, follows from
its name. What it wore there is destroyed, unless it was excellent or ancient. By default,
the setting is off, and the bots only wear the jewelry which they find.

A merchant trip is the only moment a bot can turn loot into anything, so it goes
whenever it has something to gain there: the backpack is filling with junk, the
potions are running low, a jewel is waiting to be used, or a surplus is waiting
to be sold. Restocking needs the means to pay for it, though - Zen, or loot to
sell once it is there. A broke bot buys nothing, so the trip would leave it just
as short as it set out, and it would set out again instead of hunting, which is
the only way it could have earned the money. It picks the merchant which sells what it needs right now, and on a
map whose merchants sell no potions while it needs some, it warps home to a real
town instead. While the shop dialog visibly occupies it, the bot sells its junk,
repairs its gear — which is what earns the NPC's discount — and buys potions and,
where a shop offers them, jewels.

At the merchant, a bot also buys the weapons, shields, armor parts and skill items which
fit its class, level and stats and are clearly better than what it has, and puts them on
or learns them at once. It gets the goods of all merchants of the server at the one it
visits, pays the regular price, and keeps some Zen for repairs and potions. None buys the
rewards of events, like the weapons of the archangel. It keeps its stat points for the
requirements of what the merchants sell, and for what drops if nobody sells it. An elf who
heals doesn't do that for a weapon: energy helps the whole party, so she takes the best bow
she can hold with the points she has.

Bots of the same class don't all look the same, because each one has a personal style,
which follows from its name:

- About 60 % wear all parts of the same armor set. They change from one complete set to a
  better one, and only keep an excellent or ancient part of another set.
- About 25 % combine the parts of different sets as they like.
- The others take what is the best for their build, whatever it looks like.

The first two choose by their taste among everything which isn't worse than the best by more
than a third, so they are a bit weaker than they could be. The same goes for the weapon: two-handed or
one-handed with a shield, a bow or a crossbow, and four of ten warriors take a second weapon instead of a
shield. A Rage Fighter always does.

Only Jewels of Bless, Soul, Life and Chaos are collected, and only up to the
configured stock — Chaos only by a bot which wears a lucky piece it can still
mix: a bot does not trade and uses no other crafting, so any other kind would be
a backpack slot it never gets back. Bless, Soul and Life are spent
on its own equipment through the regular consume action, with the same success
rates and failure penalties a player faces, and with the caution a player shows:
a Soul is only risked where a failure cannot destroy the item's level.

From +9 on, a bot takes its worn weapon, shield and armor pieces to the Chaos
Goblin — warping to a map where one stands, Noria in Season 6, and paying the
fare — and mixes them up to +15, one level at a time, as the goblin's +10 to +15
combinations configure it, with their jewels, price and success rate. Like most
players, it only puts pieces with luck into the machine, and only when it could
wear the piece one level up on its base stats and has room in its backpack for
it. A failure costs it the
piece, as it costs a player: the bot goes without until it finds another one.
Wings, pets and jewelry never go in.

A bot which reaches the server's maximum inventory money can no longer sell
anything — the money simply does not fit. What it cannot sell it keeps, and
destroys only what has no other way out: jewels beyond its stock, and, while the
backpack is genuinely full, junk gear. The repair bill is what normally keeps it
away from that limit in the first place.

Wings do not drop, so bots earn them at the classic milestones instead — the
first pair at level 180, the second at 280 and the third, master-only pair at
400. Which class wears which pair comes from the item data, and the outgrown
pair is destroyed rather than dropped.

### Selling on the market

With the `Bot merchants` plugin (off by default, next to `Bots` in the plugin
list), the bots sell their best loot to the players in personal stores on Loren
Market, the map which is made for them. There are no dedicated merchant bots:
any bot from level 6 may become one now and then.

On its trips to town, a bot puts the loot worth a stall into its personal store
instead of selling it to the NPC, each piece with its price:

| Goods | Price class |
|---|---|
| Ancient items | expensive |
| Excellent items with two or more options | expensive |
| Excellent items with one wanted option and luck | expensive |
| Excellent items with one wanted option, without luck | medium |
| Excellent items with only a cheap option, with luck | cheap |
| Normal items of the higher sets from +7, with luck | cheap |
| The jewels above the stock the bot keeps | its own price |

The wanted options are damage decrease, defense success rate and reflection on
armor, and excellent damage, the damage increases and attack speed on weapons;
more life, mana or zen are the cheap ones. "Higher sets" start at the drop
level 60. Each price class has its currency - zen or a jewel - with surcharges
per level above +7 and per additional option, and ancient items and the best
excellent items of the higher sets cost more. For each kind of jewel, the
currency (zen or another jewel) and the price are set separately; by default,
the jewels are sold for their value in zen. A store holds at most two jewels of
a kind (`Jewels: maximum per kind`): Jewels of Chaos are the most common loot,
and with more, many stalls offered nothing else. Prices in jewels need the
`Player shop currencies` plugin with these jewels; goods whose currency isn't
allowed are sold to the NPC as before. Players of the original client can only
buy goods for zen.

A zen price isn't exact to the last coin: when a good goes into the store, its
price is drawn within 10 % up or down and rounded the way a player would ask
for it - to 50,000 below a million, to 100,000 below ten million, to whole
millions above. A Jewel of Chaos costs 750,000 at one merchant and 850,000 at
another. The price stays until the good is sold or leaves the store; prices in
jewels stay exact. `Zen price spread` 0 keeps all prices exact.

With enough goods (4 by default, `Minimum goods to start`), a bot goes to the
market for a shift of 30 to 90 minutes: through the map's spawn gate, regardless
of the warp list, to a stall apart from the other merchants - anywhere in the
safezone of the market, at least two tiles away from the walls, so no store
blocks a corridor like the entrance. Some players sell in town instead, and so
do 20 % of the shifts: in Lorencia, Devias, Noria or Elvenland, in the safezone
near the spawn gate, in the middle of the town (`City merchants (%)`, `City map
numbers`); a city without a free stall sends the bot to the market. Every store
gets a name no other open store has. At most 50 bots per game server sell at the
same time (`Maximum merchants`) - a ceiling, not a number of merchants: only
bots with enough goods go, so there are few right after a server start. A bot
leaves early when it sold everything, after 30 minutes without a sale, or when
it logs out; then it warps home and goes back hunting, and its next shift is two
hours later at the earliest. A bot in a party of bots leaves it for the shift,
like a player who goes selling; a party with a player is never left. At most 3
bots start a shift every 30 seconds (`New merchants per 30 seconds`), so after a
server start the market fills up within minutes and the parties don't fall apart
at once. On a shift, a bot declines party invitations.

A bot buys nothing, so the zen and the jewels paid for its goods are removed
right after each sale. There are no discounts - players would learn to wait for
them. A good which found no buyer for three shifts leaves the store and is sold
to the NPC, making room for fresh goods. The server counts these shifts in
memory only: a restart, or a day in which the good wasn't on the market, starts
the count over.

### Mini game events

A bot never enters Blood Castle, Devil Square or Chaos Castle on its own — it
has no ticket and does not farm for one. It enters when a player who leads a
party with bots enters with their own ticket: the leader's entry legitimizes the
visit for the whole group.

Each bot is checked against the entry restrictions a player faces (the level
bracket, including the separate one for the special characters, the master-class
requirement, the player-killer rule). A bot which does not qualify leaves the
party and goes back to its own life instead of blocking the entry.

Inside, its open-world routine is suspended: no shopping, no map changes, no
grudges. It fights what the event throws at it and keeps up with the
leader. Chaos Castle is a free-for-all, so there the other participants are
targets like everyone else — and a fight inside leaves no grudge outside. A bot
which dies respawns in the safezone like a player, which takes it out of the
event; the survivors are warped out when the event ends.

### Company and rhythm

Bots hunt in parties of two to five, grouped by level so the whole party can
hunt the leader's maps. Each party holds exactly one energy elf buffer and
one of each build at most, and buffers group up whenever a party can be
formed around them. Generation sizes the buffer count to the expected party
count. The elf heals, the buffs are shared,
the party experience bonus applies. Parties re-form every hour.

A player may invite a bot into their own party: it accepts after a human-like
pause of a few seconds, as long as it is not in the middle of an errand. There is
no level gate — just like OpenMU's own party action, a bot accepts an inviter of
any level, since it is the player who invites, and once it joins it stays for the
whole session. A living player takes precedence over the bot's own company
— a bot hunting with other bots leaves them for the inviter, and breaks that bot
party up if it was leading it, so a player never has to guess which bot happens
to be free. In a party the bot follows its leader — in town too, back from a
fight once it falls more than twelve tiles behind, and to another map through the
warp entry closest to the leader, so it lands on the leader's floor. It pays that
warp like a player; one which can't afford it hunts where it stands, without trips
of its own, until it can — and defers a due reset, leaving
only on the engine's own terms: when the party disbands, when it is kicked,
when the leader enters a map it may not access, ten minutes after every human
companion has disconnected without reconnecting, or before the bot's own logout
(the presence rotation or a fault restart stops it).

A bot fights back when a player attacks it, but only as far as the game's own
PvP rules allow: inside the active self-defense window, or against a player
already flagged as a killer. It can therefore never be provoked into becoming an
outlaw that players could farm for free. It remembers who hit it, and a killed
bot walks back to its killer — waiting for a legal opening rather than taking
one.

Over the day, the presence rotation logs bots in and out: fewest in the early
morning, most in the evening, and never more than one at a time, so the
population ebbs and flows instead of appearing and vanishing in blocks. The
master of a guild and the fighters of a guild war always stay.

### A team at once

Inviting bots one by one takes a while. With a chat command, every player can fill
the own party with them:

- **`/team`** fills the party (five players by default). `/team 1` to `/team 4` choose
  the number of bots. A second call fills it up again.
- **`/team status`** shows the class, the level and the spent stat points of each other member of
  the party. It doesn't call any bots.
- **`/team swap Name knight`** sends one of them away for good and gets another one of this class. Without a class,
  one comes which the team doesn't have. `energyelf` stands for an elf who spends nearly all of her points for energy.
  Nobody leaves unless there is somebody to come.
- **`/team off`** sends them away.

First of all, the team gets an elf who invests in energy, because she heals and strengthens
the others - the one with the most similar level, even if it's far away. The other bots
have a similar level (in steps of 3 to 30, a fifth of the player's level), but the ones of
the enemy camp only come when nobody else fits. One of each class which is missing comes
first, then another build of the same class, as far as there are some within one more of
these steps. Which of the missing classes come is random. An archer elf counts as another
class than the elf who heals. Magic Gladiators come last, because they fight like the
knights or the wizards.

The bots leave the low levels behind quickly, so a player with a new character may find
nobody of a similar level. That's what the companions are for (see `Companions up to
level` in the [configuration](#configuration)). Each of their accounts has characters of
different classes for all stages, from the first levels to the highest ones. Among
those with a similar level is always an elf who heals. A new companion gets the armor and
the weapon which the fewest of the others have, so that a player meets nearly all of them
in the world. They only gain
experience in the party of a player, don't log out over the day, and belong to no guild.
When they grew together with a player, new ones take their places at the next hourly
check, up to twice as many as needed. On a deployment with several game servers, the
first one animates them.

With the setting `Regular teams`, each character has a team of its own: the bots which came
when it called for the first time come first at its next calls, too, and grow together with
it. They appear in the friend list of the character, don't join the team of another
character, and only gain experience with their leader, or while the leader plays without
them and has a higher level. When one of them can't come, somebody else fills in for this
time. When the player deletes one from the friend list, the next call brings a new one. Who joins
gets a weapon and an armor for its level once, upgraded with jewels as far as a bot of this
level would do it, and pays for everything which comes later. The
companions among them are replaced in the pool, so that the next character finds its team as
well. By default, the setting is off: then each call takes the bots which fit best at the moment.

Unlike a bot which was just invited, a member of the team goes wherever the
player goes: three seconds after the player arrived on another map, it stands
next to the player, without a fare and no matter how strong the map is. The same
applies when the player warps on the same map. The followers of a party stay
three to five tiles away from their leader, each at its own place, and don't
share a spot when they fight the same monster. Where the terrain leaves no room
for that, they come closer. When the leader walks up to one of them, it stays
for 15 seconds before it makes room, so that the player can click on it.

The player decides where the team hunts, so the team fights every monster within eight
tiles of the player, even one which is too strong for a bot on its own, and collects the
drops only when nothing is left to fight. When the player attacks a member of a rival
guild, or such a member attacks somebody of the party, the bots help as long as the fight
lasts and for one minute after the last hit. The same applies to other bots in the party of
a player. A bot which belongs to no guild, like a companion, fights at the side of the
player, and its kills have no consequences either.

With the setting `Equal numbers in fights`, both sides are equal in number in the open world:

- When a player attacks a bot of a rival guild, as many bots fight back as the party of
  the player has members on this map: first those in the party of the attacked bot, then
  others within twelve tiles. One which dies makes room for the next one the player attacks. All others
  stay out of it, even if an area skill hits them.
- Every ten seconds, the bots on the map of the player form parties of the same size as
  the party of the player, the rivals among themselves. When the player is alone, they
  hunt alone, too. The remaining ones, who are too few for another party, stay alone.

Events, guild wars and sieges have their own rules. By default, the setting is off: then
only the attacked bots fight back, no matter how many.

A member of the team does no errands meanwhile, and the presence rotation
leaves it in the game. It enters Blood Castle, Devil Square and the other events
together with the player, regardless of its level, its class and a ticket; only the
player needs those. Chaos Castle allows no parties, so the team ends there.

Players don't have to wait for the schedule of the events:

- **`/bc [level]`** brings the player and the bots of the party into a private Blood
  Castle, **`/ds [level]`** into a private Devil Square. That's possible at any time,
  without a ticket. The level is the one which matches the character, unless another one
  is given. The event starts after a minute, and doesn't count for the ranking.

These two commands bypass the tickets, so a public server may want to deactivate their
plugins (`BloodCastleChatCommandPlugIn`, `DevilSquareChatCommandPlugIn`).

In the Devil Square, the team stays at the side of the player and fights what is around
them. In the Blood Castle it charges: the bots clear the bridge ahead of the player, and
run to the gate, the guards behind it and the statue as soon as the way is free. They
wait when the player is more than 16 tiles behind, and catch up when the player is ahead.
They leave the weapon of the archangel to the players, and follow the player again on the
way back. When the player leaves an event, the team follows after three seconds.

When the player comes to a town, the team goes shopping once: the bots walk to the
merchant who sells what they need, sell, repair and buy, and return to the player. When
there is no such merchant nearby, they get everything where they stand. So that they can
keep pace with the player, the members of a team and the companions get the Zen they are
missing, and their new gear is upgraded up to +6, as far as they can wear it.

They also buy a pet when they have none, or when less than a quarter of its durability is left:
an Imp, which increases their damage, or a Guardian Angel, which protects them, if they are elves
who support the others. The pets which do more, like the Demon or the Pet Skeleton, are left to the
players. They don't buy mounts either, because not every skill can be used on them.

With the plugin `Guaranteed success`, a jewel can't ruin anything, so they go on from there:
they spend the money which they earned themselves on Jewels of Soul and Life, if a merchant sells
them. They finish the weapon first, and then piece after piece, but no piece gets a level for
which they don't have the stats. Gear which they will replace soon isn't worth much: what has a better
successor within 30 levels stays at +6. Apart from that, below level 200, they stop at +7 with an option level of 3, below level 400 at +9 with 4, and from then on at
+15 with 7. In each visit, they keep at least a half of their money for the next gear.

The team ends when the player leaves the party. After a lost connection, the bots
keep their places for ten minutes.

### Coming to the player

On a big world a small population is hard to find. Every player can bring it to
the own map with a chat command:

- **`/gather`** calls all bots of the game server to the map of the player,
  regardless of their level, equipment and money. They arrive one after the other
  within about 30 seconds, 4 to 14 tiles away from the player, so most of them are
  on the screen, and the answer says how many come and why others don't.
- **`/gather off`** sends them back to their own routine.

Around the player a bot hunts what it can hunt safely; one which finds nothing
like that stays near the player and strolls about. It doesn't go shopping or
back to its favourite map meanwhile, and a due reset waits. A bot which monsters
killed three times within ten minutes on that map gives up and goes its own way.

The call is bound to the map: two minutes after the player left it, the bots
return to their routine. When several players call, the latest call counts. It's
refused in mini games, on their maps, on the castle siege map during a battle and
on the `Maps forbidden for bots`. A bot in a guild war or in a party with a
player stays where it is.

With the setting `Bots follow players`, they come without being called, ten
seconds after a player arrived on a map, and follow to the next one. Several
players share the bots evenly. *Only bots which are strong enough* takes the ones
which may enter the map and can hunt its monsters. A called bot stays with the
player who called it. Two minutes after the last player left the game, all of
them return to their routine.

### Guilds and wars

The separate feature plugin *Bot guilds* splits the whole population into two
camps, half and half and balanced by level. It's disabled by default.

**The camps.** Each camp consists of up to four guilds per game server. The bots
of level 100 or higher found them, like players would, and the rest of the bots
is spread over them; a camp with fewer suitable masters has fewer and bigger
guilds, and the other one the same number. The guilds are ordinary guilds: they
are stored, listed and ranked like the ones of players, and found once.

- The guilds of the **enemy camp** form one alliance.
- The guilds of the **ally camp** join the alliance of a player's guild as soon
  as its guild master is in the game. This guild has to be the master of its
  alliance or have none. An alliance has at most five guilds, so the guild of the
  player and four bot guilds fill it. When there are several guilds of players,
  the first one gets the camp, and keeps it until it leaves the alliance or is
  disbanded.
- The chat messages call the two camps the *Justice alliance* (allies) and the *Evil
  alliance* (enemies).
- The two alliances are **hostile** to each other. Their members can be attacked
  at any time without becoming a player killer. The bots never start such a fight
  outside of a war, but they defend themselves.
  The game client shows the names of the enemies in red, and attacks them without the Ctrl key.

**The leader of the allies.** With `/leader`, every player can lead the ally camp
with any character, without level or other requirements. The character becomes the
master of the *players' guild* (`Justice` by default), which is founded the first
time, and the ally camp joins it. The previous master stays in the guild as a normal
member and doesn't have to be in the game. A normal member of another guild leaves
it; the master of another guild has to disband it first. The leader can't change
during a guild war or a soccer match.

**Guild wars.** A guild master declares war with the game's own command
`/war <guild>` to any guild of the enemy camp. Its master accepts after a few
seconds, unless it's in a mini game or in a party with a player. The war is
fought by both camps: the bots of the ally camp are called to the side of the
player, and the enemy camp sends the same number, at least two and at most 50 per
side. The members of the player's guild join as the game defines it, when they are
in the party of the guild master. The bots come to the map of the player as far
as their level, their money and the map allow it, wait for opponents outside of
the safezone, and return to the fight after they died. Fighters who left the game
are replaced. Without allies, a player who comes alone meets two opponents.

A kill counts one point, a killed guild master two. The points which are needed
to win rise with the number of fighters, from 20 up to 200. After 30 minutes the
side with more points wins; on a draw the next kill decides, and after five more
minutes the war ends without a winner. It also ends when the player who declared
it leaves the game. Kills in a war never lead to a grudge or to the player killer
state. Wars between two guilds of players are not changed.

**Chat commands**, for every player:

- **`/leader`** makes the current character the leader of the ally camp, see above.
- **`/guilds`** shows the leader of the ally camp, and lists the bot guilds with
  their camp, master, members and average level.
- **`/recruit [name]`** takes a bot of the ally camp into the guild of the guild
  master who typed it. Without a name, it's a bot of the own party, otherwise the
  closest one. Guild masters and the enemy camp can't be recruited.
- **`/ally`** brings the ally camp into the alliance, for the case that `Allies
  join the player's alliance` is switched off. `/ally <guild>` asks a single one.

The configuration of the plugin:

- **`Guilds per camp`** — at most four, because of the size of an alliance.
- **`Names of the ally guilds`**, **`Names of the enemy guilds`** — at most eight
  characters each, separated by commas. The camp of an existing guild follows
  from its name, so choose them before the first activation. Every game server
  takes the next names of the list.
- **`Name of the players' guild`** — the guild which `/leader` hands over, at most
  eight characters. Without a name, the command isn't available.
- **`Allies join the player's alliance`** and **`Camps are hostile`** — see above.
- **`Accept guild wars`**, **`Accept alliances`**, **`Accept new members`** — how
  the masters of the bot guilds answer.
- **`Minimum war fighters`**, **`Maximum war fighters per side`**, **`Maximum war
  duration`** — the size and the length of a war.
- **`Lowest winning score`**, **`Winning score per fighter`**, **`Highest winning
  score`** — a war is won with the number of fighters per side times the score per
  fighter, within these limits.

Switching the plugin off keeps the guilds; their masters decline everything then.
`Reset bots` and `Purge bots` delete the bot guilds together with the bots,
also when a player joined one. A guild of a player only loses its recruited bots.

### Playing soccer

The arena has a soccer field, which the game uses for matches between two guilds.
With a chat command, every player can play there against the bots, without a guild:

- **`/soccer`** puts together two teams of five players and brings everybody to the
  field. `/soccer 1` to `/soccer 11` choose another size.
- **`/soccer off`** ends the match.

The party of the player always plays in the own team. The other places are filled
with bots of a similar level (in steps of 30), and among those with the ones closest
to the player. The own team comes from the ally camp, the opponents from the enemy
camp, if possible from one guild, because the client gives its members a cloak in the
color of the team. Without the bot guilds, the teams are mixed. Bots which are in a
guild war, in an event, at the market or in a party with another player stay out of it.

The ball flies two tiles away from the player who attacks it, three with a skill, and
bounces off the walls. The player's team is the red one and shoots at the right goal,
the one with the higher y coordinates. The bots go for the ball with one to three
players per team, the others support them, and from three players on, one bot guards
the goal.

The bots kick with a skill if they have a suitable one, from up to six tiles away. It
has to have a clear direction: a skill which is aimed at one target, shoots in a line
(like Aqua Beam, Triple Shot or Penetration), or belongs to the close combat (like
Twisting Slash). Evil Spirit and others which hit everything in a wide area aren't
used, because nobody knows where the ball ends up.

Both teams are opponents like in a guild war, so they may attack each other. The bots
do that now and then, every two to four seconds, when an opponent is close to the ball
or right next to them. Defeated players respawn on the field, and only goals count.

The first team with five goals wins, or the better one after five minutes. On a draw
the next goal decides, for at most two more minutes. The match is cancelled when no
human player was on the field for 30 seconds. Afterwards everybody returns to where
they were before. There is one field per game server, so only one match at a time.

### Besieging the castle

With a chat command, every player can fight a castle siege against the bots at any time,
without a registration, signs of lord, or a minimum level or guild size. A player who isn't
a guild master becomes the one of the ally camp by it, like with `/leader`.

- **`/siege`** — the alliance of the player attacks, the enemy camp owns and defends the
  castle.
- **`/siege defend`** — the other way round.
- **`/siege status`** — the remaining time, the number of bots per side, the health of the
  gates per line, and who holds the switches and the crown.
- **`/siege stop`** — ends it without a winner. Only the player who started it, and game
  masters can do that.

The player and the bots of both alliances are brought to the castle at once, up to 50
attackers and 30 defenders, the strongest first. A player who defends gets as many allies as
opponents, so it's 50 against 50 then. After three minutes of preparation the battle
begins. It takes at most 30 minutes, and ends earlier when the attackers take the castle.

The attackers have to break one gate of each of the three lines, then the portal behind
the last one leads into the hall with the crown. All bots attack the same gate: the one
which is damaged already, otherwise the closest one to the player. In the hall, two of them
stand on the switches, and others replace them when they die. The crown is left to the
player for one minute after the attackers held both switches the first time; if no player
takes it, a bot does. The time at the crown adds up, so it isn't lost when somebody dies
there. Bots which just fight beside it don't seal it.

The defenders who hit from a distance, like elves and wizards, stand right behind the first
line which isn't broken, because they are the only ones who reach the attackers over a closed
gate. The others wait in the second row, or guard the next lines and the hall. When they die,
they return to the line under attack.

Both sides, including the players, respawn at similar distances to the gate under attack:
about 30 steps for the attackers and 20 for the defenders, so nobody is back in the fight at
once. When the last gate is broken, the attackers respawn behind it, about 30 steps from the
portal to the hall, and the defenders in front of it, about 50 steps away. From then on, the
bots of both sides hurry into the hall: they strike those whom they pass, but don't stop for
them. The weekly siege keeps the fixed respawn areas of the game.

The bots return to where they were afterwards. It's cancelled when no player was at the
castle for three minutes. The winner owns the castle until the next siege, and also defends
it in the next weekly one. Everything else belongs to the weekly siege and stays like it was:
its schedule, registrations, marks, and the state and upgrades of the gates and statues.
Nobody gets the reward of the weekly siege for it, and nothing is stored as long as the
battle isn't decided, so a restart of the server just cancels it.

The command also works while the weekly siege is prepared or fought, as long as no guild
attacks there: without attackers, the weekly siege can't be decided, so it's just interrupted
and goes on afterwards. When a guild registered for it, the command isn't available until the
weekly siege is over.

The settings are part of the *Bots* feature plugin: `Siege: attacking bots`, `Siege:
defending bots`, `Siege: guards of the crown`, `Siege: minutes of preparation`, `Siege:
minutes of battle`, `Siege: health of the gates (%)` and `Siege: ends when the castle is
taken`.

### Switching PvP

The feature plugin *PvP switch* and its chat command let every player decide
whether players and bots can hurt each other in the open world. It's independent
of the bots, and on by default, which means the usual rules of the game.

- **`/pvp off`** — no player or bot can damage another one, neither by a direct
  hit nor by area skills, summoned monsters, pets, poison or reflected damage.
  Bots don't look for such fights then.
- **`/pvp on`** — the usual rules apply again.
- **`/pvp`** — shows the current state.

It's applied at once for the whole game server, announced to all players, and
stored in the configuration of the plugin, so it survives a restart. Monsters are
not affected. Guild wars, battle soccer, duels, mini games in which players fight
each other and the battle of the castle siege stay possible.

With the setting *Allies protected* (off by default), the members of a party, a
guild or an alliance can't hurt each other even while PvP is on, so that a hit
which goes astray does no harm. A change of an alliance counts after five seconds
at the latest. Independent of it, a bot never strikes a member of its own party.

To reserve the switch to game masters, deactivate the plugin *PvP chat command* and
use the configuration.

### Talking

With the separate *Bot chat* plugin (off by default), bots say a line now and
then. The lines come from the plugin's configuration, one list per situation
(event lines, greetings, whisper replies, …); there is no language model. A bot
only talks about what it could actually do:

| Situation | Where | Who says it |
|---|---|---|
| A Blood Castle, Devil Square or Chaos Castle entrance opened | `/post`, then it waits for players | a bot which meets that event's entry requirements — the same check that lets it follow a leader in |
| A Blood Castle, Devil Square or Chaos Castle entrance opened | normal chat in town, no `/post` ("bc open, anyone going?") | the nearest bot which meets the entry requirements, once per town where a player stands - 50 % chance |
| An invasion (White Wizard, Golden, Red Dragon) started | `/post` | a bot which may warp to the invaded map |
| A level milestone (every 50 levels by default) | normal chat, players nearby | the bot which reached it |
| A player entered the game (not after a warp) | normal chat, `{player}` | the nearest bot which sees the player — once per player in 30 minutes |
| A player leveled up or made a reset | normal chat, "gz", `{player}`, `{level}`, `{resets}` | the nearest bot which sees the player — 30 % chance, once per player in 10 minutes |
| A player's kill dropped an excellent or ancient item | normal chat ("nice drop!"), `{item}` | the nearest bot - 50 % chance |
| The bot put on the new wings it earned at a level milestone | normal chat ("finally, my wings!"), `{wings}` | the bot, while a player sees it - 50 % chance; at a level milestone, instead of the level comment |
| A player put on wings | normal chat ("nice wings!"), `{player}`, `{wings}` | the nearest bot which sees the player - 50 % chance, once per player and pair until the server restarts |
| A golden monster, the Red Dragon or the White Wizard appeared near a bot | normal chat ("Golden Goblin here!"), `{monster}` | the nearest bot, while a player sees it - once per map and monster in two minutes |
| A player the bot was in a party with before enters the game or invites it again | normal / party chat ("good to see you again"), `{player}` | the bot - it remembers its party companions until the server restarts, and a companion nearby greets first |
| The bot accepted a player's party invitation | party chat, `{player}` | the bot |
| An event the bot went through with a player's party ended | party chat, `{event}` | one bot per party |
| The bot bought something in town while it is in a player's party | party chat ("just bought {items}"), `{items}` - the first three with their level | the bot - 70 % chance |
| A player killed the bot (outside of an event) | normal chat, `{player}`, before it respawns — a different line when the same player kills it again | the bot |
| A player mentioned the bot's name in the normal chat next to it | normal chat, the same lines as whisper replies | the bot |
| A player wrote in the party chat (`~`) | party chat, the same lines as whisper replies | the bot whose name is in the message; without a name, one bot of the party - only when a keyword matches |
| Now and then, advertising its goods (see Selling on the market) | normal chat, `{location}`, `{store}` | a bot behind its open store on the market or in a city which a player sees |
| A player whispered to a merchant what it sells ("what are you selling?", "za ile?"), or asked it by name in the normal chat | the same way back: a line of the *merchant whisper replies* which points to its store, `{store}` | a bot behind its open store on the market or in a city |
| A player stands near two bots (every 5 minutes per player) | normal chat: one bot says something, the other answers - or just in the party chat, see below | two bots close together, both in a town or both out hunting |
| A player asked the bot for a trade or challenged it to a duel | whisper, 70 % chance, `{player}` — the bot turns it down in any case (no trade window, no duels) | the bot |
| A player whispered to the bot | whisper back, after a few seconds — answering the whisper's keywords (see below) | the bot |

A bot which posts about an event does not stay out hunting where nobody
could find it. It goes to the meeting point and waits there until the entrance
closes: next to the Messenger of Archangel for Blood Castle, next to Charon for
Devil Square, and — since Chaos Castle is entered with the ticket alone — in the
safezone of its home town, which the post names (`{map}`). Waiting does not
make it decline party invitations; being invited is the point. A player who
invites it and enters the event takes it along like any party bot. If nobody
invites it, it goes back to hunting when the entrance closes. A bot does not
announce an event whose entrance closes in less than two minutes, and a bot
already in a party with a player does not look for company.

A player can also search party members among the bots with a post:
`/post party 300-350 bk dw`. A post with one of the party words (`party`, `pt`,
`grupa`, …) and a level — `300-350`, `300+`, `min 300` or just `300` — calls up
to five free bots of the game server whose level fits; class words (`dk`, `bk`,
`bm`, `dw`, `elf`, `mg`, `dl`, `sum`, `rf`, … — each meaning its whole class
line) narrow it down. Instead of a level the post may name an event with its
level — `/post party bc7`, `pt ds 5`, `party chaos castle 3` — and then only
bots which may enter that event answer: the event's own level bracket (the
lower one of the Magic Gladiator, Dark Lord, Rage Fighter and Summoner
included) and the master class requirement of the Blood Castle 8, as
configured for the event. Each of them whispers to the player, a few seconds
apart.
The same search posted again calls five others. The player whispers back to a
bot where to meet — `devias 215 40`, a warp of the warp list like
`devias3 227 227` or `losttower7`, a map name alone, or `here` for where the
player stands — and the bot warps there, walks up and waits five minutes for
the invitation. It enters through the warp from which the place is the
shortest walk, like a player would: the floors of the Lost Tower or the
Dungeon can't be walked between at all, and the walk from the town of Devias
to Devias3 takes long. A bot already standing on the map walks to the named
coordinates, even on a map without an entry in the warp list. A place it may
not go to (its level is too low for any warp leading there) it declines, and
the player may name another one while the offer lasts; a whisper without a
place gets asked again.
Map and warp names are recognized in every translation. The words, the number
of bots and the times are part of the configuration.

The conversations make a town feel lived in, like the townsfolk of a
role-playing game: "my potions are running low" — "the shop here sells them
cheap". Only when a human player stands near two bots which stand close
together do they talk — nobody else would hear it. Each conversation has a
place: `Town` (both bots in a safezone), `Hunting` (both outside of it, usually
fighting) or `Anywhere`. They are drawn without repetition until all of a place
were used, and each player hears about one every five minutes. The default
configuration comes with some 190 of them. A conversation may have a third
line - the first bot's riposte. A player who writes in the normal chat within
30 seconds after a conversation next to them gets an answer from one of the two
bots: a whisper reply when the message matches a keyword, otherwise "right?",
"haha, exactly" and the like.

With the setting *Conversations only in the party* (off by default), strangers
keep quiet: just the bots in the party of a player have conversations, in the
party chat, wherever they stand. A player without a party hears none, and the
first one comes one interval after joining a party. Such a player chimes in
through the party chat (`~`) or, next to one of the two bots, through the normal
chat. The other lines, like greetings and congratulations, stay as they are.

A whisper reply can carry `Keywords`, a comma-separated list of words or
phrases it answers (`how are you, how r u`). The bot picks among the replies
whose keyword matches the whisper — whole words, ignoring case and punctuation,
the longest match winning, so "hi, how are you?" gets an answer to the question
rather than a greeting. When nothing matches, it uses a reply without keywords.
The default lines cover greetings, "how are you", the level and class, where the
bot is, where to hunt, its wings, party, help, trade, thanks and goodbye.

Placeholders in a line are filled in when it is said: `{event}`, `{map}`,
`{level}`, `{class}`, `{player}` (whisper replies), `{partner}` (the other bot of
a conversation), `{wings}` (see below), and `{location}` — the map with the
bot's coordinates the way players write them, e.g. "Devias 215, 40", so a player
can find it with the mini map. The default "where are you?" replies use it. In
an event post, `{location}` is the meeting point; in an invasion post, just the
invaded map. Each line is a localized text, so
every player sees the translation of their own language, or the English text
when it has none. The default lines come with a Polish translation, and the default
keywords understand Polish whispers too.

`{wings}` names the bot's wings with their level, e.g. "Wings of Soul +9"; in a
comment on a player's wings, the player's. A bot without wings doesn't answer
"what wings do you have?" with an empty name: a whisper reply with `{wings}` is
swapped for one of the *answers without wings* ("no wings yet, saving up").

A bot answers a message in the language it is written in: a Polish whisper
gets a Polish answer, an English one an English answer, whatever the player's
account language. The *Message languages* list holds the typical words and
letters by which it tells them apart; a message which doesn't tell ("lol") is
answered in the player's own language. Everything else a bot says - greetings,
posts, conversations - follows the account language:

For the Polish lines to reach a Polish player, three things are needed:

1. **The player's language is set to `pl`** — the *Language Iso Code* of the
   player's account in the admin panel. The game client doesn't tell the server
   its language, and the `/language` command only offers the languages of the
   server messages.
2. **The server has the full culture data.** The Docker images install
   `icu-data-full`; with the English culture data alone (`icu-libs` on Alpine),
   the server doesn't know the `pl` culture and every player gets the English
   lines. A self-built image needs the package too.
3. **The admin panel shows a field for Polish**, to read and edit the
   translations. It shows the languages of its own user interface, every
   language a text already has a translation in, and the additional content
   languages of the `AdminPanel:ContentLanguages` setting — e.g. the environment
   variable `AdminPanel__ContentLanguages__0=pl`. Without the setting, the
   Polish default lines are still shown, but a new line gets no Polish field.

Every line and conversation has a `When`: `Anytime` (the default), `Morning`
(5–11 o'clock), `Day` (11–18), `Evening` (18–23) or `Night` (23–5), by the local
time of the server. A greeting may be "good morning" in the morning and "late
night grind?" at night.

A line can come with a `Gesture` - the emotes of the game client, like a player
typing `/hello`: the bot turns to the player and waves with a greeting or a
goodbye, claps with a "gz", cheers after an event, raises its fist when a
player killed it. The default lines have fitting gestures.

A bot answers like a typing player: it takes a moment to read, then a little
time per character, so a quick "np" comes at once and a whole sentence takes a
few seconds (at most twelve).

The bots don't drown out the players: while the players around a bot are busy
talking (three normal chat messages within 30 seconds, by default), it says
nothing unasked — no conversation, greeting, congratulation or comment. It
still answers a player who talks to it.

A game master can make a bot talk with `/botsay <bot> <text>` - for staged
scenes of an event, or to spark a conversation. The text is said as typed in
the normal chat, to the players who see the bot; only bots can be made to talk.

The limits keep a large population from flooding the chat. All bots of a game
server share one gap between two posts (`Minimum time between posts`, 3 minutes),
each opened event type or started invasion is announced at most once, and each
bot has its own cooldown for the normal chat and for whisper replies. The two
post chances are 30 % by default, so not every opened event or invasion gets a
post. Bots post only while the `/post` command is enabled on the server, and
their messages look exactly like a player's post.

### Talking with a language model

One bot in the party of a player can become its *AI teammate*: `/adopt [name]`. As long as the program
of the player which asks the language model - its *brain* - is running, this bot has its own words
instead of the prepared lines above.

- **It answers** what its player says to the party, whispers to it, or says within 12 tiles, unless the
  message names another bot. The others leave the answer to it.
- **It remembers** every line, together with milestones, deaths, rare drops and finished events, in the
  schema `teammate` of the database. With each question, the brain gets its notes, the latest lines, and
  older ones about the same topic.
- **It comments** on such events on its own, at most every 3 minutes, and starts a conversation when
  nobody said anything for 10 minutes. It stays silent while one of the two has less than 35 % health.
- **It can be convinced.** Its build, shield or second weapon, the way it chooses its armor, its favourite
  set and the excellent option of its jewelry otherwise follow from its name. These it can change, and it
  does so the next time it spends points or goes shopping. It only gets the options which exist for its
  class and level, and what it answers beyond that is ignored.

With `/adopt [name] [old friend]`, the bot is somebody whom the player knew: the brain returns what the player
wrote about this friend, and the bot has it in mind from the first word on.

Everything else stays the job of the bot, so a slow or missing brain never disturbs the game: after a
failure, the bot talks like the others for a minute. `/adopt` shows who the teammate is and whether the
brain can be reached, and `/adopt off` ends it, without forgetting anything. The plugin *AI teammate*
has the address of the brain, the intervals, and the personality. The page
[AI friends](../admin-panel/ai-friends.md) shows what they remember, and exports, imports and deletes them.

The server never gets a key for the language model. How to write a brain is described in the
[Readme of the project TeammateBrain](https://github.com/MUnique/OpenMU/blob/master/src/TeammateBrain/Readme.md).

### Keeping itself alive

The engine's attribute system is not thread-safe, and a lost race can corrupt a
character's attribute graph for good. A bot which hits it stops playing and
throws on every following tick. Rather than leave it lying there, a bot counts
the ticks which fail in a row and, after twenty of them, has itself restarted: a
fresh login rebuilds the attribute graph and heals it — the same thing a player
would do. A single failing tick is skipped, as before.

## What it costs

Measured on a 12-core host, as a rough guide for capacity planning:

| Population | CPU | Memory |
| --- | --- | --- |
| 250 bots | ~0.35 core | ~760 MB |
| 1100 bots | ~1.7 cores | ~1.2 GiB |

Generating a fresh population costs about a second per account (the password
hash dominates); starting an existing one of 1100 bots takes some 15 seconds.

## Known limitations

- **The engine's races are hit more often.** Neither `MagicEffectsList` nor
  `ComposableAttribute` is thread-safe, and a thousand bots run into them more
  often than human players do: a few caught exceptions per minute. A bot whose
  attribute graph gets corrupted restarts itself (see above); a real fix belongs
  into the engine, not into the bots.
- **Master skills which cost ten points at once are never learned.** A bot
  invests every point as it earns it, so it never holds ten of them, and the
  branches of the tree behind such a skill stay untouched.
- **The Summoner's enemy debuffs (Sleep, Weakness, Innovation) are unused.**
  Deliberate: they would be cast through the buff rotation, which would have the
  bot put itself to sleep. A cast-on-enemy path in the combat handler would be
  needed.
- **Bots never buy equipment.** They wear what they find, so their gear lags
  behind their level, and a bot at the maximum level is weaker than a player of
  the same level would be. It is the reason a mastered bot needs a stretched hit
  budget to reach the monsters which pay master experience at all. Letting bots
  spend their money on gear would close the loop; they earn plenty of it.
- **Bots do no quests and do not trade with players.** Deliberate scope. The
  quests which matter for progression (the class changes) are performed
  directly, and trading would be an abuse surface.
- **Adding a game server to a running deployment does not spread the bots onto
  it before a restart.** Deliberate: moving a bot between two running servers
  would animate one account from two persistence contexts, which corrupts the
  character.
- **A guild which was removed from the alliance comes back.** As long as `Allies
  join the player's alliance` is on, the ally camp joins again within seconds.
- **The client names only one enemy guild in a war.** The members of the other
  guilds of the enemy camp appear as rivals because of the hostility.
- **Populations generated before buffer-planned parties hold too few
  buffers.** Parties need one buffer each and refuse to form without one,
  so an old population mostly hunts solo. Set `Reset bots` to regenerate
  with the planned buffer count; the server log warns at startup while
  buffers are short.

## Enabling it on a server

1. Enable the *Bots* plugin on the [Plugins page](../admin-panel/plugins.md)
   and set the number of accounts. Each account animates up to five characters,
   so 50 accounts × 5 = 250 bots.
2. Check that the population fits. The bots of a game server may occupy
   `Bot capacity %` of its player limit — with the default of 60 %, a server for
   1000 players hosts up to 600 bots. What does not fit stays offline, and the
   plugin says so in the [log](../admin-panel/logs-and-monitoring.md): raise the
   player limit, raise the share, or add a game server, over which the
   population then spreads by itself.
3. Restart the server — or use *Reload configuration and restart all game
   servers* on the [Servers page](../admin-panel/servers.md). The population is
   generated on the first start and reloaded afterwards.
4. To build a fresh population, set `Reset bots`: it deletes the old one,
   generates a new one, and clears the flag again.
5. To stop the bots without losing them, uncheck `Enabled`: they log out within
   a few seconds and nothing is deleted, so checking it again brings the same
   characters back. To get rid of them for good, set `Purge bots` — it deletes
   every bot account with its characters, items and storages, and leaves the
   feature switched off.
