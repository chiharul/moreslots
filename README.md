# moreslots

More hotbar slots, and a keybind for every slot. **Client-side**: only you need it, the host and other players don't.

## Install

1. Install with a mod manager (Gale, r2modman, Thunderstore Mod Manager). BepInEx is installed for you.
2. Start R.E.P.O. from the mod manager.

Manual install: put `moreslots.dll` in `BepInEx/plugins/`.

## How to use

### Open the menu

Load into a level and press **F8**. The moreslots menu opens, and your movement and camera pause while it's open.

### Choose how many slots you have

1. Next to **Slots**, click `-` or `+`. You can have 3 to 10 slots.
2. The new number of slots appears **when the next level loads**.

### Set a keybind

1. Under **Keybinds**, find the slot you want, for example **Slot 4**.
2. Click the button next to it. It changes to **Press a key...**
3. Press the key you want on your keyboard, for example `Q`. That's the slot's key now.
   - Middle and side mouse buttons work too.
4. The slot on your hotbar now shows that key.

### Unassign a slot

1. Click the slot's button so it shows **Press a key...**
2. Press **Esc**. The slot is now **Unassigned** and shows `-` on the hotbar.

### Good to know

- A key can only be on one slot. If you bind a key that another slot already uses, the other slot loses it.
- **Reset keybinds** puts every slot back to the defaults.
- Press **Esc** or **Close** to shut the menu. Press **F8** to open it again.

### Use the slots

Same as the normal hotbar: hold an item and press a slot's key to put it in that slot. Press the key again to take it back out.

## Defaults

- 5 slots.
- Slots 1–4 on keys 1–4. The other slots start unassigned, because 5–0 are the game's expression keys.
- Controllers keep the game's own buttons for the first three slots.

## Config

Settings are saved in `BepInEx/config/chiharul.moreslots.cfg`. You can also edit them in Gale or REPOConfig.

| Setting | Default | What it does |
| --- | --- | --- |
| Slots | 5 | Number of hotbar slots (3–10) |
| Menu Key | F8 | Key that opens the moreslots menu |
| Slot 1 … Slot 10 | 1–4, rest empty | Keybind per slot, e.g. `<Keyboard>/q`. Empty = unassigned |

## Multiplayer

Works as a client in lobbies where the host doesn't have the mod. The host and other players see your items equipped as normal.

## Notes

- The game only remembers three slots between levels. Items in slot 4 and up don't return to your hands on their own, so pick them up again in the truck.
- Don't use it together with another extra-slots mod (for example ExtraSlots). Both would add slots and handle the keys.
- Works alongside R.E.P.O Fixes+.

## Source code

https://github.com/chiharul/moreslots

## Building

Needs the .NET SDK and R.E.P.O. with BepInEx (installed through Gale).

```
dotnet build -c Release
```

Paths to the game and BepInEx are set at the top of `moreslots.csproj` (`GameDir`, `BepInExDir`). Change them if yours are somewhere else.
The built DLL is `bin/Release/netstandard2.1/moreslots.dll`. The Thunderstore package is the files in `package/` plus that DLL, zipped.
