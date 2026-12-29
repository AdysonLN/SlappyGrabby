# Windows, commands and keys

Everything a player sees and presses that isn't in the world itself: the main window, the settings, the Quick Bar, questions, notes, commands and keys. All of it is drawn with ImGui in the windows' part of the frame. None of it holds a rule of a feature: a button calls the feature, and shows what the feature says about itself.

The frame and the settings store are in [core.md](core.md), the permissions behind the questions in [pairs.md](pairs.md), and what a feature does when its button is pressed in [body.md](body.md), [people.md](people.md), [props-and-phone.md](props-and-phone.md) and [dps.md](dps.md).

```mermaid
flowchart TD
    Cmd["SlashCommands"] --> Feature["a feature"]
    Keys["Keys, CommandKeys"] --> Feature
    Main["SettingsWindow: main window"] --> Tiles["MainTiles"]
    Quick["Quick Bar"] --> Tiles
    Tiles --> Feature
    Main --> Now["RightNow"] --> Feature
    Options["OptionsWindow"] --> Settings["Settings, saved"]
    Settings --> Feature
```

## How windows are drawn

`Plugin.cs` has two of Dalamud's window systems:

| System | What is in it | When it is drawn |
| --- | --- | --- |
| `windows` | All windows for players | Step "windows", not while the game's own interface is hidden |
| `devWindows` | `DevWindow`, `PerfWindowView` | Step "dev windows", always |

The plugin tells Dalamud not to stop its drawing in GPose, in cutscenes or with a hidden interface, because grabbing goes on there. Therefore the step "windows" decides itself. **Whatever you draw outside of the two systems has to ask for itself** whether it should be seen with the interface hidden.

Each window is a class of its own: a subclass of Dalamud's `Window`, or of `ZoomWindow`, which gives small windows their usual look, or of `CharacterListWindow` for windows with a list on one side. A window takes the classes it shows in its constructor. **No window takes `Plugin`.**

What to know before drawing:

- **The part of a title after `###` never changes.** ImGui keeps position and size under it.
- `UiScale` (`WindowScale` in `ZoomWindow.cs`) is the size of everything drawn now. Multiply your own sizes by it. Whoever changes it with `SetZoom` puts the old value back in a `finally`, since a later window would otherwise be drawn in the wrong size.
- `Look` holds the colours and the common parts: `ActionButton`, `ToolButton`, `CardBack`. `Toggles` (`UiToggle.cs`) draws switches, `PluginTip` tooltips, `SharpFonts` text and icons that stay sharp when enlarged.
- What is pushed must be popped, also when something throws. `UiTidy` closes what a step has left open and names it in the log, so one broken window doesn't tear the others. That is a net: a step it has to clean up after is a bug.
- **Drawing decides nothing that must go on.** A window that is closed isn't drawn, so nothing may depend on its `Draw`.

A window that isn't in either system is drawn by a step of its own: the Quick Bar, the consent question, the phone's screen, bubbles, notes and handles.

## The main window

`SettingsWindow` is the frame and `MainPanel` its content. The panel is made when it is first drawn. It consists of sections, `MainSection`:

| Section | What it shows |
| --- | --- |
| `Toolbar` | The switch, links to other windows |
| `RightNow` | What goes on now, each with a way to end it, and STOP ALL |
| `Together`, `Fun` | Tiles |
| `Dps` | DPS with the target |
| `Sync` | The connection and the pairs (`PairListView`) |

Their order is the player's: `MainLayout` holds the rules of moving them and what a valid order is, and `Settings.SectionOrder` keeps it. If `MainLayout.Valid` finds a section missing or twice in the saved order, the usual order takes its place. So a new section appears for everyone, and those who had moved theirs have to do it again.

Above the sections `MainPanel` shows notices: a part of the frame that is resting, a problem with the render hook, a crash the last time, drawing that is turned off. Whatever switches itself off tells the player here.

### Tiles

A tile is a button for one thing you can do. `MainTiles` is the list of them. A `Tile` has an id, an icon, a label, the command it stands for (`Verb`), the row of its key, and functions: `IsOn` (is it going on), `Do` (press), `State` (is it waiting for an answer, does it need a target).

The main window and the Quick Bar each have their own `MainTiles`, made by one method in `Plugin.cs`, because they refresh at different times. So **a tile keeps no state**: it asks the feature.

### What goes on now

`RightNow` lists what is going on: hands, kisses, carrying, leashes, toys. Each row has a button that ends just that. `InteractionStop` is STOP ALL: it lets go of everything (`LetGoOfAll`, see [core.md](core.md)), ends permissions given for once, puts phone and props away, and lowers your sign.

**Whatever goes on for longer has a row in `RightNow` and a line in `letGo`.** A player who can't see what holds them, or can't stop it, has no way out but turning the plugin off.

## The settings

`OptionsWindow` is a browser over a catalogue. It is one class in several files:

| File | What it holds |
| --- | --- |
| `SettingsCatalog.cs` | `Page` and `Pages`, the record `Option`, and `Catalog`: every setting there is |
| `SettingsBrowser.cs` | Pages, search, favourites |
| `SettingsControls.cs` | How each `Control` is drawn, and what resetting does |
| `SettingsOverview.cs` | The start page |
| `PluginLinks.cs` | The Dependencies page, beside the class that knows other plugins |

An `Option` describes itself: page, group, id, title, description, words for the search, how it is read and written, the kind of control, its limits. The browser draws from that, so searching, favourites, the mark for changed options and resetting work for every option without more code.

- `Requires` returns why an option can't be used now, or null. The option stays visible and grey, with the reason. Prefer that to hiding it.
- `Shown` hides an option that has no meaning at all at the moment.
- `Warning` is a line under an option that has consequences.
- The default is what a fresh `Settings` has. **Never write the default into the catalogue as well.**
- `Id` is kept in `Settings.FavoriteSettings`. **Never change it.**

Changes take effect at once. `FlushChanges` saves them, and tells the support log what was changed, when the mouse button is let go of or the window closes, not at every step of a slider.

A page that can't be a list of options is a class of its own, shown with `Control.Editor`: `DpsPages`, `DpsSpotPage`, `DpsShaftPage`, `DpsPosePage`, `UndressPage`, `StatsPage`, `HonorificPage`. In GPose the DPS pages edit the settings of the chosen actor. They get those from `ActorSettings` ([core.md](core.md)).

### How to add a setting

1. Add a public field with its default to `Settings`. The name is saved, so it is final. A comment says what it means and in which unit.
2. Add a row to `Catalog` in `SettingsCatalog.cs`, on the page and in the group where a player would look: `Toggle(…)` for a switch, `Permission(…)` for a permission, `Binding(…)` for a key, or `new(…)` with a `Control.Slider` or `Control.Choice` and its limits. Give it search words a player would use.
3. If it only works together with another one, say so in `Requires`.
4. If it is 18+, set `Nsfw: true` and add it to the list in `tests/AdultOptions/Program.cs`.
5. If it belongs to a DPS preset or to an actor in GPose, add it there. If to neither, write its name into `tests/Contracts/neither.txt`. The suite asks for one or the other, so that no setting is forgotten.
6. If support should see it, add it to `SupportSettings`. Never add one with text a player has written.
7. Read it where it is used, in a class that takes `Settings`. Read it each time; don't copy it into a field, or a change takes effect only after a restart.
8. Write the list of names with `dotnet run --project tests/Contracts -- settings`, and look at the difference.
9. Run Contracts, SettingsStore, AdultOptions and SupportLog.

If pairs have to know of it, go on with "How to add a word to the state" in [pairs.md](pairs.md).

### Minigame keyboard layout

Under Interface, Game interface, Auto checks the game's active Windows layout on input ticks.
`GameKeyboard` recognises AZERTY by the Z, Q and A keys in the US W, A and Q positions.
Other layouts use QWERTY. Either layout can be forced locally.
`RaceKeys` shares its selection with `RaceHud` for steering, item slots and hints.
In Auto on QWERTY the game's walking bindings still drive when available.
During a knockdown or stagger, `Fight` blocks the selected forward key along with the other movement keys.

## The 18+ switch

`AdultOptions.AdultShown` answers whether 18+ options are shown (`Settings.ShowNsfwOptions`). It is only about what is in sight:

- **Only what draws a window, a menu or a tooltip asks it, and `Consents`.** Nothing that acts, sends or poses does. What goes on, what is saved, what is sent to pairs and what is posed are the same with it on or off.
- Never hidden: permissions, open questions, stop buttons, the switch for DPS, and the switch itself. Somebody must always be able to refuse and to stop.
- Commands and keys go on working.
- `Consents` refuses DPS and undressing while it is off, since asking would show them.

The suite AdultOptions has two lists written by hand, what is hidden and what never may be, and compares them with the catalogue. It also checks that nothing sent or read depends on the switch.

## The Quick Bar

A few slots on the screen, each an action for which one would otherwise open a window.

```mermaid
flowchart LR
    S["QuickBarSettings: ids"] --> B["QuickBar"]
    B --> V["QuickBarView: on the screen"]
    B --> W["QuickBarWindow, QuickPickWindow"]
    C["QuickCatalog"] --> V
    C --> W
    T["QuickTiles, QuickProps, QuickSigns, QuickFaces, QuickDps"] --> C
```

- A slot is saved as an id such as `main:kiss` and nothing else. **An id never changes**, because it is on somebody's bar. An id nobody knows stays where it is: it may belong to a newer version, or to a favourite that comes back.
- `QuickCatalog` asks its groups, the `QuickSource`s, who an id belongs to. Each turns what its feature has into `QuickAction`s: what it is called, how it is now (`QuickNow`), what a click does.
- `QuickGlance` looks at how things are only a few times a second, and at once after a click. Dear questions go there, not into the drawing.
- `QuickBarView` is drawn after the windows, so that something dragged out of one can be dropped on the bar.
- An action whose id has a player's own text in it sets `LogName`, so that this text doesn't get into the log.
- The bar hides itself where it would be in the way: in GPose, cutscenes, PvP matches, with the interface hidden, and in combat unless that is set.

A new tile, prop, sign or face is on offer without more work. The suite Contracts has the list of all ids (`tests/Contracts/quickbar.txt`): add a line for a new one.

### How to add a tile

1. Add a `Verb` and its command first (see below). A tile shows its command in the tooltip.
2. Add a `Tile` to the list in the constructor of `MainTiles`, in its `Group`. Its id is short and final. Give `IsOn` and `Do` from the feature's class, and `State` if a pair is asked first or a target is needed.
3. If `MainTiles` doesn't know the feature yet, add it to the constructor and to `MakeTiles` in `Plugin.cs`.
4. Give it a row in `RightNow` and a `letGo.Add` line if it goes on for longer.
5. Add its line to `tests/Contracts/quickbar.txt`, in its place.
6. Run Contracts, and AdultOptions if it is 18+.

A group of actions that aren't tiles, for instance a new kind of prop, gets its own `QuickSource` and is added to the `QuickCatalog` in `Plugin.cs`.

## How to add a window

1. Write a class `<Name>Window` that extends `ZoomWindow`, or `CharacterListWindow` for a list with details. Its title ends in `###` and an id that no other window has.
2. Let it take the feature's class and `Settings`, and an `Action` for saving. If it needs a rule, put the rule into the feature.
3. Make it in the windows' section of the constructor in `Plugin.cs`, and add it with `windows.AddWindow(…)`. Nothing is needed for unloading: the row "windows" removes them all.
4. Open it from somewhere: a tile, a command (add it to `SlashCommands.Windows`), or a button in another window.
5. Give it an entry in the settings or a tooltip that says what it is for.
6. Open and close it in the game, at another size and with another font size of Dalamud. No suite sees a window. Run Structure, for its layer.

For developers only, write a page for the `DevPanel` instead: a class such as `LeashDevPage` in `<Feature>Dev.cs`, and a tab in `DevPanel.Draw`.

## Questions, notes and bubbles

- **Consent.** `ConsentPrompt` belongs to `Consents` and is described in [pairs.md](pairs.md). No feature draws a question to the player about a pair by itself, because only one may be open at a time.
- **Notes on modes.** `StatusNotes` shows modes that change what a click does, such as the hand lock: on the screen, as a notification or in the game's info bar. A mode is a `StatusNotes.ModeNote`, listed in `Plugin.cs`. A mode without a note confuses: clicks behave differently and nobody sees why.
- **The game's info bar.** `ServerInfoBar` shows how many pairs are near, and `NearbyPairs` lists them.
- **A status over your head.** `CharacterStatus` and `StatusWindow`.
- **Bubbles.** `PropBubbles` are the round buttons at a prop in the hand, drawn in the world's place but on the screen. `PassedOutBubble` is the one over somebody passed out.
- **Handles.** Sign handles, elbow, foot and toy handles are drawn by the features. They share the mouse through `MouseOwner`.

### Who has the mouse

`MouseOwner` gives a handle to one feature at a time, or one for each hand's button. Call `TryTake` or `TryTakeByHand` before a drag, and `End` when it is over. If the owner isn't drawn any more, releasing the button ends it. `BlockGrab` keeps the click that closed something from also grabbing somebody. **Never start a drag without `MouseOwner`**, because two handles under one mouse would both move.

## The phone's screen

`PhoneToolbar` draws the phone's bar and what lies over the picture: buttons, the captions, the frame. It is a step of its own, "phone screen", so it is there while the other windows are hidden. If it throws, the step's cleanup puts the phone away, since a phone without its buttons can't be put away by hand. Its keys and dragging are in `PhoneControls`. The phone itself, its camera and its poses are in [props-and-phone.md](props-and-phone.md).

## Commands

`CommandTable` is the list of everything that can follow `/slappy`, and `SlashCommands` carries it out. The plugin answers to a few other names too.

A row in `Rows` has a `Verb`, its spellings, a `Form` (whether something may, must or can't follow) and a `Gate` (`Anyone`, `Dev`, `Tuning`). **The first row that fits wins**, so a row with a longer spelling stands above a shorter one that would swallow it. The first spelling of a row is what tiles show (`CommandTable.Text`).

`SlashCommands.OnCommand` has a `case` for each `Verb`. It only passes the call on: to the feature, or to `NamedCommands`, `SwitchCommands`, `BodyCommands`, `DpsCommands` or `LeashCommands` where a command has words of its own to understand. `Verb.Toys` and `Verb.Dps` pass on to the next row when they don't know the rest.

What a player types may contain names. The log therefore gets only the first word, and only if the table knows it (`CommandWords`).

`DevKey` decides whether developers' commands are there. `IsDev` checks a key that was entered, `TuningAllowed` is also true in a Debug build.

### How to add a command

1. Add a `Verb`, and a row to `Rows` in `CommandTable.cs`, above any row that would take its text.
2. Add the `case` in `SlashCommands.OnCommand`, with one call. Answer the player with `Say`, which can be switched off, or with `Chat.Print` if the answer is the whole purpose.
3. Mention it in the `HelpMessage` in `SlashCommands.Listen` if players should know it.
4. Run SupportLog, which checks what of a command may be logged, and Contracts if a tile shows it.

## Keys

`KeyList` lists the shortcuts and `Keys` answers whether one is pressed. A shortcut is one number that holds a key and its modifiers.

- `Pressed(row)` is true once for each press. **Only one place may ask for each row**, since the first one uses the press up. It has to ask in every frame, also when it can't do anything, or a key held since then would count as a new press later.
- `Down(…)` and `KeyOn(…)` say whether a key is held, or switched on where the player prefers that.
- Both say no while the player types (`Typing`), sets a key (`Capturing`), or has shortcuts turned off for the present situation (`KeysAllowedNow`). Ask `Keys` and never the game's or ImGui's key state, or your key fires in the chat.
- If two shortcuts fit, the one with more modifiers wins: Ctrl+K doesn't also press K.
- The step "combo keys" keeps a combination from the game while it is held, so that the game doesn't act on it as well.
- `Claim` gives a modifier to the phone's aim key while the phone is out, so that nothing else happens on it.
- The key that stops all toys is asked with `PanicKeyDown`, which ignores all of the above. While typing it counts only if it is a key that types nothing (`StopsWhileTyping`).

`CommandKeys` carries out the shortcuts that do the same as a command. `KeyBindings` draws the button that sets one and `Keys.UpdateKeyCapture` listens for it. `KeyConditions` are the situations in which shortcuts are off.

### How to add a shortcut

1. Add an `int` field to `Settings`, with 0 for none.
2. Add a `Row` to `KeyList` with the next free number, and add it to `rows`. The numbers run without a gap and are never given to something else.
3. Add `Binding(KeyList.…, …)` to the settings' Keybinds page in `SettingsCatalog.cs`. Mark it `Nsfw` if it is.
4. Ask for it at one place: in `Keys.ReadCommands` and `CommandKeys.Update` if it does what a command does, otherwise with `keys.Pressed(KeyList.…)` in the feature's step.
5. Give the row to the feature's tile, so that its tooltip shows the key.
6. Run Contracts, ToyStrokes (which holds the shortcuts' behaviour), AdultOptions and SupportLog.

## Which suite holds what

| Suite | What it holds |
| --- | --- |
| AdultOptions | What the 18+ switch hides and what it never may |
| Contracts | Names of settings, presets, ids on the Quick Bar |
| SettingsStore | Saving and reading |
| SupportLog | What of settings and commands may be told |
| ToyStrokes | Shortcuts: presses, combinations, typing |
| Statuses | The status over a head |
| Garbage | What the windows' steps allocate when nothing is open |

How a window looks is held by no suite. Look at it in the game.
