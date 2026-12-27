# C4 F3 60 - PlayerEquipmentExtended (by server)

## Is sent when

The player asked for the equipment of another player with a chat command, when the client is the open source client.

## Causes the following actions on the client side

The client shows the equipped items of the other player in a window.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC4  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF3  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x60  | Packet header - sub packet type identifier |
| 5 | 10 | String |  | CharacterName |
| 15 | 2 | ShortLittleEndian |  | Level; The level of the character including its master level. |
| 17 | 1 | Byte |  | ItemCount |
| 18 | StoredItem.Length * ItemCount | Array of StoredItem |  | Items |

### StoredItem Structure

The structure for a stored item, e.g. in the inventory or vault.

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 | Byte |  | ItemSlot |
| 1 |  | Binary |  | ItemData |