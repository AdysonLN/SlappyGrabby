# The classes

What there is, and where. Written by `dotnet run --project tests/Structure -- map`, never by hand: the layer is from `tests/Structure/layers.txt`, the line on what a class is for from the comment above it. The suite `Structure` fails when this page is out of date. Has a merge a conflict here, take either side and write it anew.

A class names only what is in its own layer or in a lower one. Within a layer they stand by the first word of their file's name; `Rp...` and `Prop...` are both about props.

## 1 Base

### Board

| Class | File | What it is for |
|---|---|---|
| `BoardEnd` | `BoardRules.cs` | How it ended. |
| `BoardGame` | `BoardGame.cs` | A game of chess or checkers as everybody at the board knows it: who sits there, the moves so far, the clocks, how it ended. |
| `BoardKeeper` | `BoardGame.cs` | Whoever put the board up runs its game: takes what the two at it would like, and allows what the rules do. |
| `BoardKind` | `BoardRules.cs` | What's played on a board. |
| `BoardMove` | `BoardRules.cs` | One move as it's seen: from where over what squares to where; what it takes; what it turns into; the rook that goes with a king. |
| `BoardNoise` | `BoardScene.cs` | What's heard of a board. |
| `BoardRules` | `BoardRules.cs` | A game on 64 squares, by its rules. |
| `BoardScene` | `BoardScene.cs` | What's seen on a board: every piece where it stands, on its way in somebody's hand, or put aside. |
| `BoardSeat` | `BoardGame.cs` | Chess or checkers between two: who sits there, what they play for, every move made. |
| `BoardWish` | `BoardGame.cs` | What somebody at a board says to it, all of it every time: where they sit, what they'd like. |
| `CheckMove` | `BoardRules.cs` | A move at checkers while they're being looked for: the squares it goes over, what it takes. |
| `CheckSpot` | `BoardRules.cs` | A checkers position: whose turn it is, theirs, which of them are kings. |
| `Checkers` | `BoardRules.cs` | Checkers, on the dark squares. |
| `Chess` | `BoardRules.cs` | Chess, all of it: castling, en passant, a pawn at the far end, mate and stalemate; drawn after three times the same, fifty moves without a pawn or anything taken ... |
| `ChessSpot` | `BoardRules.cs` | A chess position to work with fast: ten wide, twelve high, so what's off the board is found by looking. |

### Card

| Class | File | What it is for |
|---|---|---|
| `CardAct` | `CardGame.cs` | What somebody at a table did last. |
| `CardBankKeeps` | `CardCare.cs` | What only whoever's bank it is knows of a round: with it they can go on where it stopped. |
| `CardCare` | `CardCare.cs` | What's told with a table beside its game: who keeps it now, who would next, who's being waited for. |
| `CardCurve` | `CardCurve.cs` | Poker cards nobody can look at: not the dealer, not whoever's plugin runs the table, not somebody who changed theirs. |
| `CardDebt` | `CardGame.cs` | Somebody owes somebody. |
| `CardDebts` | `CardGame.cs` | Who owes whom at a table. |
| `CardFrame` | `CardFrame.cs` | A table's own axes, in the world: metres over its cloth, as they are at a table of the usual size. |
| `CardGame` | `CardGame.cs` | A card table's game as everybody at it knows it: the places, the cards, the chips, whose turn it is. |
| `CardHeard` | `CardKeeper.cs` | The table's line, taken apart again. |
| `CardHolder` | `CardHolder.cs` | A player's side of one pack: works out what's theirs to do, and gives a key only where the game says that card's to be seen. |
| `CardKeeper` | `CardKeeper.cs` | Whoever put the table up runs its game: what everybody wants, whether it's allowed, the time each has. |
| `CardKind` | `CardGame.cs` | A card table's game as everybody sees it: who sits where, with how much, what's been bet, what lies open, whose turn it is, who owes whom. |
| `CardLetters` | `CardLetters.cs` | The table's game as one line of letters, and read back: a pair's plugin takes it as it is, or leaves it. |
| `CardLocks` | `CardLocks.cs` | What one player does for one hand's cards: their locks, their keys. |
| `CardLosers` | `CardLosers.cs` | Whose the dare is once a round's been paid: whoever lost the most in it. |
| `CardNoise` | `CardScene.cs` | What lies on a card table and how it gets there: each card on its way out of the deck, turned up, thrown away; the chips pushed out, into the middle, to whoever's won them. |
| `CardPair` | `CardPair.cs` | A pair at a card table, as they say: where, how they sit and look, what they've heard from whom. |
| `CardPaper` | `CardScene.cs` | A card on its way over a table. |
| `CardPatience` | `CardPatience.cs` | How long a table waits for those sat at it: the time they've got, and whoever it's gone on without. |
| `CardPile` | `CardScene.cs` | A pile of chips on its way over a table. |
| `CardPlayer` | `CardPlayer.cs` | Yourself at a table: what you'd like to do, till it's been seen to, and your part of the cards. |
| `CardPromise` | `CardPromise.cs` | What a round against the bank comes from: a number whose print's told before the bets, and everybody's part, asked for after them. |
| `CardRules` | `CardRules.cs` | Cards: 0 to 51, the suits one after another (spades, hearts, diamonds, clubs), in each the ace first and the king last. |
| `CardSaid` | `CardKeeper.cs` | What a player's plugin tells the table: how much gil they have on them, what they'd like to do - each till it's been seen to -, their part of the cards. |
| `CardScene` | `CardScene.cs` | What's to be seen on a card table: every card and pile of chips where it is just now, on its way from where it was. |
| `CardSeal` | `CardSeal.cs` | One pack for one hand of poker on its way round the table (CardLocks.cs), as whoever keeps the table has it - and what each player's plugin does for it. |
| `CardSealSaid` | `CardHolder.cs` | What a player's plugin says about one pack. |
| `CardSeat` | `CardGame.cs` | A place at a card table: who has it, their chips and cards, what they did last. |
| `CardShoe` | `CardShoe.cs` | Blackjack's pack: the dealer says beforehand what it can't take back (a print of a number only they know), everybody adds something of their own ... |
| `CardSide` | `CardCare.cs` | One plugin's side of a table: what it's heard of it last and from whom, whether it keeps it itself - and when it's to. |
| `CardStage` | `CardGame.cs` | How far a hand has got. |
| `CardTable` | `CardTable.cs` | A card table's measures, at its own axes: x along it, y across, its middle at 0; the dealer sits (or stands) at -y. |
| `CardTerms` | `CardTerms.cs` | The terms you put a card table up with, as you've set them. |
| `CardWait` | `CardCare.cs` | Somebody who's being waited for. |
| `CardWant` | `CardKeeper.cs` | Whoever put the table up runs it: takes what everybody wants, sees that it's allowed, keeps the time, goes on with the hand. |
| `CardWish` | `CardKeeper.cs` | What a player asks of whoever runs the table. |
| `WheelPile` | `CardScene.cs` | A pile of chips on a roulette table: where it is, where it goes, how much it shows. |

### Fire

| Class | File | What it is for |
|---|---|---|
| `FireEmitter` | `FireShow.cs` | One burst or stream of sparks, as the card's told of it (Fire.hlsl's Burst, row by row). |
| `FireLight` | `FireShow.cs` | ...its light on what's there. |
| `FireLive` | `FireLive.cs` | One that's there, as it goes here. |
| `FireSet` | `FireSet.cs` | How a firework's set: what it opens into (a battery: which show), its two colours (-1: a new one each time), how high (metres), its own number ... |
| `FireShow` | `FireShow.cs` | What a firework does once it's lit, worked out from how it's set: every shot, its sparks, its light, what's heard. |
| `FireSound` | `FireShow.cs` | Something to be heard: what, where, how loud (1: as made). |
| `FireStyle` | `FireShow.cs` | What a firework does, from the moment its fuse is lit: which shot goes when, where to, what it opens into. |

### Log

| Class | File | What it is for |
|---|---|---|
| `Always` | `LogLine.cs` | Log gate that is always enabled so interpolated log lines are unconditionally built. |
| `ILogGate` | `LogLine.cs` | When a line is built at all. |
| `Instead` | `LogLine.cs` | A whole text that may hold a name or a path, and what the support log has of it. |
| `LogLine` | `LogLine.cs` | Interpolated log builder that formats a full Dalamud line alongside a redacted line for support logs. |
| `OurText` | `LogLine.cs` | Text out of our own code (a part's name, a step's, a prop's): goes into the support log as it is. |
| `PlainLine` | `LogLine.cs` | A line that isn't put together in the call: fit to be sent only if it's a text in quotes there. |
| `Someone` | `LogLine.cs` | Someone in a log line: their name in Dalamud's, "you", "pair 1" or "NPC 2" in the support log. |

### Own

| Class | File | What it is for |
|---|---|---|
| `LastJob` | `OwnObjects.cs` | Something asked of another thread that's not to be done any more once we've stopped waiting for it. |
| `Own` | `OwnObjects.cs` | One character of ours, given out as it's made (OwnCharacters.Made) and kept by whoever wanted it. |
| `OwnCharacters` | `OwnObjects.cs` | The characters we made: those there, and those let go of. |
| `OwnIs` | `OwnObjects.cs` | Whether one of ours is still there: hidden and about to be taken away - or not there any more, for good. |
| `OwnObjects` | `OwnObjectsGame.cs` | The one who makes what's ours in the world - characters, loose models, the phone's light - and takes it away again: nobody else calls the game for it. |
| `OwnThreadJob` | `OwnThreadJob.cs` | One thing made on a thread of its own, taken by whoever asks once it's there: Aftertouch's LatestJob, but not in line behind what every other plugin has queued in the thread pool. |
| `RetiredModels` | `OwnObjects.cs` | The loose models - and lights - let go of: hidden at once, destroyed once they've been hidden for a moment and aren't loading any more - and only those the world still has. |

### Pool

| Class | File | What it is for |
|---|---|---|
| `PoolBall` | `PoolTable.cs` | A ball: where, how fast, how it spins (z up). |
| `PoolGame` | `PoolGame.cs` | A game on a table, all of it: who's playing, whose shot it is, where the balls lie, the score. |
| `PoolNews` | `PoolGame.cs` | What just happened, to be read off the scoreboard. |
| `PoolRun` | `PoolRun.cs` | One shot, from the hit till they all lie still: worked out once, in one go, off to the side - then only played back. |
| `PoolSaid` | `PoolSaid.cs` | A pair at a pool table, as they say: where, and how they stand to the ball. |
| `PoolShot` | `PoolTable.cs` | What the white one's hit with. |
| `PoolTable` | `PoolTable.cs` | A pool table's measures, at size 1: a seven-foot one, as they stand in bars. |

### Presence

| Class | File | What it is for |
|---|---|---|
| `LeftWhy` | `Presence.cs` | Why everybody's left behind. |
| `Occupants` | `Presence.cs` | Who's at which place, from one look to the next: who has gone, who came. |
| `Presence` | `Presence.cs` and others | Who is there right now: an address the game still has somebody at, in its own list or in the slots plugins' characters are made in, or a loose model of ours while it's drawn. |
| `PresenceGame` | `PresenceGame.cs` | Wires game object tables and client slots into Presence and provides safe native actor address lookups. |
| `PresenceNotes` | `Presence.cs` | What's to be known before anything's let go of because somebody's gone: is it ever said of one who's still there, and how often is somebody else at an address by then. |

### Race

| Class | File | What it is for |
|---|---|---|
| `RaceAir` | `RaceCar.cs` | A kart off the ground. |
| `RaceBone` | `RaceSeat.cs` | Where a bone is and how it's turned. |
| `RaceCar` | `RaceCar.cs` | A little kart: how it drives. |
| `RaceDid` | `RaceCar.cs` | What came of a step, for sounds and such. |
| `RaceInput` | `RaceCar.cs` | What's done at the wheel: gas (below 0: brake, then backwards), the wheel (left is more than nothing), sliding. |
| `RaceJump` | `RaceTrack.cs` | A ramp: up to S, that far left of the middle; Land: where across the road its landing's painted; Air: how long it throws you, seconds. |
| `RaceKeeper` | `RaceKeeper.cs` | Runs the race, where the track's from: who sits in which kart, the lights, what lies on the road, the times. |
| `RaceKnocks` | `RaceCar.cs` | What's hit a kart, and what keeps it from that. |
| `RaceLaid` | `RaceWorld.cs` | Something on the road: soap where it was put, a cork on its way. |
| `RaceLap` | `RaceCar.cs` | How far round a kart is. |
| `RaceLetters` | `RaceLetters.cs` | The race's own letters: where each is on its sheet, how wide. |
| `RaceOther` | `RaceCar.cs` | Another kart, as it's seen here: to be bumped into. |
| `RacePad` | `RaceTrack.cs` | Driven over: a push. |
| `RacePhase` | `RaceWorld.cs` | How far a race has got. |
| `RaceSeat` | `RaceSeat.cs` | How somebody sits in a kart: worked out once for every kind of body, for nine ways the wheel's turned and one more with both arms up, then only read. |
| `RaceSeen` | `RaceWorld.cs` | A kart at one moment, as it's told: thirteen letters. |
| `RaceTank` | `RaceCar.cs` | What pushes a kart on. |
| `RaceText` | `RaceWorld.cs` | Numbers as letters: 91 of them, none that would need care in a message. |
| `RaceThing` | `RaceCar.cs` | What there is to pick up on the road. |
| `RaceTold` | `RaceWorld.cs` | How a race stands, as whoever put the track up tells it: who sits in which kart, how many rounds, when it starts, how it came out. |
| `RaceTrack` | `RaceTrack.cs` | One of the little race tracks: the middle of its road, all the way round (at its end), and what's where on it. |
| `RaceTurn` | `RaceTrack.cs` | What moves beside the road. |
| `RaceWish` | `RaceWorld.cs` | What somebody at a track asks of whoever runs it. |
| `RaceWorld` | `RaceWorld.cs` | A race as it's seen on one screen: the karts, what's on the road. |

### Sync

| Class | File | What it is for |
|---|---|---|
| `AutoPairPref` | `Sync.cs` | Your choices for one auto pair (by their character - kept for next time you meet). |
| `CharacterSync` | `Sync.cs` | One of your characters' sync: its own secret (its own code) and its own pairs. |
| `CodePin` | `Sync.cs` | A character's sync code as first seen - and when last. |
| `PairAccess` | `Sync.cs` | Relationship level granting sync access to a peer: none, direct pair, or nearby auto-pair. |
| `PeerInfo` | `Sync.cs` | Online presence, character ident, zone, and Plappy readiness reported by the sync server for one peer. |
| `SyncCodes` | `Sync.cs` | Validates, cleans, and formats sync codes and computes local character content IDs and ident hashes. |
| `SyncEndpoint` | `SyncEndpoint.cs` | Validates and parses the sync relay WebSocket URL, deriving its HTTPS health endpoint and HTTP handler. |
| `SyncPair` | `Sync.cs` | Someone you added by their sync code. |

### Table

| Class | File | What it is for |
|---|---|---|
| `CardPace` | `TableTerms.cs` | How quickly a table goes on between two hands. |
| `TableExtras` | `TableExtras.cs` | What's told of a table beside its game and who keeps it: its terms, the last dare, who's insured. |
| `TableSeats` | `TableSeats.cs` | Who sits at a card table or a board of ours: the game doesn't know them for sat. |
| `TableTerms` | `TableTerms.cs` | What whoever puts a card table up decides for it: what for, how fast, by which of the rules that can be chosen. |
| `TableTops` | `TableTops.cs` | The tops of the card tables that are out, for whatever's put down or thrown: none of them is the game's own. |

### Others

| Class | File | What it is for |
|---|---|---|
| `ActorAssignment` | `ActorPreset.cs` | A collection assigned to a preset's name in Penumbra - which saves it: kept till it's taken back. |
| `ActorLink` | `ActorPreset.cs` | A collection, design or profile a preset uses: its id and the name it had when picked. |
| `ActorPreset` | `ActorPreset.cs` | A look for a spawned actor, as saved. |
| `AdultOptions` | `AdultOptions.cs` | 18+ options out of sight (Settings, Interface): your windows and menus don't offer them, and requests for DPS, undressing, toys ... |
| `AskedAhead` | `FilesAhead.cs` | What's asked for every frame till it's there, by name. |
| `Background` | `Background.cs` | All that's worked on off the game's thread: begun here and nowhere else (tests/Structure), kept while it runs, what it throws said once a name. |
| `BlackjackRules` | `BlackjackRules.cs` | What may be done at a blackjack table, and what a round pays. |
| `BoneName` | `BoneName.cs` | A bone's name as the game keeps it, compared where it is: it's asked for every bone, every frame - nothing's made for it. |
| `ByAddress` | `ByAddress.cs` | What's kept by somebody's address, dropped once they've gone: the game gives the address to somebody else, who'd have it from then on. |
| `CageSetup` | `Cages.cs` | A gear piece set up as a chastity cage (the DPS window's Penis dropdown, "Setup cages"): worn, it counts as a flaccid penis, and the cum and the drips come out of its hole ... |
| `ChatLines` | `Services.cs` | Prints plugin chat messages when unmuted and dispatches slash commands to the game chat box. |
| `ClimaxTimes` | `ClimaxTimes.cs` | When what happens in a climax: a shaft's throbs, a body's waves (seconds from its start). |
| `CountsFile` | `CountsFile.cs` | The stats' numbers in a small file of their own (Settings' Stat...: Interaction.cs) - so counting one doesn't write all the settings out again. |
| `CrashNote` | `CrashNote.cs` | What of ours was running when the game went down, kept two ways, both always on and both only on this PC. |
| `DevKey` | `DevWindow.cs` | Whether the dev key's in, and what goes by it. |
| `DpsHole` | `Dps.cs` | One of your character's three spots (DPS): where it is and which way in - against the bone it's on (the pelvis, or the head for the mouth), so it moves with you. |
| `DpsPreset` | `DpsPresets.cs` | A saved DPS setup: its settings (as text) and, made in GPose, who gives into whose spot there (by name). |
| `DpsPresetPair` | `DpsPresets.cs` | Serializable giver, receiver, spot, and action kind saved as part of a GPose DPS preset. |
| `DrawnModel` | `DrawnModel.cs` | A model of the game's as it's drawn, whoever's it is: a character's, a loose weapon's. |
| `FaceMath` | `FaceMath.cs` | A face against the one a shape was made on: how it's turned, how big it is, and whether its left and right are the other way round. |
| `FilesAhead` | `FilesAhead.cs` | Files written (and read, hashed, looked for) off the game's thread, one lot after another: two never at the same one. |
| `FirstRuns` | `FrameSteps.cs` | The first run of each of a frame's parts, spread over frames: what one sets up, reads and loads then would all land in one frame, and hold the game up. |
| `FrameSteps` | `FrameSteps.cs` | Parts of a frame, run one after another, each on its own: one that throws costs itself this frame, the ones after it run. |
| `FrameTime` | `FrameTime.cs` | The time everybody goes by, and chance. |
| `GameHook` | `GameHooks.cs` | One hook of ours: made when it's first wanted, turned on and off, given back. |
| `GameHooks` | `GameHooks.cs` | Our hooks on the game's functions: made here and nowhere else (tests/Structure). |
| `GamesSide` | `GamesSide.cs` | A pair at one of the games, as they say (TableGame.cs). |
| `GatedLog` | `GatedLog.cs` | Two logs. |
| `HandSpares` | `LessGarbage.cs` | What posing a set of hands needs for a moment, one after another (yours, your pairs', the ghost's) - handed back emptied, used again. |
| `HandStroke` | `OptionsWindow.cs` | One hand's strokes in a hand DPS (HandDps.cs). |
| `HolePreset` | `HolePresets.cs` | A saved set of spots (Configure Holes): pussy, butthole, mouth - as set up. |
| `HonorificStat` | `HonorificTitle.cs` | One stat as an Honorific title (Settings.HonorificStats, by the stat): whether it's shown, and what it says then (none: as it comes). |
| `HookOriginal` | `HookOriginal.cs` | The game's own function behind a hook of ours, for one another thread keeps calling. |
| `IdleFacePreset` | `IdleFace.cs` | A saved idle face (Face window: Save) - the expression or two, the blend, the tongue and drool. |
| `IpcGates` | `IpcGates.cs` | What other plugins can call: each gate registered here, and taken back with us. |
| `IpcObjects` | `Ipc.cs` | Translates between Dalamud object table indices and native actor addresses for IPC calls. |
| `JsonNumbers` | `JsonNumbers.cs` | A number a pair sent, read without throwing. |
| `KeyList` | `KeyCombos.cs` | The number follows a binding between windows, even when they give it different names. |
| `KissShape` | `KissLegs.cs` | The stance and the lean use the same heights and joint angles. |
| `LeanHop` | `LeanHop.cs` | A small hop up onto what somebody needs to stand on, and one down again, their head round to what they're at. |
| `Logging` | `Services.cs` | Global gated plugin logger and debug-logging flag shared across game and worker threads. |
| `LookKeys` | `LookKeys.cs` | What a look's key says, and the names of the files every one of them has. |
| `LooseModels` | `LooseModels.cs` | Which loose weapons there are, and whose: wanted, made, swapped, let go of. |
| `MainLayout` | `MainLayout.cs` | Computes main window section ordering, drag-and-drop insertion indices, and smooth row slide transitions. |
| `MainSection` | `MainLayout.cs` | Reorderable card sections displayed in the main plugin window. |
| `Migrations` | `Migrations.cs` | Settings saved by an older version, brought up to now as the plugin starts. |
| `ModPaths` | `ModPaths.cs` and others | What one draw's files stand for. |
| `Newest` | `Newest.cs` | Things made once and had again by their key, the last so many: past that the one nobody's asked for the longest goes, never all of them. |
| `OrderLooks` | `OrderLooks.cs` | When to look who runs before us on the game's render: a look goes through the whole way here, by name. |
| `PackFolder` | `PackFolder.cs` | The props' pack, unpacked into a folder. |
| `PackedProps` | `PackedProps.cs` | The props' files in one piece: those of a sort one after another, so what's alike in them is only in there once. |
| `PairAudioSettings` | `PairAudio.cs` | Stored only in the local plugin config, separately for each logged-in character. |
| `PenumbraCalls` | `PenumbraCalls.cs` | Penumbra asked something, by its name for it. |
| `Perf` | `Perf.cs` and others | Where the time goes, and where a slow frame came from. |
| `PerfCounts` | `Perf.cs` | Snapshot of active entity, interaction, skin, fluid, prop, and toy counts recorded with a performance sample. |
| `PerfGraphics` | `Perf.cs` | What the picture takes, while that's measured. |
| `PhonePose` | `PhonePose.cs` | How the phone's held - one of these for each mode (Selfie, Back, Me), set apart: the arm, the hand, the phone in it, the head and eyes. |
| `PlainMath` | `PlainMath.cs` | The maths everybody calls: numbers, directions and turns, nothing of the game's in it. |
| `PluginInfo` | `PluginInfo.cs` | Build version string and community, support, and repository links for the plugin. |
| `PluginStarts` | `PluginStarts.cs` | Another plugin started again - updated, reloaded: what we'd made in it is gone, and has to be made again. |
| `PokerPots` | `PokerPots.cs` | The middle of a poker table: which pots there are, and whose they come to be. |
| `PropSlots` | `PropSlots.cs` | Whose model is whose: a prop is drawn as its owner's "leashed" number so-and-so, each kind with numbers of its own. |
| `QuickBarSettings` | `QuickBarData.cs` | The Quick Action Bar as it's kept (Settings.QuickBar). |
| `ReadAgain` | `Retry.cs` | Read beside the frames the first time it's asked for, and kept. |
| `RemoteToyGear` | `RemoteToy.cs` | One of your toys a pair's remote can buzz (Settings.RemoteToys - one per kind: vibrator, plug, penis ring, nipple clamps): Slappy's own model ... |
| `RenderOrder` | `RenderOrder.cs` | Our place among the plugins on the game's render. |
| `Retries` | `Retry.cs` | The same for several, each on its own. |
| `Retry` | `Retry.cs` | Something that failed: left alone for a while, then tried again - twice as long after each time in a row, up to the longest, never for good. |
| `RouletteRules` | `RouletteRules.cs` | What may be bet at a roulette table, and what a number pays. |
| `RpOutShown` | `RpOutShown.cs` | Someone else passing out, as it's seen here. |
| `ScreenProjection` | `ScreenProjection.cs` | use the same camera and viewport as Dalamud, sampled once for a batch of points |
| `Services` | `Services.cs` | Dalamud makes one with Create\<T\> to fill the static properties. |
| `Settings` | `Settings.cs` | Persisted plugin configuration holding feature toggles, keybinds, consent defaults, sync, RP props, and DPS settings. |
| `SettingsStore` | `SettingsStore.cs` | Your settings, and when they're written: a second after the last change (ten after the first, if they go on changing), made into text on the game's thread, written off it. |
| `Sided` | `BoneName.cs` | A bone's name with its side, made once: "j\_te\_" and "l". |
| `Sights` | `Sights.cs` | Whether a model's drawn at all goes by a round the game keeps for each: where it is, how far it reaches. |
| `SignPlace` | `HandSigns.cs` | Where a sign's held (the flex: Side - out along the upper arm, Up - up along the forearm, Dist - forward). |
| `Spare` | `Spare.cs` | Lists, sets, maps and arrays lent for the length of a block, empty, and lent again after it: what's worked out every frame needs them for a moment only ... |
| `SupportLog` | `SupportLog.cs` | What happened in the last sessions, always kept, for a bug report: a file for each time the plugin is loaded or a character logs in, the newest three. |
| `TipSettings` | `TipSync.cs` | The shaft's tip as its owner set it up (sent to pairs): the clicked tip (erect, soft), where the fluid comes out and which way it shoots (erect, soft) ... |
| `ToyRoute` | `ToyLink.cs` | (Settings.ToysRoutes, by the device's name) what one device takes of the Devices tab's rows - a device with none: all of it. |
| `Turns` | `LessGarbage.cs` | A few arrays taken in turn: what was given out the last few times is left as it is (last frame's is still read while this frame's is written), an older one is written over. |
| `UndressPiece` | `Undress.cs` | What a piece of clothing turns into when it's taken off (nothing, unless picked) - and its dyes. |
| `WarmList` | `WarmList.cs` | What there is to compile ahead (Warm.cs): ours, and a library's. |
| `Wheel` | `Wheel.cs` | A roulette table's own: the numbers round its wheel, everything there's to bet on and where on the cloth that is, how the ball runs. |
| `WheelBet` | `Wheel.cs` | A bet at roulette: on which of the wheel's spots, how much. |
| `WhenLogging` | `GatedLog.cs` | Log gate that enables interpolated log formatting only when debug logging is turned on. |
| `Whereabouts` | `Whereabouts.cs` | Where you are, as far as it says what may go on: a duty, a match, a cutscene, between two areas. |
| `WrittenFiles` | `WrittenFiles.cs` | Files of ours that the game loads: each is there as it should be, or it isn't there. |
| `ZoneDef` | `Physics.cs` | One grabbable part: which bone moves, where its circle sits and how it springs. |
| `ZoneKind` | `Physics.cs` | Body part and skin surface categories for grabs, slaps, springs, and hand holds. |
| `ZoneNumber` | `Physics.cs` | One of a part's numbers, for the tuning window: what it's called, how far it goes, and the part with another one. |

## 2 Scene

### Scene

| Class | File | What it is for |
|---|---|---|
| `Carries` | `SceneFacts.cs` | Everybody carried, whoever's carried by somebody else in it after them. |
| `Fact` | `Scene.cs` | Something that's so right now, as its maker last found it. |
| `KissLink` | `SceneFacts.cs` | A kiss: on which point of their skin (below 0: their lips), how the head's turned about on it, which lot of sounds. |
| `Kisses` | `SceneFacts.cs` | Every kiss going. |
| `Mouths` | `SceneFacts.cs` | Every mouth that moves in a DPS. |
| `OralLink` | `SceneFacts.cs` | A mouth (On's) that bobs on somebody or licks them, as its owner has it set. |
| `PosedHands` | `SceneFacts.cs` | Whom the hands have posed in this frame, and which bones of theirs. |
| `PosedLegs` | `SceneFacts.cs` | Whose legs are held for a kiss, a mouth or a grab, and how. |
| `Scene` | `Scene.cs` | What's going on in this frame that many ask about: who is with whom. |
| `Stroke` | `SceneFacts.cs` | A hand stroking a shaft, or fingering: whose shaft or hole, whose hand, which (as a DPS's). |
| `Strokes` | `SceneFacts.cs` | Every hand stroking or fingering now: the DPS here, and pairs' strokes this game wasn't told a DPS of. |

### Others

| Class | File | What it is for |
|---|---|---|
| `CarryFit` | `Carry.cs` | Where the holding hands go, for one carry - worked out once by the one who carries (the spots found on the other's actual skin) and sent along, so nobody else has to ... |
| `CarryPair` | `Carry.cs` | Published frame snapshot of one active carry between a carrier and carried actor for the bone poser. |
| `DpsLink` | `DpsLinks.cs` | One DPS going: whose (From: the shaft's - or whoever's touched by that hand, licked by that mouth) into whose spot (On: the hand's, the mouth's owner). |
| `DpsLinks` | `DpsLinks.cs` | Every DPS going, and what's asked of them. |
| `ExternalTiming` | `ExternalTiming.cs` | A pair can be posed over IPC whether or not the other plugin times the whole scene. |
| `KissStance` | `KissLegs.cs` | How someone's legs are for kissing, kept from one kiss to the next: down on the knees, they stay down after a kiss (till they walk off) ... |
| `WheelLegs` | `WheelLegs.cs` | Legs down by the crouch key's wheel: the hips, the knees and the feet all glide at once to where that level has them, and back up the same way. |

## 3 Body

### Hand

| Class | File | What it is for |
|---|---|---|
| `GhostHandMesh` | `HandPreviewMesh.cs` | Extracted hand or limb mesh triangles, wrist fade distances, and rest bone inverses for a ghost preview. |
| `GhostMesh` | `HandPreview.cs` | World-space triangles and pending skin snapshots for one hover hand preview frame. |
| `GhostPicture` | `HandPreviewNative.cs` | Gates and manages the in-picture graphics overlay used by hand previews, smoke, pours, and screen effects. |
| `GhostScratch` | `HandPreviewMesh.cs` | Reusable per-worker buffers for posed vertices, remapped indices, and edge cuts during ghost mesh skinning. |
| `GhostSkin` | `HandPreviewMesh.cs` | Posed bone matrices and root transform snapshot used to skin a ghost hand preview on a worker thread. |
| `GhostSkinMesh` | `HandPreviewSkin.cs` | One or two hands' mesh as it stays on the card. |
| `GhostSkinPose` | `HandPreviewSkin.cs` | Pairs a static GPU ghost mesh with the posed bone transform matrices for one render frame. |
| `GhostSkinVertex` | `HandPreviewSkin.cs` | A point of the ghost: one of the mesh's, or part way (Cut) between two of them at the wrist. |
| `GhostVertex` | `HandPreview.cs` | One posed vertex position and alpha opacity in a world-space ghost hand mesh. |
| `HandDemo` | `HandDemo.cs` | /slappy hand demo (dev): a small window to try other ways of placing a hand that rests on the skin, side by side with the usual one - how the skin under the mouse is picked ... |
| `HandPreviewMeshes` | `HandPreview.cs` | Only the bone update writes a mesh. |
| `HandPreviewRequest` | `HandPreview.cs` | Hover target, contact point, and preferred hand side requesting a ghost hand preview solve. |
| `HandPreviewResult` | `HandPreview.cs` | Completed ghost hand preview mesh, resolved hand sides, anchor point, and reach status for a request. |
| `NativeGhostFrame` | `HandPreviewNative.cs` | One frame of native ghost preview overlay data including geometry, anchor, tint, and camera transform. |
| `NativeGhostGeometry` | `HandPreviewNative.cs` | Versioned GPU-skinned ghost mesh snapshot and reach flag passed to the native overlay renderer. |
| `NativeGhostGpu` | `HandPreviewGpu.cs` | What's drawn into the game's picture - the ghost hands, the highlights, the smoke - by Aftertouch (AdysonLN's engine, a submodule: ../Aftertouch). |
| `ShaftCurve` | `HandDps.cs` | Evaluates a smooth Catmull-Rom position and tangent along a chain of shaft joints. |

### Measured

| Class | File | What it is for |
|---|---|---|
| `Measured` | `MeasuredWhat.cs` | Cached body measurements, outfit data, openings, and per-frame bone snapshots for one measured character. |
| `MeasuredBodies` | `MeasuredBodies.cs` and others | A character's body as APE measures it (its breasts, butt, waist, limbs...), with its bones as they are now, for any part of Slappy that asks (MeasuredFor). |
| `MeasuredBone` | `MeasuredWhat.cs` | One of a measured body's bones for the bone update: where it is in the skeleton, and what's done to it after us (Customize+) where nobody else takes that down - frames ... |
| `MeasuredGlance` | `MeasuredBodies.cs` | Room for the bones of a body that's only looked at (MeasuredBodies.MeasuredBones): whoever looks has their own. |
| `MeasuredNeeds` | `MeasuredWhat.cs` | The bones looked at for one person: the outfit's, and at the end what the surface to hit needs beside them, while there is one (ShotHits.cs). |
| `MeasuredOutfit` | `MeasuredWhat.cs` | What's worked out once from what was measured, for everyone who wears the same. |
| `MeasuredRests` | `MeasuredWhat.cs` | Points of a body at rest, each in the own space of a bone that's read anyway: for where the usual body's fixed point stood, on the pose as it is just then. |
| `MeasuredTie` | `MeasuredBodies.cs` | Priority level describing whether a character is held or leashed by you when scheduling body measurements. |
| `MeasuredTold` | `MeasuredBodies.cs` | What the measured bodies are told by the rest (Plugin.cs). |
| `MouthPlace` | `MeasuredWhat.cs` | Where a mouth is, in the head bone's own space: the middle of the lips at rest (shut) and as last drawn, and the back of it. |
| `OpeningPlace` | `MeasuredWhat.cs` | Where an opening's skin is, in the hip bone's own space: at rest and as last drawn closed. |

### Overlay

| Class | File | What it is for |
|---|---|---|
| `IOverlayFrame` | `OverlaySlots.cs` | One moment of a layer, whole: once it's shown nothing in it is changed. |
| `Overlay` | `Overlay.cs` | Our place in the game's picture: what there is to draw, a slot for each kind (OverlaySlots.cs), the hook on the graphics' own function, and the moment in each frame it's drawn at. |
| `OverlayChain` | `OverlaySwap.cs` | The game's picture the hook is for: addresses, compared and never read. |
| `OverlayGate` | `OverlayGate.cs` | The one gate for drawing in the game's picture: whether it may be now, and what went wrong with it. |
| `OverlayLayer` | `OverlaySlots.cs` | What's drawn, each in a slot of its own. |
| `OverlayLimit` | `OverlaySwap.cs` | One limit for several waits, one after another: what's left of it. |
| `OverlayNeighbours` | `OverlaySwap.cs` | Who else draws in the game's picture: for the log, when the drawing goes wrong for somebody. |
| `OverlaySlots` | `OverlaySlots.cs` | The newest moment of each layer. |
| `OverlaySwap` | `OverlaySwap.cs` | What it's drawn with now, and those done with. |
| `PictureFor` | `OverlayGate.cs` | What wants to be in the game's picture. |

### Picture

| Class | File | What it is for |
|---|---|---|
| `PictureFrames` | `PictureFrames.cs` | What props are drawn with in the game's picture besides their models, as it's handed to the card: into the finished picture, before the game's own windows, with the scene's depth ... |
| `PictureView` | `PictureView.cs` | The camera a moment of smoke belongs to. |
| `PourFrame` | `PictureFrames.cs` | A stream's pieces, its drops, where it lands. |
| `ScreenMood` | `PictureFrames.cs` | Focus: metres to whoever's looked at. |
| `SkyFrame` | `PictureFrames.cs` | Fireworks and sparklers: every burst and stream there is, the lights they cast (Fireworks, Fireworks.cs). |
| `SmokeFrame` | `PictureFrames.cs` | Per-frame overlay payload carrying smoke, flame, spark, and bubble sprite puffs for depth-aware GPU rendering. |
| `SmokePuff` | `PictureFrames.cs` | One puff: where (round the anchor), how big, how thick, its turn, which picture, its own number, how stretched, how light. |

### Props

| Class | File | What it is for |
|---|---|---|
| `RpArmView` | `RpArmView.cs` | The arm as it was when asked for. |
| `RpHandForm` | `RpGrip.cs` | A hand at rest: each finger's knuckle (thumb, index, middle, ring, little) and how long its three parts are. |
| `SurfaceSeen` | `RpSurface.cs` | Timestamped depth-buffer patch returned from the GPU for inspecting real-world surfaces when placing RP props. |
| `SurfaceWish` | `RpSurface.cs` | What to look at. |

### Shaft

| Class | File | What it is for |
|---|---|---|
| `ShaftBones` | `ShaftBones.cs` | Which bones a body's shaft is made of. |
| `ShaftPath` | `ShaftPath.cs` | The line a shaft follows into a spot, and what becomes of what's too long for it: a body's, the test toy's, a pair's vibrator. |
| `ShaftRoute` | `ShaftPath.cs` | The way a shaft goes into a spot by now. |
| `ShaftsDrawn` | `ShaftsDrawn.cs` | How a shaft is drawn against how we leave it: how many times as long each stretch is, and how far each bone moves. |

### Skeleton

| Class | File | What it is for |
|---|---|---|
| `Body` | `SkeletonBodies.cs` and others | One character's springs and where its bones are in its skeleton. |
| `RestBone` | `SkeletonBones.cs` | A bone at rest: its parent (an index, -1: none), where it is on the model, and how it sits on its parent. |
| `RestPrint` | `Skeletons.cs` | How a skeleton rests, told by a few of its bones: another one's differ, even with as many at the same place. |
| `Rig` | `Skeletons.cs` and others | One skeleton, and all that was found out about it. |
| `Skeletons` | `Skeletons.cs` and others | What's known of a skeleton, by where it is. |
| `Written` | `SkeletonBodies.cs` | What was written onto a bone last frame, and what was there before: when the game didn't pose the bone again since (a frozen pose), the old base is used ... |
| `WrittenOn` | `Skeletons.cs` | What was last written on the bones of a pose, for when the game doesn't pose them again: known by the pose and its skeleton. |

### Skin

| Class | File | What it is for |
|---|---|---|
| `HandPoint` | `SkinCloud.cs` | A point of the character's own hand skin: blended over the bones it's weighted to (at a knuckle it bends with both), each bone's share kept in that bone's own space (rest pose). |
| `KeptSkin` | `SkinKeeper.cs` | What the keeper has to know of a skin (SkinCloud.cs): whose, of what, and whether it's read. |
| `SkinCloud` | `SkinCloud.cs` and others | Holds a character's sampled skin vertices, bone rest transforms, spatial patches, hand meshes, and built collision surface. |
| `SkinKeeper` | `SkinKeeper.cs` | Whose skin is there, and for how long: nobody else lets go of one. |
| `SkinLibrary` | `SkinLibrary.cs` and others | Whose skin is there, and for how long: read from the models they're drawn with, kept as points and as a surface. |
| `SkinMoves` | `SkinNow.cs` | What moves a body only as it's drawn, for whoever asks off the bone update. |
| `SkinNow` | `SkinNow.cs` | Where a skin is right now. |
| `SkinPicker` | `SkinPoints.cs` and others | Picks body parts, skin vertices, and surface triangles under the mouse with depth occlusion against nearer skin. |
| `SkinPoints` | `SkinPoints.cs` | The skin's points (SkinLibrary) as they are now: moved with their bones, drawn as dots to see whether they sit on the real skin, kept out of by the hands and picked by the mouse. |
| `SkinVertex` | `SkinCloud.cs` | Rest-pose position, normal, bone weights, and body-zone metadata for one sampled vertex on a character's skin. |
| `SkinWorld` | `SkinKeeper.cs` | What it asks of the game. |
| `SurfaceHit` | `SkinSurfaceGame.cs` | Where a pick hit a character's surface: the surface (another than the skin's Surface now: dropped or built again since - not to be used), the triangle, its corners' weights there ... |
| `TouchArea` | `SkinCloud.cs` | The zones a hand just rests on (the skin's other parts can't be grabbed at all). |

### Sound

| Class | File | What it is for |
|---|---|---|
| `ReverbSet` | `SoundReverb.cs` | How the reverb sounds: how much of it, how big the room, how dull its tail, how wide, and how long till it answers (samples). |
| `SoundClips` | `SoundClips.cs` | The clips our sounds are made of, read beside the frames and kept: mono, 44.1 kHz. |
| `SoundEngine` | `SoundEngine.cs` | What plays our sounds: the output, what's mixed into it, the clips. |
| `SoundOutput` | `SoundOutput.cs` | One output that plays, with all that goes into it: made whole beside the frame, or not at all. |
| `SoundReverb` | `SoundReverb.cs` | The reverb: what's sent in (mono), out in stereo. |
| `SoundSend` | `SoundReverb.cs` | A sound's share going into the reverb: mono, as loud as it's sent. |

### Others

| Class | File | What it is for |
|---|---|---|
| `ArmJoints` | `ElbowPulls.cs` | An arm as posed (model space), and its elbow's way off the line from the shoulder to the wrist (the chest's frame). |
| `ArmNeeds` | `ArmNeeds.cs` | What the arms (Arms) ask about somebody and don't know themselves: what else has hold of them this frame. |
| `Arms` | `ArmCores.cs` and others | Solves and blends collision-free arm poses, skin holds, grasps, and elbow handles for hands and props. |
| `ArmsHeldBack` | `JointLimits.cs` | The arms as we pose them (hands, carrying, kissing, dangling) never turned further than the game's own animations ever turn them - plus a little. |
| `AudioSessions` | `AudioSessions.cs` | Which output device the game's own sound is on (Sounds.cs follows it): read straight from Windows' audio - each device's sessions, which process each is and whether it's playing. |
| `BodyKind` | `BodyKind.cs` and others | What kind a body is, as it's drawn. |
| `BoneMath` | `BoneMath.cs` | The maths of one bone's place, turn and size, as the game keeps them. |
| `BoneShape` | `BoneShape.cs` | An arm's bones twisted or grown, their skin more than their place. |
| `BoneSpring` | `Bodies.cs` | The spring on one bone: a location offset, a rotation offset (axis \* angle) and a scale (bulge), each pulled back to its target (nothing ... |
| `CarryData` | `CarryData.cs` | Ways of carrying someone: each solved twice - the carrier the same size as the carried one, and 1.3x. |
| `CarrySkeleton` | `CarryPoser.cs` | Cached bone indices, masks, dangle chains, and converted poses for one skeleton during carrying. |
| `CreatureSkins` | `CreatureSkins.cs` | A minion's skin: their models aren't people's, so they're read on their own - the bones and the skin as they are, nothing human about them. |
| `DangleJoints` | `Dangle.cs` | Clamps dangling bone rotations to anatomical limits and constrains knees to their hinge plane. |
| `DrawnBone` | `DrawnBone.cs` | Where a bone will be drawn, from where it's posed and what was measured of Customize+ (MeasuredBodies.cs, ShotHits.cs). |
| `DrawnNow` | `DrawnNow.cs` | Somebody as the game draws them this moment: their model, the animations on it, where their bones are. |
| `DroolMesh` | `DroolMesh.cs` | Extracts lip and tongue triangles from character meshes and resolves saved drool anchor points. |
| `FaceFitted` | `MouthFace.cs` | A face's own directions, as the shape has them (left, up, out), how big it is, and whether its left and right are the other way round - by where its marks are. |
| `FightSkeleton` | `FightPose.cs` | The fight's poses, put on the bones each frame (the render hook, after the hands): - a punch / a kick: wound up, thrown, held a moment, taken back ... |
| `FingerBones` | `FingerShape.cs` | One hand's finger bones on one skeleton: what APE's hand solvers are asked with (Ape/docs/posing.md, "Setting finger joints"), and what they answer put on the pose. |
| `FingerShape` | `FingerShape.cs` | A hand's fingers put in a shape: a sign's, the hand's on the phone, one round a prop. |
| `FirstTouch` | `FirstTouch.cs` | Told of each body as something of ours first asks for its pose in this bone update: before any of its bones is moved, and never of those nothing asks for - most, in a crowd. |
| `FluidSlots` | `FluidSlots.cs` | Which number each liquid's stand-in has: the "leashed" half of its key, not a character's address. |
| `Footing` | `StanceReach.cs` | What somebody stands on, taken before their body's moved late in the frame: their feet, and down on their knees those too. |
| `FreeArms` | `FreeElbow.cs` | The hands start from the swung arm. |
| `GameCamera` | `GameCamera.cs` | The game's camera, read. |
| `GhostKept` | `GhostKept.cs` | The ghost of one hand (or elbow, foot, knee), for the card to pose: its mesh made once and kept, its bones each time. |
| `GhostSkins` | `ElbowHandle.cs` and others | Extracts hand, elbow, leg, and handle meshes from character skins and prepares GPU ghost skinning data. |
| `GrabMath` | `GrabMath.cs` | Helper math for grab strength scaling, world-to-model transforms, left/right zone sides, and paired zones. |
| `GrabRules` | `Physics.cs` | Computes spring drag offsets, tilt and twist targets, slap impulses, and shaft bend clamps for body zones. |
| `HandleLens` | `HandleLens.cs` | A lens the picture's taken through: where it is, the way out of the picture to it, the picture's right and up, how much it takes in (its height, radians) ... |
| `HandleScreen` | `HandleScreen.cs` | Where a handle in the world is on the screen, and how the mouse moves it: by the game's camera, or through the lens of the phone you hold up. |
| `HiddenHead` | `HiddenHead.cs` | The bones of your own head while it's hidden in first person (PovHead.cs hides it): how each was before, and as it was left. |
| `JetLook` | `JetLook.cs` | How someone's liquids look and go: their spots, thickness, aim, power - yours from your settings, a pair's as they sent them. |
| `LegsDrawn` | `LegsDrawn.cs` | Posed legs: each bone as we left it at the very end of the bone update, and as it was drawn after that (Customize+ & co). |
| `LineUpBones` | `LineUpBones.cs` | What two are lined up by: a shaft's bone, a spot's. |
| `LipRest` | `LipRest.cs` | Where a face has its lips by its own skeleton, at rest. |
| `PenisMeasure` | `PenisMeasure.cs` | How thick the penis really is: read from the character's own models (the body mod Penumbra gives them) - the vertices weighted to the shaft bones ... |
| `PosePart` | `HandleGhost.cs` | Limb joint type represented by an interactive pose handle: hand, elbow, foot, or knee. |
| `PoseView` | `PoseView.cs` | A pose to read and to put bones on: one of the game's, or a copy of its bones that nothing else sees. |
| `PosedBones` | `PosedBones.cs` | A bone posed over what the game has there, each frame anew: a mouth, a throat, a hole, the clit. |
| `ShaftWear` | `PenisSoftEve.cs` | Caches per-character skin-read flags recording whether an actor wears Eve's shaft mesh or a bulge bone. |
| `SkinRaces` | `RaceDeformer.cs` | APE shapes the drawn skin. |
| `SoftProfile` | `SoftSpacing.cs` | Your own Customize+ profile: how far it moves each of the shaft's bones. |
| `SoftSpacing` | `SoftSpacing.cs` | The offsets on the shafts of this frame: put on, and taken off again before Customize+ adds its own. |
| `SpotDefaults` | `SpotDefaults.cs` | DPS: the spots as they come, before anybody has set theirs up, and the bones they go by. |
| `Stance` | `PoseView.cs` | Somebody taken to stand somewhere they don't: you, in front of what's out of reach. |
| `StanceReach` | `StanceReach.cs` | One pose and the bones lent to APE for it. |
| `StandInBones` | `StandInBones.cs` | The bones of a stand-in: where a model of our own (a toy, a phone, a leash, a liquid) has them. |
| `StandInFrame` | `StandInFrame.cs` | One of our stand-ins in this frame: found, shown, put somewhere, and what its bones are written with then (StandInBones). |
| `TailFit` | `TailFit.cs` | A tail's skin along its bones (rest pose): every few centimetres, its middle off the bones' line and how far out its skin is - each in the bone that spot moves with's own space. |
| `TailFits` | `TailFit.cs` | Computes and caches cross-sectional centerlines and skin radii along tails and ears so gripping hands wrap the fur. |
| `Target` | `Target.cs` | A part's circle this frame. |
| `TitsData` | `TitsData.cs` | Stores reference upper-body bone rotations and cleavage alignment offsets for breast-holding DPS poses. |
| `Unseen` | `Unseen.cs` | Who's too far from the camera, or off the screen, to be worth posing. |
| `WornLooks` | `WornLooks.cs` | What everybody's drawn with. |

## 4 Features

### Actor

| Class | File | What it is for |
|---|---|---|
| `ActorAnimations` | `ActorAnimations.cs` | Actors locked into the animation you were in: your animation mods' files, remembered as your character loads them, lent to an actor whose mods aren't yours. |
| `ActorCustomize` | `ActorPlugins.cs` | Customize+: somebody's sizes. |
| `ActorGlamourer` | `ActorPlugins.cs` | Glamourer: what somebody wears, and their body. |
| `ActorLook` | `ActorLooks.cs` | Staged state of an appearance being loaded and applied to a spawned actor via Penumbra, Glamourer, and Customize+. |
| `ActorLooks` | `ActorLooks.cs` | What an actor is drawn with that isn't yours: a look put on it, made sure of, given again once another plugin has started again, and taken off it. |
| `ActorNameCollections` | `ActorNameCollections.cs` | The Penumbra collections assigned to actor presets' names: each written down when assigned, and taken back when its actor goes. |
| `ActorOne` | `Actors.cs` | State, offsets, look, and hands for one client-side spawned actor in the Actors panel. |
| `ActorPenumbra` | `ActorPlugins.cs` | Penumbra: which files somebody's drawn with. |
| `ActorPlugin` | `ActorPlugins.cs` | Another plugin, as somebody who asks it things knows it: that it fails is said once, and then not till it has started again. |
| `ActorPresets` | `ActorPresets.cs` | The actor presets: yours, kept in the settings, those of Plappy and Instant Edit, and what one can be made of. |
| `Actors` | `Actors.cs` | Actors of your own (the DPS window's pink tab): characters beside you, on your screen only - each a clone of you, or a look somebody saved to an MCDF file ... |
| `McdfLook` | `ActorLooks.cs` | A look read from an MCDF file: what it wears and its body (Glamourer's own text), its sizes (a Customize+ profile), its mods' manipulations (Penumbra's own text) ... |
| `McdfReader` | `ActorLooks.cs` | Reading MCDF files - the files character sync plugins save a character's look into. |

### Anim

| Class | File | What it is for |
|---|---|---|
| `AnimBy` | `AnimBy.cs` | What of somebody's animation is another plugin's just now (its IPC: Anim.Hold, Anim.HoldPlace, GPose's Timing). |
| `AnimMark` | `AnimStatus.cs` | Status badge category for a Plappy partner animation row in the Right Now view. |
| `AnimPace` | `AnimPace.cs` | Which speed is an animation's own, under the DPS speed and the climax sequence: as it was found - or, while the other plugin that holds them says how fast they play (Anim.Pace) ... |
| `AnimPerson` | `AnimStatus.cs` | Someone your packet goes to: whether they've said yes, the last they said, whether their Plappy runs (null: not known). |
| `AnimRow` | `AnimStatus.cs` | A row of Right Now. |
| `AnimSays` | `AnimStatus.cs` | What a packet of Plappy's says about where it stands: the one who asked (how many take part, when it starts - 0: not yet), or one who said yes (how far they are, why it failed). |
| `AnimSide` | `AnimSync.cs` | A pair's side of it, as their state has it. |
| `AnimStatus` | `AnimStatus.cs` | Where a partner animation of Plappy's stands, in words. |
| `AnimStep` | `AnimStatus.cs` | How far someone who said yes is - numbered as Plappy's packets have it (its JoinStage). |
| `AnimTold` | `AnimSync.cs` | What a plugin of someone's tells others: to whom (sync codes), about which animation. |
| `AnimationSync` | `AnimSync.cs` | Animation sync: another plugin (Plappy) plays an animation on you and pairs at once. |

### Climax

| Class | File | What it is for |
|---|---|---|
| `ClimaxCapture` | `ClimaxCapture.cs` | The capture (dev): while the timeline's test sequence (or /slappy climax test) runs, every frame - after everything of ours has posed the bodies - where the bones that matter are ... |
| `Climaxes` | `Climax.cs` and others | Climaxes: drives player, pair, and GPose/actor climaxes - shaft throbs, cum shots, receiver body reactions, solo build-up, and sync. |
| `HeartArt` | `ClimaxHeart.cs` | Loads resolution-matched embedded UI PNGs and draws pixel-aligned climax heart and button icons. |
| `ShaftOpening` | `Climax.cs` | Computes a character's world-space shaft tip position and direction, including cages, flaccid chains, and custom tips. |

### Cum

| Class | File | What it is for |
|---|---|---|
| `CleanOf` | `CumKeep.cs` | Scope describing whose kept and settling fluids are being wiped clean. |
| `CumAim` | `CumAim.cs` | Aimed: the heart's Cum has a second button - click it, then click where it's to go (on someone's skin, yours, the floor): you come, and every shot's thrown to land there. |
| `CumEyes` | `CumEyes.cs` | Cum on an eye: a blob or a rope landing on (or right by) one of someone's eyes shuts that eye - only that one - with a wince as it lands; near it, a squint. |
| `CumGroup` | `CumGroup.cs` | A group without a DPS: pairs you've added (or who added you) - nothing in anything, just together: each one's shots land on the others, however far (within sight) ... |
| `CumStrand` | `CumStrands.cs` | One five-point rope of flying and skin-pinning cum fluid emitted from a shaft tip. |
| `CumStyle` | `CumStyle.cs` | Each one comes their own way: how thick, how much, how far, how thick the ropes, drops or ropes only, how scattered - your Cum settings for yours ... |
| `Flood` | `CumFlood.cs` | The flood (Cum settings, /slappy flood): the hole opens and it pours out of it - a stream, heavy and slow, in a few gushes, falling under its own weight to the floor ... |
| `FluidLooks` | `CumStyle.cs` and others | Whose look a liquid has, how much of it there may be, and which stand-ins a look has now (CumLooks.cs). |
| `FluidTypes` | `CumStyle.cs` | Identifies fluid stand-in model types and distinguishes full cum-skeleton types from simple drips. |
| `KeptFluid` | `CumKeep.cs` | What's kept, on whom and where: added as it settles, let go of when it's cleaned, too old or too much (KeptDrawing.cs: seen). |
| `KeptFluidSync` | `CumKeepSync.cs` | Kept cum on a pair, the same for everyone: what's on your own body, as your screen shows it, goes to your pairs - each piece by where it sits on your body at rest ... |
| `KeptSyncBytes` | `CumKeepSync.cs` | Packs and unpacks persistent fluid blobs and strands into compact binary pages for pair sync. |
| `LiveLook` | `CumLooks.cs` | What's out now in one look, and the stand-ins it's drawn on. |
| `PullOutRope` | `CumPullOut.cs` | A hole used long enough (Cum settings: Drips after) starts to drip - and, pulled out of, a thick rope of it stretches from the opening to the tip of what was in it: sagging ... |
| `StrandPoint` | `CumStrands.cs` | State, position, velocity, and skin anchor for one point along a simulated cum strand. |

### Dps

| Class | File | What it is for |
|---|---|---|
| `DpsActors` | `Dps.cs` | Lists, names, and targets local and GPose characters for the DPS scene and dropdowns. |
| `DpsBender` | `DpsBend.cs` | DPS: the shaft's bones bent into the spot it's in, each frame (Dps.cs has who's with whom), and what's learnt of the shaft for it: how long it is ... |
| `DpsRates` | `DpsRates.cs` | The DPS window's rows, each with a slider of its own: how fast a hand strokes or fingers, a mouth bobs or licks - while it's going. |
| `DpsRecording` | `DpsRecording.cs` | What the bend does, frame by frame, for a few seconds (/slappy dps log): off unless asked for. |
| `DpsSession` | `Dps.cs` | DPS - the dynamic penetration system: the shaft's bones bent, each frame, so it goes in at a spot on someone and on along the way in there - instead of straight through them. |
| `DpsSide` | `Dps.cs` | A pair's side of it, as they tell it. |
| `DpsSounds` | `DpsSounds.cs` | The DPS's own sounds beyond the impacts and moans: a hand stroking a shaft, a shaft between breasts, fingers pushing in, wet squelches in a hole (more of them, louder ... |
| `DpsSpeeds` | `DpsSpeed.cs` | How fast every DPS on your screen goes, and each animation's own speed under it. |
| `DpsSpots` | `Dps.cs` | Display names, hand constants, and settings accessors for the six DPS interaction spots. |
| `GposeActions` | `Dps.cs` | GPose's "Action" list (the DPS window there): besides a shaft in a spot - a hand's stroke, a hand fingering her pussy or the butthole (which, said outright ... |
| `PosedDps` | `Dps.cs` | GPose: givers and receivers picked by hand (the DPS tab) - any number of givers on a receiver, a giver a receiver too; each giver's one shaft goes to one place |
| `PropShaft` | `DpsProp.cs` | The toy's shaft, for your hands to hold: the stand-in it's on, its joints and tip (world) and how thick. |
| `RestingHands` | `DpsRestHands.cs` | Your free hands resting on the one you're in a DPS with (Settings.DpsRestHands): on their hips, thighs, butt or breasts as APE measured them ... |
| `ShaftNotes` | `DpsBend.cs` | What a shaft in someone tells the rest: the jiggle and its sounds, the opening round it, the mouth. |
| `TestToy` | `DpsProp.cs` | The DPS test prop: a pink toy of its own, on your screen only, to see how your spots take one while you set them up - no second player needed. |

### Expression

| Class | File | What it is for |
|---|---|---|
| `ExprStyle` | `ExpressionStyles.cs` | An expression style: its face (poses mixed, parts of them turned up or down), and how it moves - the eyes' flutter (rolled-up eyes), the jaw and tongue's sway ... |
| `ExpressionCapture` | `ExpressionCapture.cs` | Expression capture (dev): your face as posed now - by a posing tool, say - each face bone's change from its rest pose (the same kind of pose the reactive faces are made of ... |
| `ExpressionPreviews` | `ExpressionPreviews.cs` | Builds and animates the named reactive and idle expression styles by blending facial regions. |
| `ExpressionStyles` | `ExpressionStyles.cs` | The styles there are, and what goes by which one it is. |
| `FaceBeat` | `ExpressionStyles.cs` | Two poses per preview. |
| `FaceDemo` | `ExpressionStyles.cs` | The dev's demo: a style on you a while, thrusts and a climax faked - or all of them, one card after another. |
| `FacePreview` | `ExpressionStyles.cs` | Accent bone deltas, per-bone face regions, and beat rhythm that animate a two-pose expression style. |
| `FaceRegion` | `ExpressionStyles.cs` | Facial bone group (eyes, brows, cheeks, mouth, or tongue) blended independently during expression previews. |
| `HeldFaces` | `Expressions.cs` | Expressions from the phone: the game's own face poses (its "facial/pose/..." animations - what the expression emotes play, as VFXEditor lists them) ... |
| `MovingStyles` | `ExpressionStyles.cs` | The style everybody wears, as it is this frame. |

### Face

| Class | File | What it is for |
|---|---|---|
| `FaceBones` | `FaceBones.cs` | A face's bones by name: which of them are the mouth's, the cheeks' and the rest's, which an expression shows on and which it leaves alone. |
| `FaceCapture` | `FaceCapture.cs` | /slappy face capture (dev): a small window listing the game's face poses (as the phone's expressions), and a capture session while it's open. |
| `FaceChoice` | `FaceFacts.cs` | A DPS's own face as somebody has it set. |
| `FaceFacts` | `FaceFacts.cs` | All that's so of one person this frame that their face goes by. |
| `FaceLayers` | `FaceDynamics.cs` | Prepare the small overlay poses once. |
| `FaceMood` | `Faces.cs` | Per-actor facial expression state holding arousal, active styles, reaction flashes, and motion data. |
| `FaceMotion` | `FaceDynamics.cs` and others | Advances per-frame facial motion curves for idle expressions, voice energy, gaze, jaw, and tongue sway. |
| `FacePoseExport` | `FacePose.cs` | The Face window's Export Pose: your face as it's worn, saved as a .pose file that Brio and Anamnesis load as an expression - the head and the face's own bones, nothing else ... |
| `FacePoses` | `FacePoses.cs` | The reactive faces' poses (made from the game's own face animations, recorded): each face bone's change from its rest pose - its move, its turn ... |
| `FaceReasons` | `FaceFacts.cs` | What everybody's face goes by, found out in one place, once a frame. |
| `FaceRecorder` | `FaceRecord.cs` | /slappy face record (dev): your face and body - and your target's, if you've one - as the game's animations move them, written down 20 times a second while it's on ... |
| `FaceSaid` | `FaceSaid.cs` | What pairs are told of a face, and what's heard of theirs: a DPS's own and the idle one. |
| `FaceWork` | `FaceWork.cs` | One face while it's put on, a part after the other: what the game has it doing, that taken off, the steady face or a style, the reactions, a sign's or a prop's, the response ... |
| `FaceWrite` | `Faces.cs` | Snapshot of last-written and post-Customize+ facial bones, head shift, and lip landmarks for one actor. |
| `Faces` | `Faces.cs` | Everybody's face: which moods there are, a frame on each, and worn. |
| `WornIdle` | `FaceFacts.cs` | The idle face somebody wears now: an expression picked, or only a sign's, a prop's or a drink's. |

### Fight

| Class | File | What it is for |
|---|---|---|
| `Fight` | `Fight.cs` and others | Runs the consensual melee mini-game: invitations, attacks, blocking, knockouts, damage numbers, and input capture. |
| `FightData` | `FightData.cs` | Precomputed bone lists, hip heights, and fall/death keyframe rotations for fight knockouts. |
| `FightRules` | `Fight.cs` | The fight: a silly minigame between pairs. |
| `FightSparring` | `FightSparring.cs` | The one of your own you fight: an actor, which takes your hits and does nothing back - beaten, it's out of the fight, lies there a moment and gets up - or (dev) your test copy ... |

### Game

| Class | File | What it is for |
|---|---|---|
| `GameList` | `GameList.cs` | Whom the props ask: every game there is. |
| `GameRoom` | `GamePanels.cs` | Where a game's things may be on the screen: 16 to 9, in the middle of it, however wide it is. |
| `GameScreen` | `GameScreen.cs` | The screen while a game's on: its middle, and the game's own bars out of the way. |
| `IEveryGame` | `GameList.cs` | What's done for all the games at once. |

### Grab

| Class | File | What it is for |
|---|---|---|
| `BreastShape` | `GrabTits.cs` and others | Measures breast centers, front grip vertices, and cleavage geometry, and tracks the lead pair per shaft for titjobs and Grab Tits. |
| `GrabCircles` | `GrabCircles.cs` | Collects on-screen grabbable body-part and hair-lock circles for nearby eligible characters. |
| `GrabMesh` | `GrabMesh.cs` | Caches skin mesh picks during hover and drag and slides resting hands across skin, breasts, and butt. |
| `GrabTits` | `GrabTits.cs` | Grab Tits (the DPS row's Tits: Grab Tits / Titjob): both your hands on a pair of breasts - your target's (a pair, your test copy, an NPC), or your own with nobody targeted ... |
| `GrabbedBreasts` | `GrabTits.cs` | Publishes the active Grab Tits pairs from the UI thread for the bone update to read. |

### Hand

| Class | File | What it is for |
|---|---|---|
| `Acting` | `Hands.cs` | Thread-local context naming which actor and hand slots the current pose or input pass operates on. |
| `ArmRun` | `Hands.cs` | What the arm keeps between poses, including the arm and grasp shown to pairs. |
| `DpsFingers` | `HandDps.cs` | Determines whether a hand DPS on a character should finger a pussy or anus rather than stroke a shaft. |
| `GhostRun` | `Hands.cs` | Where the ghost started and when its fingers last fitted the skin. |
| `GripState` | `HandPoserFingers.cs` | The fingers: as an example has them, round something by its size, on the skin as it is. |
| `HandDps` | `HandDps.cs` | DPS into a hand (left hand / right hand spots): the hand's owner's game takes hold of the shaft with that hand - the arm reaching it, the fingers round it as any grip on a penis ... |
| `HandFrame` | `Hands.cs` | What the hands have posed so far this frame. |
| `HandGrabs` | `Hands.cs` | Starts, parks, and ends live and test hand grabs in hand mode. |
| `HandGrips` | `Hands.cs` | Initializes and updates per-frame hand grip points along shafts, loose chains, toys, and skin spots. |
| `HandHold` | `Hands.cs` | Live state of one hand's active hold, grip, slap, leash, or skin rest on a target actor and zone. |
| `HandInHand` | `HandHolding.cs` and others | Computes meeting palm positions, orientations, and finger poses for side-by-side and face-to-face hand holding. |
| `HandLife` | `HandLife.cs` | The little a hand held up moves by itself: it sways, it's behind when the body moves, it goes a little with what the animation does. |
| `HandModes` | `Hands.cs` | Manages toggleable hand grab modes: up/down group mirror and persistent hand lock. |
| `HandOverlay` | `Hands.cs` | Captures per-frame arm, palm, tube, and skin debug data and draws the hand debug overlay. |
| `HandPlace` | `HandPlaceData.cs` | The arm the examples were made for. |
| `HandPlans` | `Hands.cs` | Assigns left or right hands to grab targets and checks arm reach and loose-chain slack. |
| `HandPoser` | `HandPoser.cs` and others | Poses the hands of one character on whatever they hold: where the palm goes (HandPoserAim.cs), the arm to it, the fingers round it (HandPoserFingers.cs) ... |
| `HandPreview` | `HandPreview.cs` and others | Schedules, solves, skins, and renders hover ghost hand previews showing where a grab would land. |
| `HandPreviewPlan` | `HandPreview.cs` | The same planner chooses the hands for a grab. |
| `HandReach` | `Hands.cs` | Temporarily releases held hands that move out of reach or angle and re-attaches them when back. |
| `HandRelease` | `Hands.cs` | Reasons a held hand transitions into releasing and optionally lets its pulled body part spring back. |
| `HandSet` | `HandSolve.cs` | One character's hands while they're posed (ApplyHandSet): whose, on which pose, and what the body was made ready with. |
| `HandSetBones` | `HandSetBones.cs` | The bones a set of hands takes up and leaves: put back as the game had them before it's posed, noted after. |
| `HandSlots` | `HandSlots.cs` | Somebody's two hands and what each of them has. |
| `HandSolve` | `HandSolve.cs` | One hand of a set on its way onto what it holds: what one part of the work finds out and a later one needs. |
| `HandSpot` | `Hands.cs` | Where a hand landed on the skin and how it slides from there. |
| `HeldPart` | `Hands.cs` | Where the hand holds the part and how it was pulled before the hand went away. |
| `Holds` | `Hands.cs` and others | Who has each hand. |
| `JoinedHands` | `Hands.cs` | How this hand meets the other person's, including the poses with an arm round them. |
| `Leading` | `HandHolding.cs` and others | Coordinates leading pairs, NPCs, and actors by the hand, leash, or tail, including spacing, swaps, and walk packets. |
| `LiveHands` | `Hands.cs` | "Grab with hands": your own character reaches out and grabs the part with a hand - the arm bends to put the palm just off the surface, facing it, and the fingers curl. |
| `LooseGrip` | `Hands.cs` | What the hand keeps as it wraps around an ear, a tail or a lock of hair. |
| `PartGrip` | `HandPoserAim.cs` | Where the palm goes, by what's held. |
| `PlacedHand` | `HandPlaceArm.cs` | One hand moved off where it comes: how far it's got, and its arm. |
| `PlacedHands` | `HandPlaceArm.cs` | A hand moved by its handle - a sign's, a toy's: the hand goes just where it's put and turned just as it's turned; the elbow, the collarbone and the upper body follow the guide. |
| `PlacedPose` | `HandPlaceArm.cs` | An arm as worked out: the elbow's way off the shoulder (model space), the collarbone's turn (in the chest's frame), the upper body's twist, lean, side (radians). |
| `ShaftGrip` | `Hands.cs` | Where the hand grips the shaft and how it moves. |
| `SlapRun` | `Hands.cs` | One slap from the click to the arm coming home. |
| `StrokeSettings` | `HandDps.cs` and others | Accesses per-hand stroke settings and defines edit bounds for hand DPS positioning and elbow roll. |
| `ToyGlide` | `HandPlaceArm.cs` | A pair's toy between what they say of it (~10 times a second): played back a moment late, from each to the next in the time it took them - as their phone is (PhoneGlide.cs). |
| `Tube` | `HandSolve.cs` | A shaft, an ear, a tail or a lock of hair as the hand round it takes it, in the hand's owner's model space. |

### Idle

| Class | File | What it is for |
|---|---|---|
| `IdleExpressions` | `IdleExpressions.cs` | Builds the catalog of idle facial expressions with icons, motion gestures, durations, and baked bone poses. |
| `IdleFaces` | `IdleFaces.cs` | Idle faces: what's set of one, and which expression that has a face's parts wear. |
| `IdleLids` | `IdleExpressions.cs` | Left and right eyelid bone deltas split out of the blink pose for winking idle expressions. |
| `IdlePose` | `IdleFacePoses.cs` | Pre-captured facial bone deltas from in-game expressions used to build the idle expression catalog. |
| `IdleWearers` | `IdleWearers.cs` | Who wears which idle face, and whether it goes on through an emote: yours, a pair's, one given for a shot, only a sign's or a prop's. |

### Kept

| Class | File | What it is for |
|---|---|---|
| `KeptAnchor` | `KeptPieces.cs` | Where a kept point sat on the body at rest - its spot, its facing, whether that was the skin itself or something worn, which piece it was in, and ... |
| `KeptAnchors` | `KeptAnchors.cs` | Where on a body a kept point goes, in this reading of its skin or in another. |
| `KeptBlob` | `KeptPieces.cs` | One persistent fluid blob stuck to a character's skin or lying on the floor with its rest anchor. |
| `KeptDrawing` | `KeptDrawing.cs` | The kept cum's stand-ins: which has whose colour, for whose body, and what's on their bones this frame. |
| `KeptGroup` | `KeptPieces.cs` | Collection of persistent fluid blobs and strands grouped on one character or on the floor. |
| `KeptOwners` | `KeptOwners.cs` | Whose body cum is kept on: known by a number that stays theirs while the body comes and goes, and where that body is now. |
| `KeptPiece` | `KeptPieces.cs` | A blob or a strand. |
| `KeptPoint` | `KeptPieces.cs` | One settled point along a persistent fluid strand, anchored on skin, on the floor, or hanging. |
| `KeptStore` | `KeptStore.cs` | Everything kept: in groups, by whose body it's on or which bit of floor, and in the order it came. |
| `KeptStrand` | `KeptPieces.cs` | One persistent multi-point fluid strand that drapes across a character's body or floor. |

### Kiss

| Class | File | What it is for |
|---|---|---|
| `KissBones` | `Kiss.cs` | The lean and the legs both leave a record, even when a mouth moved for something else. |
| `KissFrame` | `KissFrame.cs` | (The bone update) the kisses, and what's posed after them in the same go: a mouth in a DPS, crouching, breasts, legs, phones and hands. |
| `Kissing` | `Kiss.cs` | The kisses on screen, including the ones still easing out. |
| `Lips` | `Kiss.cs` | Your kiss or an actor's. |
| `Stances` | `KissLegs.cs` | APE chooses how to stand or kneel to reach a spot. |

### Lead

| Class | File | What it is for |
|---|---|---|
| `LedAnimation` | `LeadWalk.cs` | Caches ActionTimeline keys and detects idle, swimming, and turning animations for led characters. |
| `LedOne` | `LeadWalk.cs` | Per-actor movement, draw-offset, jump, ground, and animation state for a character being led or watched. |
| `PairHolds` | `LeadSwap.cs` | Checks whether a paired player is holding your hand, leashing you, or dragging your tail. |
| `WalkHold` | `LeadWalk.cs` | One per hold, in the order they were taken into account. |

### Lean

| Class | File | What it is for |
|---|---|---|
| `GripWork` | `LeanFingers.cs` and others | Maps RP prop types, poses, and secondary hand interactions to hand grip descriptors. |
| `LeanAgain` | `LeanAgain.cs` | A hand that lay on something and was wanted for a moment - a lighter, a pack, a spoon, a bottle to pour from, a slap: back to the same spot once that's gone. |
| `LeanFingers` | `LeanFingers.cs` | Computes flat-palm finger poses and wrist placement for hands resting or leaning on surfaces. |
| `LeanFrame` | `LeanFrame.cs` | The UI step brings the hands, the body and the mouse together. |
| `LeanHand` | `LeanHand.cs` | A hand on whatever's there: a wall, a table, its edge, a rail. |
| `LeanHandles` | `LeanHandles.cs` | Draws interactive screen handles for sliding resting hands, swinging elbows, and positioning feet when leaning. |
| `LeanMath` | `LeanMath.cs` | What a body with a hand on something is worked out from (SurfaceBody.cs has whose, and when): where to stand for it, how little of a bend gets the hand there ... |
| `LeanPicker` | `LeanPicker.cs` | Probes world geometry under the mouse to pick, drag, and rotate surface spots where hands can lean. |
| `LeanPlans` | `LeanPlans.cs` | Evaluates candidate hand and grip orientations to plan reachable flat-surface and bar leans. |
| `LeanPoses` | `LeanPoses.cs` | What the props' arms ask of a hand lying on something. |
| `LeanPreview` | `LeanPreview.cs` | Poses and renders a ghost hand preview showing where a hand will rest when leaning on a surface. |
| `LeanSaid` | `Leans.cs` | Synced state of one leaning hand including offset, surface normal, finger bends, and optional bar or elbow angle. |
| `LeanSpot` | `LeanSpot.cs` | What's under the mouse: a spot, its facing, and what's round it. |
| `LeanSpots` | `LeanSpots.cs` | Analyzes depth-probed world geometry patches to find flat surfaces, edges, and bars for hand leans. |
| `LeanView` | `LeanView.cs` | Where to look, and what of someone's skin can be in the way. |
| `Leans` | `Leans.cs` | Stores active surface-leaning hands per actor, tracks GPose hand transfers, and serializes leans for pair sync. |

### Leash

| Class | File | What it is for |
|---|---|---|
| `LeashArms` | `Leash.cs` and others | Poses leash-holding fists, carried leashes, handcuffs, and neck-bending animations for holders and leashed actors. |
| `LeashLine` | `Leash.cs` | Leashes: each one clipped on someone is a line - its handle in one of your hands (up to 3 a hand, 6 in all), them walking off to that side of you ... |
| `LeashPoints` | `LeashPoints.cs` | Resolves world attachment points for collars, nipple clamps, cuffs, plugs, rings, and minions on character bodies. |
| `LeashReach` | `Leash.cs` | Animates the clip-on reach sequence, kneeling for low targets, and character turning before attaching a leash. |
| `LeashRopes` | `Leash.cs` and others | The leash (/slappy leash while holding hands): the hand you hold with holds a leash instead - the hand closes in a fist round the leash's handle ... |
| `LeashTune` | `LeashPoints.cs` | How a holder's leashes sit (their Dev-window tuning) - sent with their leashes, so everyone draws them the same as on the holder's screen. |
| `LeashYanks` | `Leash.cs` | Drives leash yank impulses, stagger animations, chain audio, and arm recoil for holders and leashed actors. |
| `Leashes` | `Leash.cs` and others | Tracks active, carried, balloon, and GPose leashes and builds leash line snapshots for rendering and sync. |
| `SkinSpotPicker` | `LeashSpot.cs` | Of the skin near the mouse, the nearest point on the front layer across all the bodies. |

### Mod

| Class | File | What it is for |
|---|---|---|
| `MetaEdit` | `ModMeta.cs` | One IMC attribute or atrx visibility edit declared by a Penumbra mod option. |
| `MetaGroup` | `ModMeta.cs` | One option group from a Penumbra mod's metadata, including its type, options, and IMC target. |
| `MetaOption` | `ModMeta.cs` | One option within a Penumbra mod group with its priority, bitmask, and meta edits. |
| `ModMeta` | `ModMeta.cs` | Cached parsed metadata for a Penumbra mod folder used to find options that hide gear attributes. |
| `ModOptions` | `ModOptions.cs` | Inspects worn gear attributes and picks the least-intrusive Penumbra mod option that hides a piece. |
| `PartialModel` | `ModOptions.cs` | the gear model as worn, to weigh a pick by: its attribute names, those on now, its clothing pieces (each submesh's attributes ... |
| `PartialPiece` | `ModMeta.cs` | Equipment slot, primary ID, variant, and race code identifying one worn gear item. |
| `PartialSwitch` | `ModOptions.cs` | the options switched (your collection may change before redress): whose setting each went into - ours, or Glamourer's - ... |
| `PutBack` | `ModOptions.cs` | Action to take on redress for a temporary Penumbra mod option switched during partial undressing. |

### Pair

| Class | File | What it is for |
|---|---|---|
| `DuoGoal` | `PairEmoteMotion.cs` | Target wrist pose, palm facing, and finger shapes for one hand in a duo emote. |
| `DuoKind` | `PairEmotes.cs` | Two-player synced hand and social emotes such as high five, handshake, rock paper scissors, and mirror. |
| `DuoPose` | `PairEmoteMotion.cs` | Combined left and right hand goals and facial expression index for one participant in a duo emote. |
| `DuoStage` | `PairEmotes.cs` | Handshake lifecycle stage of a synced duo emote: invited, joined, playing, or declined. |
| `DuoState` | `PairEmotes.cs` | Synced state, timing, and local actor preview info for an invited or playing duo emote. |
| `PairEmotes` | `PairEmotes.cs` and others | Coordinates synced two-player emotes, invitations, consent prompts, previews, and per-frame arm posing. |
| `PairHand` | `PairMove.cs` | A sign's hand before its edit (the body's frame, metres): what its edit turns it round - the wrist, or what the sign touches -, the wrist off that ... |
| `PairSounds` | `PairAudio.cs` | Which of the pairs are heard: muted one by one, by their group or all of them, as this character has it. |
| `Pairs` | `Pairs.cs` | Who around you is a pair, and whose a character is: by their sync code, by their character's hash, by where it is. |

### Penis

| Class | File | What it is for |
|---|---|---|
| `PatHands` | `PenisPat.cs` | A hand DPS on a flaccid penis: it can't be made erect, so it isn't stroked - it's tapped. |
| `PenisModes` | `PenisMode.cs` | Whose penis is what: read off the body itself, not set - the skin read for each one (what's worn now) tells which shaft its penis skin hangs on: the erect one ... |
| `ShaftTips` | `PenisTipPick.cs` and others | Resolves clicked shaft tip positions, Customize+ tip offsets, and synced tip settings for erect and flaccid shafts. |
| `Shafts` | `PenisPat.cs` and others | Simulates erect and soft shaft stiffness, Eve shaping, patting knockbacks, and soft-shaft diagnostics. |

### Phone

| Class | File | What it is for |
|---|---|---|
| `CrowdLooks` | `PhoneCrowd.cs` | Those looking, turned to the camera: as much of them as it takes - the eyes and head, then the back, then the hips over planted feet - as you turn to it yourself. |
| `CrowdOne` | `PhoneCrowd.cs` | Someone in the list, and what you've given them for the shot. |
| `Phone` | `Phone.cs` and others | The selfie phone (/slappy phone): a phone in your left hand, held up. |
| `PhoneBodies` | `Phone.cs` and others | Tracks per-actor phone holder animation state and crowd gaze targets while phones are out. |
| `PhoneCamera` | `PhoneCamera.cs` | The phone's camera. |
| `PhoneCaption` | `PhoneCaption.cs` | The text on a shot: a see-through black bar right across it, white text in its middle. |
| `PhoneCollision` | `PhoneCollision.cs` | The phone out: the camera goes through walls, floors and whatever else is in its way - it was pushed in at you by them. |
| `PhoneControls` | `PhoneStick.cs` | Putting the phone away lets go of the bar and the stick, even with the game's UI hidden. |
| `PhoneCrowd` | `PhoneCrowd.cs` | The people around, picked in the phone's own list (PhoneCrowdUi.cs) to look at its camera - and a hand sign and a face each, if you give them one. |
| `PhoneFaces` | `PhonePoses.cs` | What you do for the shot: a hand sign of the hand the phone leaves free, and whose face is shown - the sign's own, the one you wear or one of the game's. |
| `PhoneFlipCamera` | `PhoneFlipCamera.cs` | Experimental camera hook (currently unwired) that overrides the selfie view matrix so the horizon rolls with flips. |
| `PhoneGlide` | `PhoneGlide.cs` | A pair's phone between what they say of it (~10 times a second): played back a moment late, going from each spot to the next in the time it took them ... |
| `PhoneHolder` | `PhoneMotion.cs` | Per-actor arm rise, hand-swap, spine twist, gaze, and selfie-stick pose state while holding a phone. |
| `PhoneLight` | `PhoneLight.cs` | The phone's light: a light only you see (made on your own game, nothing sent), on the phone while its camera's up - your face lit in a selfie like a phone screen / ring light ... |
| `PhoneModel` | `Phone.cs` and others | Constants, grip geometry, and angle-unwrapping helpers for the handheld phone and selfie stick models. |
| `PhoneMouse` | `PhoneMouse.cs` | What's kept of the mouse from the game: the selfie's right button, and the wheel while the crouch key's held. |
| `PhonePoser` | `Phone.cs` and others | Poses phone-holding arms, selfie sticks, head gaze, and crouching each frame for you and your pairs. |
| `PhoneSaid` | `PhoneGlide.cs` | What's said of yours: small sways left out while it's held still, all of it while it moves. |
| `PhoneShape` | `PhoneShape.cs` | The shot's shape, and where it is on the screen. |
| `PhoneShot` | `PhoneFraming.cs` | The offset is from the head. |
| `PhoneSnap` | `PhoneSnap.cs` | The shutter: a picture of just the shot - what's inside the frame, no black edges, none of any plugin's windows (it's taken before they're drawn) ... |

### Props

| Class | File | What it is for |
|---|---|---|
| `Access` | `RpScene.cs` | Cross-actor prop operations that require pair permission from the host. |
| `ActorPose` | `RpScene.cs` | Grip positions are palm contact targets before this layer runs. |
| `Art` | `RpLook.cs` | The pattern poured on a coffee. |
| `Assist` | `RpSmoking.cs` | Smoking: how a cigarette's held (easy, raised by the face, pinched - either way round, cupped to the mouth), hung from the lips with the hands free, and lit - in the lips ... |
| `BallGame` | `RpBallGame.cs` and others | Runs hoop and dartboard RP mini-games, managing stand placement, aiming marks, catches, scoring shouts, and dart rounds. |
| `BarSips` | `RpAtTheBar.cs` | Drives the bar-drinking sequence that rests a hand on a placed glass, lifts it to sip, and sets it back. |
| `Bartending` | `RpAtTheBar.cs` and others | Pours recipe ingredients and top-ups from lent bottles into a glass and applies drink toppings. |
| `BodyRoom` | `RpClear.cs` | How far someone's body comes out, height by height, off the middle of their shoulders and the way their chest faces: for a box, a pack of six to be held clear of it. |
| `Cue` | `RpCues.cs` | The host owns AVFX playback. |
| `DragRun` | `RpDrag.cs` | One as it's being done: when what happens, from the moment it's at the lips. |
| `DragSaid` | `RpDrag.cs` | What's said of one, to do it and to tell pairs of it: how long it's drawn on in all (seconds; 0: not settled - held on to, or up to here), how many times over ... |
| `DragWay` | `RpDrag.cs` | How one kind's smoked. |
| `DrinkDress` | `RpLook.cs` | What's on a drink, besides what's shown or not: froth and its colour, a pattern, the colours of the rest. |
| `DrinkLevel` | `RpLevel.cs` | A drink that stays level as its glass tips. |
| `DrinkPaint` | `RpLook.cs` | How a drink and all that's on it is coloured (linear light). |
| `DrinkSips` | `RpTip.cs` | One go at a drink, from its lip being at yours to its leaving them: mouthful after mouthful, for as long as it's held on. |
| `DrinkTables` | `RpLook.cs` | Writes liquid gradient, foam, latte art, and garnish colors into a drink prop's material color tables. |
| `DrinkTip` | `RpTip.cs` | Drinking from a glass goes by how it's tipped, never by a clock: it's over far enough that what's left is at the lip, and what's left is what it still holds, held so. |
| `Ears` | `RpEars.cs` | SlappyEars.dll is loaded once there's something to hear. |
| `Effect` | `RpScene.cs` | One active prop visual or sound effect cue with its age in seconds. |
| `EffectCues` | `RpCues.cs` | Computes drink capacities, world socket positions, and AVFX cues for pouring, smoking, and vaping props. |
| `FaceCue` | `RpScene.cs` | Facial expression and gaze weights emitted by the prop scene for one actor. |
| `FlameDrag` | `RpSharing.cs` | A lighter or a match drawn away from where it's held. |
| `FxKey` | `RpScene.cs` | Unique identifier for one active prop effect channel, serial, and cycle. |
| `GlassIce` | `RpIce.cs` | Ice in a glass: each cube's a bone. |
| `GlassTops` | `RpTops.cs` | Toppings are parts of the glass itself, a bone each: shown or shrunk to nothing. |
| `Grips` | `RpGripsKept.cs` | How a hand holds something is looked for - a pack, a cigarette between the fingertips: thousands of ways the fingers could be, ten thousandths of a second each. |
| `Hand` | `RpScene.cs` | Which hand of a character holds or uses an RP prop. |
| `HeldThings` | `RpBookHold.cs` and others | Defines pose names, dye presets, and holding behavior for handheld props such as books, bubbles, bags, and gym gear. |
| `HoseRope` | `RpHose.cs` | A hookah's hose: from the mouthpiece in somebody's hand to where it goes into the hookah, hanging between the two, lying on whatever's under it. |
| `IPropConsent` | `RpSharing.cs` | Consent checks for whether pairs may pour into, light, hit, or feed your character with RP props. |
| `Jittery` | `RpJittery.cs` | Too much coffee, in the game: a heel that won't stay down, hands that shake - what they hold, too -, shoulders up, a head that's everywhere at once, wide eyes. |
| `LooseLooks` | `RpWeapon.cs` | What a look's files are for a loose weapon: written, given to Penumbra for everybody, taken back. |
| `OutBody` | `RpPassOut.cs` | One person's, as it's shown. |
| `Part` | `RpRig.cs` | Local translation, rotation, and scale transform for one bone or sub-part of an RP prop. |
| `PassedOut` | `RpPassOut.cs` | Passed out: too many of them (RpSleepy.cs), or because they say so. |
| `PhoneInHand` | `RpPhone.cs` | The phone in a hand that had a prop. |
| `PlacedBoxes` | `RpPlacedPick.cs` | The boxes there are this frame, and which of them the mouse is on: looked for anew only when they or the mouse have moved. |
| `PlacedProps` | `RpPlaced.cs` | Tracks prop placement, sliding, distance timeouts, and rest expiry for props set down in the world. |
| `PlainLooks` | `RpBaking.cs` | Parses and formats baked static-model look keys for stationary RP props. |
| `PlainModels` | `RpBaking.cs` | What's only standing there needs no bones: after a few seconds of nothing it's drawn with a plain model of itself, as it is just then (PropBaker.cs) - on one bone ... |
| `Pose` | `RpScene.cs` | Position and rotation of a prop or body socket in the prop scene. |
| `PourState` | `RpCues.cs` | Frame snapshot of bottle and glass fill levels, poured volume, bottle grip, and stream VFX cue. |
| `Prop` | `RpScene.cs` and others | Live runtime state of one RP prop instance, including its owner, fill, heat, and pose. |
| `PropArms` | `RpMotionData.cs` | Worked out offline ("Rp prop animations"): the arm a prop's held with and the one it's at the lips with - the easiest pair with the least turning between them. |
| `PropAtLips` | `RpMotion.cs` | What of a prop's at the lips, and how far off them a hand has it. |
| `PropBaker` | `PropBaker.cs` | A prop's finished model as it is this moment, made a plain one: every point where its bones have it, all of it on one bone, what isn't there left out ... |
| `PropBench` | `RpPropCount.cs` and others | Dev benchmark and draw-hook counter that tracks spawned, loaded, visible, and game-rendered RP props. |
| `PropBones` | `PropBones.cs` | A prop's model, bone by bone. |
| `PropCalm` | `RpCalm.cs` | What stands or lies there with nothing going on, yours and your pairs': worked out once, and put there again just as it was from then on ... |
| `PropDoings` | `PropDoings.cs` and others | Coordinates player RP prop actions, equipping, hold-to-act presses, auto-loops, bar sips, and bartending. |
| `PropDyes` | `RpPurseHold.cs` | Four-zone hex dye presets, color conversion helpers, and persistence for dyeable RP props. |
| `PropEffects` | `PropEffects.cs` | What props do beside being there: smoke, steam, flames, sparks and ash, soap bubbles, a pour, a camera's flash, what's heard of them. |
| `PropExchanges` | `RpSharing.cs` and others | Tracks per-prop exchange state, offer button fades, and feed answers. |
| `PropFaces` | `RpFaces.cs` | The face with a prop: lips to a glass's rim and round a cigarette, cheeks drawn in on a drag, blown out after, the mouth stretched for lipstick and pressed together when it's on ... |
| `PropFiles` | `RpFiles.cs` | Call once when creating a local temporary collection. |
| `PropFlash` | `PropFlash.cs` | A camera's flash: a model of its own, a stand-in as the props are. |
| `PropFlights` | `RpTumble.cs` | A prop that lands upright keeps its longer viewing distance and its timer after we stop telling pairs how it flew. |
| `PropGhost` | `RpGhost.cs` | A prop being put down: a ghost of it - the hand previews' own - where the mouse is, as it'll stand or lie there. |
| `PropGround` | `RpMore.cs` | How high it is under a prop: looked for now and then, a hand's breadth at a time, and kept. |
| `PropHands` | `PropHands.cs` and others | The arms that hold a prop: the arm to it, the fingers round it, the hand as it ends up. |
| `PropHeads` | `RpHead.cs` | The head tipped back to drink - a little for a sip, more for the last of a glass - and to blow smoke up and out; down to a flame. |
| `PropKeys` | `RpPlaced.cs` | Generates unique sync keys and a per-session host tie-breaker ID for shared RP props. |
| `PropLife` | `RpMotion.cs` | The little there always is in an arm that holds something: it sways, it's behind when the body moves, it goes a little with what the animation does with it ... |
| `PropMakers` | `PropMakers.cs` | Who put each prop there in the first place. |
| `PropMessages` | `RpSync.cs` and others | Tracks per-prop sync history from paired players, deduplicating actions, drink mixes, and fill updates. |
| `PropModels` | `RpWeapon.cs` | What a prop, a leash, a toy, a liquid is drawn with, by whose it is and what for: a loose weapon, or a stand-in where that can't be. |
| `PropMotion` | `RpMotion.cs` | A prop's way from where it is held to the lips and back: how far along it is, and the arm for it, worked out by APE. |
| `PropMouth` | `RpMotion.cs` | What of a prop goes to the lips: how far along its up from the held spot, and how far out from its middle there (a glass's rim). |
| `PropMouths` | `RpMouth.cs` | Where a face's lips meet: the spot a cigarette goes in at. |
| `PropNames` | `RpBallHold.cs` and others | Provides display names, pose labels, tooltips, and dye palettes for RP props such as balls, vapes, and drinks. |
| `PropOver` | `PropOver.cs` | A prop on its way from where it was - in a hand, between the lips - to where it is now. |
| `PropOwners` | `RpMore.cs` and others | Arbitrates shared RP prop ownership across pairs by touch counters and adopts props on interaction. |
| `PropPack` | `PropPack.cs` | The props' pack: unpacked and read, or why it couldn't be; what each kind is made of; the files a prop's look is drawn with. |
| `PropPicture` | `PropEffects.cs` | The game's picture, for what's drawn in it. |
| `PropPours` | `PropPours.cs` | A drink on its way down - poured, or out of a glass turned over: bits of it that fall by themselves (RpStream.cs), drawn see-through (PictureFrames.cs). |
| `PropRig` | `RpRig.cs` | Static geometry, sockets, container profile, and animation metadata loaded for one RP prop type. |
| `PropRoom` | `RpRoom.cs` | Room for the props' models: the game has only so many objects, everyone's around among them. |
| `PropScene` | `RpActions.cs` and others | Single-threaded simulation authority managing RP prop instances, actor poses, actions, effects, and face cues. |
| `PropSharing` | `RpFeed.cs` and others | Manages sharing, handing over, lighting, pouring into, and feeding RP props between paired players. |
| `PropSight` | `RpUnseen.cs` | Whose props nobody sees now: too far off, or off the screen. |
| `PropSmoke` | `PropSmoke.cs` | Smoke off a lit cigarette's tip, a drag blown out, a vape's cloud, the bubbles in a fizzy drink, a lighter's flame: what's let go of into the air (SmokeAir.cs) ... |
| `PropSoap` | `PropSoap.cs` | Soap bubbles in the game: off whoever's blowing them, drawn with the smoke (Aftertouch's Bubble), burst on what's there - a wall, the floor, someone, a hand. |
| `PropSounds` | `PropSounds.cs` | What props are heard doing: a lighter struck and shut, smoke breathed out - in a man's breath or a softer one, by the body they've on (as it's drawn: Glamourer's ... |
| `PropSparks` | `PropSparks.cs` | Ash knocked off a cigarette: flakes of it coming down, a few sparks that go out on the way, a breath of dust. |
| `PropSteam` | `PropSteam.cs` | Steam off what's hot: a cup of coffee, tea, chocolate - thin curls off the top of it, less and less as it cools (Prop.Heat). |
| `PropThroats` | `RpThroat.cs` | A swallow, on the neck: its bone tipped about the nape, so the front of the throat goes up and down again while the nape stays, and a little deeper as the mouthful goes past ... |
| `PropTurns` | `PropTurns.cs` | How a thing is turned: stood up, or from two ways of its own to two others. |
| `PropWait` | `PropDoings.cs` | One of each at a time. |
| `PropWaits` | `PropDoings.cs` | Tracks pending two-prop or sequential actions waiting on model load, lighter lighting, or cigar cutting. |
| `Props` | `RpProps.cs` | RP props: drinks, smokes, flowers, a microphone, a camera... held, put down, poured, drunk from. |
| `PropsDrawn` | `PropsDrawn.cs` | (The bone update) each prop put where it is: in the hand as that's ended up, or where it was put down - with what's in it, on it, hanging off it. |
| `PropsFrame` | `PropsFrame.cs` | What goes on with the props in a frame, and in what order: in the UI's step who's gone, what's put away, whose have a model; in the bone update the heads, the arms ... |
| `PropsKept` | `PropsKept.cs` | Yours, from one place to the next: the game takes every object away between them. |
| `PropsSeen` | `PropEffects.cs` | The props there are and who's by them, as the effects are told of it: they ask nobody else. |
| `PurseHold` | `RpPurse.cs` | What a bag hangs from, this moment. |
| `PurseLimb` | `RpPurse.cs` | A leg, a hip: something it can't go through. |
| `PurseSwing` | `RpPurse.cs` | A bag on its strap: the bag one stiff thing that hangs from two points, the strap never longer than it is; its strap, the chain across its front and what dangles from it light ... |
| `Request` | `RpScene.cs` | Command asking the prop scene to start an actor's action on a prop. |
| `RpCaffeine` | `RpCaffeine.cs` | How much caffeine there is in you: what it's made of, how it comes on and goes off, what it does to a body and to your own screen. |
| `RpEditSeen` | `RpEditSeen.cs` | How a pair has moved and turned a prop's hand. |
| `RpFlow` | `RpFlow.cs` | How fast a drink runs out of what it's in: by how far that's tipped, how much is in it, and how narrow its neck is. |
| `RpGameSound` | `RpGameSound.cs` | The way into the game's own sound. |
| `RpGripped` | `RpGrip.cs` | A hold worked out: the fingers' shape (none: the grip tables'), where the held spot is, the prop's own up (+Z) and which way round the hand is to that. |
| `RpGulp` | `RpGulp.cs` | A drink going down a mouthful at a time: out of the glass, held a moment, swallowed - the throat goes by the drink that's left the glass, not by a clock of its own. |
| `RpHabit` | `RpHabit.cs` | When the next puff comes, left to itself. |
| `RpHandGrip` | `RpMotion.cs` | A prop as a hand has it. |
| `RpHearing` | `RpHearing.cs` | What drink and smoke do to what you hear: how much of what. |
| `RpHoldKind` | `RpGrip.cs` | How a hand holds each prop, for the hand that holds it - its own fingers' lengths, whatever the race or body. |
| `RpHow` | `RpGrip.cs` | A prop's hold: how thick it is where it's held (metres, half); FromEnd: how far the held spot is from its flat end (a cup). |
| `RpItem` | `RpProps.cs` | One of them, as it's here: the scene's, and all that's kept of how it's shown. |
| `RpMix` | `RpMix.cs` | What's in a glass: any colours, and what they make together. |
| `RpMoreSaid` | `RpMore.cs` | Decoded extended prop sync fields covering fills, counts, dyes, feeding, tossing, and breaking. |
| `RpOutData` | `RpOutData.cs` | Holds compressed fall, pass-out, and recovery animation clips at ten frames per second for RP blackout effects. |
| `RpOutPose` | `RpOutPose.cs` | The ways to pass out: going down, lying there, getting up again. |
| `RpPlacedPick` | `RpPlacedPick.cs` | Which one the mouse is on: the prop's own box, a few pixels larger all round - more for a small one far off. |
| `RpRecipes` | `RpRecipes.cs` | Drinks to make: what goes in, into which glass, and what's on top. |
| `RpSaid` | `RpSync.cs` | One of a pair's, as they said. |
| `RpSleepy` | `RpSleepy.cs` | Too much: how it comes to passing out, what's between that and waking up again. |
| `RpStream` | `RpStream.cs` | A drink on its way down as what it is: bits of it let go one after another, each falling by itself. |
| `RpStrength` | `RpStrength.cs` | How strong a drink is, as on its label: 0 to 1, how much of it's alcohol. |
| `RpTipsy` | `RpTipsy.cs` | How drunk, how high: what it's made of, how it comes on and goes off, and how a body stands with that much in it. |
| `RpTipsyWalk` | `RpTipsyWalk.cs` | A drunk's feet, over whatever the game's playing: a walk, a run, an idle, an emote. |
| `RpWakes` | `RpCaffeine.cs` | What's in it, in milligrams a millilitre: as a cup, a can or a pot of it has. |
| `SceneArm` | `RpGym.cs` | The arms a scene has: told by the chest, x to its own side, y up, z ahead, in lengths of that arm. |
| `Slosh` | `RpLevel.cs` | The drink's own weight: which way is up to it, a moment behind the glass, and past it, and back. |
| `StandingBody` | `RpTipsyBody.cs` and others | Poses a standing character's legs, hips, and torso for drunken swaying and leaning toward surfaces or placed hands. |
| `StrapWay` | `RpPurse.cs` | A strap over somebody's shoulder: spots along either half of it from its middle on, down their front, down their back; which way is off them there. |
| `SurfaceLook` | `RpSurface.cs` | Where a prop can be put down: on whatever's seen under the mouse, walked into or not. |
| `SurfaceSpots` | `RpSurface.cs` | A prop's spot by the places that were seen: is it flat, is there room, does it go on far enough. |
| `Tipsiness` | `RpDrunk.cs` | How drunk, how high, how full of coffee everyone is: yours by what you swallow and breathe in and what sobers you up, a pair's as they say. |
| `TipsyScreen` | `RpMood.cs` | Your own screen after a few drinks, a joint, too much coffee (PictureFrames.cs: what draws it): off by itself in a fight, a duty, a cutscene. |
| `Top` | `RpTops.cs` | What's on a drink, or in it. |
| `TorsoShape` | `RpTowel.cs` | Somebody's upper body, seen from ahead, from behind, from above: how far out it is there, off the middle of their shoulders. |
| `Tossed` | `RpToss.cs` | One that's been flicked away: its whole way through the air and along the ground, worked out as it's let go of. |
| `TowelCloth` | `RpTowel.cs` | A towel: a net of knots, five across and eleven along, that hangs, swings, lies over whatever it's put on, flies when it's thrown. |
| `TowelHold` | `RpTowel.cs` | ...this moment. |
| `TowelOn` | `RpTowel.cs` | What of a towel's held, by what. |
| `Tumbling` | `RpBallGame.cs` and others | Simulates physics flights, drops, kicks, mouse lifts, and synced landing states for throwable RP props. |
| `Use` | `RpScene.cs` | Actions a character can perform with an RP prop in the prop scene. |
| `Wrecks` | `RpBreaking.cs` | Glass that breaks, in the game: how hard it takes, its pieces' model fetched while it's still on its way, and then those instead of it - till they've lain there long enough. |

### Remote

| Class | File | What it is for |
|---|---|---|
| `CarrySide` | `RemoteHands.cs` | Whom a pair carries, and whose carrying they take (Carry.cs). |
| `RemotePlayer` | `RemoteHands.cs` | Synced state container for one paired player, holding their actor link and per-feature sync sides. |
| `RemoteToyModels` | `RemoteToyModels.cs` | The toy remote's own models (ToysOnBodies, RemoteToyProps.cs): their numbers, which stand-ins are theirs, how they look, and a stand-in's bones put in place. |
| `RemoteToySide` | `RemoteToy.cs` | A pair's side of it, as they tell it. |
| `ToyRemote` | `RemoteToy.cs` | The toy remote (/slappy remote): a DPS action between two synced players. |
| `ToyRun` | `RemoteToy.cs` | Someone's toys buzzing on your screen this frame - from every remote on them. |
| `ToySource` | `RemoteToy.cs` | A remote on someone's toys: its pattern, speed, each toy's level, the button. |
| `ToysOnBodies` | `RemoteToyProps.cs` | Poses remote toy stand-ins, shakes worn items, and drives flesh jiggle, moans, and facial reactions during bone updates. |
| `WantedHold` | `RemoteHands.cs` | Sync, part 2: your hands go to your pairs, theirs come to you. |
| `WantedLeash` | `RemoteHands.cs` | A pair's leash on someone, as they said ("mself": their own minion). |

### Shot

| Class | File | What it is for |
|---|---|---|
| `OwnPoint` | `ShotHits.cs` | A place on someone's skin between Slappy's skin points: at rest, going with its bones as a SkinVertex does. |
| `ShotHits` | `ShotHits.cs` | What a climax's blobs and ropes meet on their way (Shots.cs, CumStrands.cs). |
| `ShotPiece` | `Shots.cs` | Runtime state of one flying, floor-settled, skin-stuck, or kept cum projectile piece. |
| `Shots` | `Shots.cs` and others | Simulates and renders cum shot projectiles and multi-point strands emitted during climaxes for you and nearby pairs. |

### Sign

| Class | File | What it is for |
|---|---|---|
| `SignEditData` | `SignEdit.cs` | Hand sign edit mode: two handles on each raised sign hand. |
| `SignEditTarget` | `SignEdit.cs` | Both hands write to the same place. |
| `SignEdits` | `SignEdit.cs` | Loads, saves, mirrors, and smooths per-sign hand position, rotation, and elbow swing overrides for you, crowd, and pairs. |
| `SignExpression` | `SignFaces.cs` | Sampled facial expression, gaze, lip, and tongue weights driven by a raised hand sign or RP prop. |
| `SignTables` | `SignTables.cs` and others | What the signs are: their names and kinds, the fingers' shapes, where the hand goes, the face with them, where each one's put before it's edited. |
| `SignText` | `SignText.cs` | The signs in what pairs are told, out and in, and a hand's edit as the numbers it's kept and sent as. |

### Slap

| Class | File | What it is for |
|---|---|---|
| `SlapBack` | `SlapBack.cs` | A slap with a hand that's holding on to somebody (hand lock): off them for it, and back on the same spot, pulled as it was, once it's done. |
| `SlapImpacts` | `SlapImpacts.cs` | Applies slap impulses, flesh and head jiggles, impact rings, toy triggers, and sounds for local and remote slaps. |
| `SlapKind` | `SlapSwing.cs` | Speed at the hit (m/s); from the click to it, the strike itself (s); the body turned away before (degrees); on the skin (s); the wrist kicked back (degrees); home (s) ... |
| `SlapQueue` | `SlapQueue.cs` | Slap fights: which click goes when. |
| `SlapSwing` | `SlapSwing.cs` | One slap: its times and how much of it is on. |

### Timeline

| Class | File | What it is for |
|---|---|---|
| `Sequence` | `TimelineSequence.cs` | A sequence made out of a plain loop (the timeline window: Play the test sequence): the same few frames looping, only played at other speeds - slow, building, hard, in bursts ... |
| `TimelinePin` | `TimelineRec.cs` | Named start, end, or marker pin placed at a specific frame of a recorded animation timeline. |
| `TimelineRecorder` | `TimelineRec.cs` | The timeline (/slappy timeline, dev): what you (or your target) are playing - its timeline's name, the game file it is and the file Penumbra plays for it - its frames ... |
| `TimelineRecording` | `TimelineRec.cs` | Per-frame hip motion, penetration depth, partner link, and user pins recorded from one animation playthrough. |

### Toy

| Class | File | What it is for |
|---|---|---|
| `OwnToys` | `Toys.cs` | Toys (18+): your own toys buzz with what happens to you - a DPS's impacts and how deep it is, slaps. |
| `ToyChannel` | `ToyMixer.cs` | What a pulse is of - a toy takes the ones its route says (Test: every toy). |
| `ToyGate` | `ToyMixer.cs` | Whether a level is worth sending: a change of at least a step (or down to 0), and not sooner than the gap after the last one - the toy gets the latest, never a backlog. |
| `ToyHeld` | `ToyBox.cs` | One hand's toy: yours as set, a pair's as sent. |
| `ToyHit` | `Toys.cs` | Kinds of discrete impact events (DPS plaps or slaps) that can pulse a connected physical toy. |
| `ToyInput` | `Toys.cs` | Per-frame stop-key, remote intensity, and wand feedback snapshot passed into OwnToys updates. |
| `ToyKinds` | `ToyKinds.cs` | The toys in the Toybox, in the order pairs know them by. |
| `ToyLink` | `ToyLink.cs` | Toys (Toys.cs): the connection to Intiface Central (Buttplug.io, a WebSocket on this PC - it talks to the toys over Bluetooth). |
| `ToyMaths` | `ToyMaths.cs` | How the toy bends and moves, in the hand and on a body. |
| `ToyMixer` | `ToyMixer.cs` | Toys (Toys.cs): what the toy should be doing right now. |
| `ToyPosing` | `ToyPosing.cs` | The toys in the hands as posed, and what the next frame and the handles need of them. |
| `ToySent` | `ToyBox.cs` | A pair's toy, as they sent it. |
| `ToyStroke` | `ToyMixer.cs` | One act's strokes: how far in it is (m), as a share of how far in and out it's been going lately - so a stroker goes its whole length ... |
| `Toybox` | `ToyBox.cs` | The Toybox (DPS): toys of the plugin's own (LeashFiles/m8146b0001\_toy1..6.mdl - ToyModels/build\_toys.py), held in your left or right hand ... |
| `ToysFrame` | `ToysFrame.cs` | Your own toys, frame by frame: what they're told of the stop key, a pair's remote and the wand. |

### Tumble

| Class | File | What it is for |
|---|---|---|
| `Tumble` | `Tumble.cs` and others | Loose things: glasses, bottles, cans, cards of cigarettes - with weight. |
| `TumbleMap` | `TumbleRun.cs` | The triangles near a prop and a look along its way, including walls the triangles miss. |
| `TumbleRun` | `TumbleRun.cs` | A fall, worked out ahead: the moment something's let go of, all of it is gone through at once - till everything lies still - and then only played. |
| `TumbleShapes` | `TumbleShapes.cs` | What each prop's like to fall: made from the finished models (shapes.py, genshapes.py), not by hand. |
| `TumbleWords` | `TumbleWords.cs` | How something lies and how it was thrown, in letters: 7 for which way round it lies, 31 for how it set off. |

### Others

| Class | File | What it is for |
|---|---|---|
| `ActionWatch` | `ActionWatch.cs` | Who does what with whom, told when it begins and when it's over. |
| `ActorSettings` | `GposeProfiles.cs` | GPose: each actor there its own DPS settings - picked at the top of the DPS settings window ("Editing: You / ..."), each starting as a copy of yours. |
| `ArmsAhead` | `ArmsAhead.cs` | What the arms (Arms, ArmHold.cs) need before their frame: whose bodies to have ready, and the hands that will move later in it. |
| `ArmsTaken` | `ArmsTaken.cs` | What else has hold of somebody's arms and back: what the arms (Arms, ArmHold.cs) don't know themselves and are told (ArmNeeds). |
| `AutoPairs` | `AutoPair.cs` | Auto pairs: people around you that another sync plugin (Lightless, Snowcloak, PlayerSync / Mare) syncs you with - a direct pair or a syncshell, either ... |
| `BallShapes` | `BallShapes.cs` | What the balls, the hoop, the darts and the board are like to throw and to throw at, how a ball gets to a hoop, a dart to a board, what that's worth. |
| `Balloons` | `Balloon.cs` | Simulates and poses characters floating like balloons on a leash or drifting away when released. |
| `Bellies` | `BellyFill.cs` | Come in your butthole: your belly swells with it - a bit more each time, up to full - and stays that way till you push it out (the heart's Push out) ... |
| `BodyAims` | `BodyView.cs` | Reads and describes DPS hole aim targets and measured spot offsets for the body view overlay. |
| `BodyProjection` | `BodyView.cs` | APE's body, its measurements and the triangles to draw, farthest first. |
| `BorrowedCamera` | `BorrowedCamera.cs` | The game's camera while one of the games turns it its own way, and what it was before: put back as it's done with. |
| `BoxedGlass` | `BoxedGlass.cs` | A bottle that's a box with rounded corners up to its shoulders and round at its neck: its profile's radius is half its narrow side ... |
| `Cages` | `Cages.cs` | Chastity cages: a gear piece picked for one (by body part, like the undress list), its hole and drip point set off the hips ... |
| `CameraHold` | `CameraHold.cs` | The game's camera held at the phone's distance and with the phone's view, and what was before kept: put back as it's let go of. |
| `CameraWay` | `CameraWay.cs` | Which way the camera looks (legacy movement goes by it), when the game's drawing camera can't be asked. |
| `CameraZoom` | `CameraZoom.cs` | The camera's zoom while the wheel is for something else: held still, or put back after a turn of the wheel. |
| `CammyFreeCam` | `CammyFreeCam.cs` | Cammy's free cam takes your movement keys for the camera - holding hands you'd be stuck. |
| `CardModel` | `CardModel.cs` | The bones of the card tables' models, and where each goes for what's on the table. |
| `CarryPoser` | `CarryPoser.cs` | Fits carry hand contacts to skin and applies carrier, carried, and dangling limb poses each frame. |
| `Carrying` | `Carry.cs` | Carrying a pair: /slappy carry (them targeted) picks them up - once they've said yes; the same again puts them down (or, carried: gets you down). |
| `CommandKeys` | `CommandKeys.cs` | Keys that do what a command does. |
| `Companions` | `Companions.cs` and others | NPCs and pairs walking in place of the real ones, on your screen. |
| `Contact` | `Contact.cs` | The skin round one hand, as drawn now, in the hand's owner's model space: what its palm is laid on and its fingers close onto. |
| `CopyLooks` | `CopyLooks.cs` | Captures, compares, and applies native FFXIV character appearance and gear data on NPC copies. |
| `CrouchFrame` | `CrouchFrame.cs` | Crouching, frame by frame: the key and the wheel, who has to be down before the hands reach, and the rest after the kisses. |
| `CrouchLog` | `CrouchLog.cs` | What's written down about your crouch while the debug logging's on. |
| `Crouching` | `Crouch.cs` | Crouching by hand: the crouch key held, the mouse wheel takes you down a notch at a time - squatting, then down on both knees, then sat back on the heels, then folded over ... |
| `CumFloors` | `Surfaces.cs` | Used by name alone (Globals.cs). |
| `Dangles` | `Dangle.cs` | Limp parts on yourself (/slappy dangle), picked part by part - arms, legs, torso, hips. |
| `Doings` | `Doings.cs` | Reports active plugin interactions each frame to the action watch so starts and ends are logged. |
| `DrawOffset` | `DrawOffset.cs` | Learns whether the game applies draw offsets in world or character-facing space and writes adjusted offsets. |
| `DrawnDeltas` | `DrawnDeltas.cs` | What Customize+ and others did to whoever we posed, measured after they're drawn (UpdateDelta). |
| `DrinkColour` | `DrinkColour.cs` and others | A drink's colour changed on the glass that's there, as it's poured into: its materials' table of colours made anew, the way Penumbra's material editor shows a change. |
| `DripPool` | `DripPuddle.cs` | State and growth timers for one kept floor puddle fed by fluid drops from a hole. |
| `Drips` | `DripTest.cs` | Hole drips: animates cum dripping from an opening into hanging drops and floor puddles on its own stand-in. |
| `Drool` | `Drool.cs` and others | The existing model reserves slots 4 and 5 for Thin film. |
| `DroolPicking` | `DroolPick.cs` | What the phone's lists ask of picking the spot a face drools from. |
| `DuoRules` | `DuoRules.cs` | Packet parsing, clock synchronization, durations, tie-breaking, and outcomes for synced duo emotes. |
| `EarsDll` | `Ears/EarsDll.cs` | Loading can outlast the wait for background work. |
| `ElbowPulls` | `ElbowPulls.cs` | An elbow, or a spot on the forearm, dragged with the mouse: round the line from the shoulder to the hand. |
| `EmoteRecorder` | `EmoteRecord.cs` | /slappy emote record (dev): how far each of your bones turns in the game's own animations - emotes, dances, combat, sitting - noted while it's on ... |
| `FacePick` | `WornFace.cs` | A line of the face lists: a saved one, or one of the expressions (0: none). |
| `FireState` | `FireState.cs` | What a firework or a sparkler is set to do, and what it's at. |
| `FloorDebug` | `FloorDebug.cs` | /slappy test floor: what you're standing on, as the cum sees it - drawn round you while it's on (again: off). |
| `FloorWords` | `FloorProbe.cs` | What's under a character, as the game keeps it in the movement part of one (seen walking in and out of water): in shallow water 0x598 goes 7004 -\> 3C0D ... |
| `FluidClean` | `FluidClean.cs` | Cleaning up: every liquid there is, each asked in turn. |
| `FluidPick` | `FluidPick.cs` | Where the fluids come out, clicked on your own skin (the DPS dev window's Pick): squirting - a spot at the pussy; milk - a spot on one breast (the other mirrored). |
| `Following` | `FollowNatural.cs` and others | Steers your character to follow a leading pair by hand, leash, or carry, with optional random delay and settle. |
| `GposeHandPoser` | `GPose.cs` | Poses and refreshes kept grabs belonging to non-active GPose actors and local spawned actors. |
| `GposeLinks` | `GposeLinks.cs` | The GPose action list brings together links kept by four features. |
| `GposeSession` | `GPose.cs` and others | Manages entering and leaving GPose, switching puppet targets, and transferring grabs, kisses, and DPS scenes. |
| `Grabbing` | `Grabbing.cs` and others | Holding the key: circles over the parts in reach; click = slap, hold = grab and pull. |
| `GripRow` | `GripTables.cs` | Holding something round by its size (Grip hand logic / Grip cup, GripTableData.cs): a bar (a toy's shaft, a body's shaft) or a cup (a toy's base, from its flat end). |
| `GripTable` | `GripTables.cs` | The rows of one table one after another, as APE's HandShapes.Sample takes them. |
| `GripTables` | `GripTables.cs` and others | Provides precomputed bar and cup hand-grip tables for two-bone and three-bone finger rigs. |
| `GuestActors` | `GuestActors.cs` | Characters another plugin made on your screen only, that take part out here as actors of your own do for as long as it says so. |
| `HairFalls` | `HairFall.cs` | Hair under a head we've tipped. |
| `HairFile` | `HairFall.cs` | A bone physics file (.phyb): the shapes hair lies on, and its strands. |
| `HairStrands` | `HairFall.cs` | A character's strands of hair, hung still by the game's own steps: 60 a second - gravity, springs, pulls and lengths, what it lies on, then each bone's swing limit. |
| `HandleGhost` | `HandleGhost.cs` | A sign's or a toy's hand taken hold of by the hand itself: with its preview on, a ghost a little bigger than the hand, put right on it, lights up under the mouse ... |
| `HeadWatch` | `HeadWatch.cs` | (Debug logging on) the head shaking while sucking or licking: the mouth's owner's head watched frame to frame, as we leave it. |
| `HeldPlayers` | `HeldPlayers.cs` | A pair walking with you - their real character, not a copy: the game's own moving and turning of them is held on your screen (what the server says is kept aside ... |
| `HeldStandIns` | `HeldStandIns.cs` | The stand-ins somebody holds in this bone update: a leash, a phone and its stick. |
| `HoldHandsKey` | `HoldHandsKey.cs` | The hold hands key: held (or on toggle: pressed once on, once off), you hold hands with your target (a pair, or an NPC) within 5 m - your target only. |
| `HoldPoseData` | `HoldPoseData.cs` | More ways of holding hands, switched between with /slappy cpose while a hand is held. |
| `HoldPoses` | `HoldPoses.cs` | Which way of holding hands a pair of characters is in (HoldPoseData.cs), and where each hand goes for it. |
| `HoleFits` | `HoleFit.cs` | A pussy / butthole opened to fit what's in it: the opening's own edge found on the skin (the points its two side bones carry) ... |
| `HoleSpots` | `HoleSpots.cs` | DPS: where somebody's spot is, as they're posed now, and the way in. |
| `HonorificTitle` | `HonorificTitle.cs` | Your stats as your title, by the Honorific plugin: each stat with a message of its own (StatTitle.cs), shown as it goes up, or one after another. |
| `Hugging` | `Hug.cs` | Hugging your target (/slappy hug, the Hug tile): from wherever you stand, both your hands go round them - onto their back from in front or the side, round their waist from behind. |
| `HungArms` | `HungArms.cs` | A body's arms as they hang, kept so while the legs tip it under them - else they swing with the hips' lean, and swing back the moment something else has the legs. |
| `IPlayersStand` | `IPlayersStand.cs` | How whoever's at something of a game's stands for it: at a pool table, down at a fuse. |
| `IceInGlass` | `IceInGlass.cs` | One glass's ice (or marshmallows), begun as it's first asked for. |
| `Jets` | `FluidActors.cs` and others | Simulates and syncs squirt and milk fluid jets and steady drips for you, your pairs, and local actors. |
| `Jiggles` | `Jiggle.cs` and others | Jiggle under DPS: soft flesh simulated on top of the animation, both bodies. |
| `JitterWatch` | `JitterWatch.cs` | (Debug logging on) fingers shaking: each posed character's fingers, against their own hand, watched frame to frame as we leave them. |
| `Keys` | `KeyCombos.cs` and others | Reads keybind combos, tracks fresh key presses, captures new bindings, and enforces job and HUD conditions. |
| `Knots` | `Knot.cs` | A knot on the shaft (its owner's setting - sent to pairs): this far from the base. |
| `LaidHand` | `LaidHand.cs` | Where a hand's to lie, and how: worked out by whoever has it there - a surface, a game. |
| `LateLead` | `LateLead.cs` | What whoever's followed sent a moment ago, in place of what they send now ("Delayed random following": FollowNatural.cs). |
| `LeadInfo` | `WalkWithPair.cs` | Target spot, velocity, facing, and movement state sent by a pair who is leading your character. |
| `Lean` | `Leaning.cs` | A body to be leant till its mouth is on a spot: what's wanted of it this frame. |
| `Leaning` | `Leaning.cs` | Bringing a mouth to a spot: where somebody's lips are, and the back, the neck and the head bent till they're where they're wanted - a kiss, a mouth's own DPS, two at a pair emote. |
| `LegHandles` | `LegHandle.cs` | Your legs posed by hand, where you've stepped up to something (SurfaceBody.cs): a foot taken hold of as a sign's hand is, moved over the floor, lifted, turned ... |
| `LegPose` | `LegHandle.cs` | A leg as it's been put: the foot off where it'd stand (the way they face; of a body that size, metres), turned out, toes down (degrees), the knee swung round (radians, outward). |
| `LentSetting` | `LentSetting.cs` | One of the game's own settings, on something else while there's a reason, and put back once there's none. |
| `LetGoOfAll` | `LetGoOfAll.cs` | Everything let go of at once: the let go key, /slappy stop, STOP ALL, turned off, logged out. |
| `LineUps` | `LineUp.cs` | You put where the two meet, before a DPS: what's asked of SimpleHeels, both held still meanwhile, and your nudge on top. |
| `LookMaterials` | `LookMaterials.cs` | What a look is made of: how each skin shines as it comes, its material (.mtrl) and the pictures of a liquid, byte by byte. |
| `LooseChains` | `LooseChains.cs` | Ears, tails and hair: their bones aren't in the body's own skeleton but in the extra ones the game attaches (the face's skeleton holds the ears, the tail its own ... |
| `MeasuredSpots` | `MeasuredSpots.cs` | What goes by a measured body (MeasuredBodies): the spots left as they come, the plug. |
| `MeasuredTips` | `MeasuredTips.cs` | The end of a shaft on a measured body: left as it comes, the cum and the drip start there. |
| `MeasuredTurns` | `MeasuredTurns.cs` | Whose bodies are measured before the others': the ones you have hold of, and whoever a shot could land on. |
| `MilkKey` | `MilkKey.cs` | The Milk key (keybinds, DPS): held with a hand on a breast - your own or someone else's - that breast is squeezed a little, over and over ... |
| `MoanVoice` | `MoanVoice.cs` | When one person moans, and how far gone it sounds: by what touches them, how fast, and when they come. |
| `Moaning` | `Moaning.cs` | Who has a reason to moan, and what their voice goes by (Voices). |
| `MouseOwner` | `MouseOwner.cs` | One handle at a time, or one drag for each hand's button. |
| `MouthHands` | `MouthHands.cs` | A mouth moves its owner, or who it's on: the hands of those, and any hand on them, are put on after it (Kiss.cs, Oral.cs) - once, on the bodies as it left them. |
| `MouthSounds` | `MouthSounds.cs` | What a mouth does besides opening: sucking, gagging and licking are heard, counted, and felt by the two. |
| `Names` | `Names.cs` | Who somebody is in the two logs. |
| `NpcLook` | `CopyLooks.cs` | An NPC's look, as the game has it (enough to make it again anywhere). |
| `OpenHoles` | `HoleOpen.cs` | DPS into the butthole or the pussy: it opens round the shaft - as hand-made shapes of each have it (open part of the way round a usual one, all the way round a thick one) ... |
| `OpenMouths` | `MouthFace.cs` | DPS into the mouth: the face goes with it - as a hand-made animation of it has it. |
| `Oral` | `Oral.cs` | DPS into the mouth, the mouth's own part of it - as the one whose mouth it is has it set (their settings, sent to their pairs). |
| `OralPace` | `Oral.cs` | The sequence makes a fresh group each time. |
| `OralTrace` | `Oral.cs` | What HeadWatch needs at the start and end of the bone update. |
| `PairRoster` | `AutoPair.cs` and others | Tracks your own sync code, direct and auto-paired peers, online status, and live actor resolution. |
| `PartialLookup` | `PartialUndress.cs` | In-flight background lookup state searching for a Penumbra option that hides the gear piece under a hand. |
| `PartialOption` | `PartialUndress.cs` | A mod option that hides the piece under the hand: switched on (or off) as a temporary setting. |
| `PartialUndressing` | `PartialUndress.cs` | Partial undressing (the Undress tab's "Allow partial undressing" - a setting of whoever is being undressed): before they're asked, the piece of gear under the hand is looked up ... |
| `PerfScene` | `PerfScene.cs` | What's going on while times are taken: what you're doing, and how much there is of everything. |
| `PhotoKey` | `PhotoKey.cs` | Space held with the phone out: a photo. |
| `PlaceByGrab` | `PlaceByGrab.cs` | The grab key, and a click where a prop's to stand. |
| `Plaps` | `Plaps.cs` | The sound of a DPS impact: one of a set of takes, at random each time, played at the opening - the one being entered's: their set, their loudness, or none if their tick's off ... |
| `Playing` | `Playing.cs` | Inspects a character's currently playing ActionTimeline and Penumbra animation path and builds timeline groups. |
| `PluginLinks` | `PluginLinks.cs` | The other plugins Slappy works with: whether each is here and running, opened from here - or found in the installer. |
| `Posable` | `Posable.cs` | What one poses a prop by, whichever it's drawn with: a loose weapon's model or a stand-in's. |
| `PoseExport` | `GPose.cs` | The pose as it's drawn at the end of a frame (everything we did in it), every skeleton's bones by name in model space - as Brio's .pose files have them |
| `PoseFile` | `PoseFile.cs` | A pose recording as it's kept in a file: some characters' bones, frame by frame, each frame before the hands are posed and as drawn. |
| `PoseRecorder` | `PoseRecord.cs` | One recording: made by the command, done with itself after 60 frames. |
| `PovHead` | `PovHead.cs` | POV (General tab): in first person your own head - hair, face, hat and all - shrunk and moved down into the neck, on your screen only, so a first-person body view ... |
| `Press` | `Press.cs` | Tracks an active mouse press for grabbing, sliding on skin, group mirroring, or approaching a target. |
| `Puddles` | `DripPuddle.cs` | Grows, eases, cleans up, and syncs floor puddles formed by dripping fluids for you and your pairs. |
| `RagAround` | `RagAround.cs` | The world a limp body or a loose prop falls on: the game's own collision, the triangles of it near a place. |
| `RagWorld` | `RagWorld.cs` | What's round a limp body or a prop: the triangles of the world near it, sorted into squares, so each round bit only looks at a few. |
| `Reactions` | `React.cs` | The whole body taking a DPS impact, along with the jiggle: the hips jolt the way they're pushed (round the point between the hip joints - the legs and feet stay where they are ... |
| `RecordedSounds` | `RecordedSounds.cs` | The DPS's own sounds as they were recorded: each one .ogg in the dll with all its takes one after another, and a list beside it saying where each starts and how long it is ... |
| `RefusedBy` | `RefusedBy.cs` | Whose something somebody has turned off - "\*": everyone's but those allowed. |
| `SceneAligns` | `SceneAlign.cs` and others | Where the ones of a scene are put that can be moved here: lined up by their bones, and nudged from there. |
| `SceneMath` | `SceneMath.cs` | The ways, turns and easings everything in the prop scene is told with. |
| `ShaftAfter` | `ShaftAfter.cs` | What's done to a shaft's joints after us - Customize+ and the like - learnt from how they're drawn against how we left them ... |
| `SharedClimax` | `SharedClimax.cs` | The climax sequence of a DPS (TimelineSequence.cs) is played by everyone in it, as their animations go together - but it's the climax of whoever pressed their heart ... |
| `Shatter` | `Shatter.cs` | Glass in pieces: its own model, cut up beforehand (bits.py), every piece on a bone of its own. |
| `SignArm` | `CharacterSigns.cs` | Per-hand animation, blending, finger shape, and edit-handle state for a raised hand sign or duo emote. |
| `SignSelection` | `CharacterSigns.cs` | Holds the player's currently selected hand sign and phone sign and filters which signs are allowed or shown. |
| `Signs` | `CharacterSigns.cs` and others | Updates and poses hand signs, sign facial expressions, and social sign sync for you and nearby pairs. |
| `SkeletonFinder` | `SkeletonFinder.cs` | /slappy skeletons (dev): every monster skeleton in the game (minions among them) counted by its bones - the ones with the most listed (skeleton\_bones.txt in the plugin's folder ... |
| `SkinDots` | `SkinPoints.cs` | Draws a diagnostic dot overlay of sampled skin and hand vertices near active holds and the hovered body spot. |
| `SkinLanding` | `SkinSurfaceGame.cs` and others | Tracks live deformed skin surfaces, penis cross-sections, and hand landing spots during bone updates. |
| `SmokeAir` | `SmokeAir.cs` | The air the props' smoke is in: puffs - smoke, steam, sparks, ash, drops - each a flat picture turned to the camera, let go of one after another and carried by the same air. |
| `SmokeFit` | `SmokeFit.cs` | How much smoke there may be on the screen, and what's left of it past that. |
| `SnapWatch` | `SnapWatch.cs` | Debug only (logging on): your head and hands watched as the bone update leaves them - a jump in a single frame, far more than the frames round it moved ... |
| `SoapBubbles` | `SoapBubbles.cs` | Soap bubbles: blown up on a wand's ring, let go of, carried off by the air, gone. |
| `SoundFx` | `SoundFx.cs` | Room for the sounds: the clips are dry - the game's own sounds go through its engine and come out with a space around them. |
| `Sounds` | `Sounds.cs` | Sounds: short clips built into the plugin (Sounds/\*.wav, embedded in the dll), mixed and played by the plugin itself (NAudio) - quieter with distance ... |
| `Sparks` | `Sparks.cs` | How a sparkler and a firework burn down, and the arms that hold, wave and light them. |
| `SpotShifts` | `SpotShifts.cs` | How far somebody's spots, as measured on their body, are from where the bones that two are lined up by have them. |
| `Springs` | `Bodies.cs` | The characters being touched: their springs, and writing them onto the bones every frame. |
| `StandInLooks` | `StandInLooks.cs` | The looks stand-ins are drawn with - a leash's, a phone's, a toy's, a liquid's: their files, written off the game's thread, and what of them Penumbra has. |
| `StandIns` | `StandIns.cs` | The characters of ours that something of ours is drawn with, where it can't be a loose model (PropModels asks): who wants one, made, given its look, watched that it has it ... |
| `StandInsFrame` | `StandInsFrame.cs` | The stand-ins, frame by frame, and what's done again for all we've made once Penumbra has started again. |
| `StandardMovement` | `StandardMovement.cs` | "Legacy" movement switched to standard while there's a reason, and put back once there's none. |
| `StandardWhy` | `StandardMovement.cs` | What the game's "standard" movement is needed for just now. |
| `StatCounts` | `StatCounts.cs` | The statistics: counted into your settings, and written to a file of their own (CountsFile) now and then. |
| `StatTitle` | `StatTitle.cs` | The title for Honorific, made of what you typed for a stat: {count} in it is its number. |
| `StillCamera` | `StillCamera.cs` | The game's "Standard Type Camera Auto-adjustment" on Never while something of ours has you walk or turn, and yours back after. |
| `StringPhysics` | `StringDrip.cs` | Provides Verlet integration and distance-constraint helpers for simulating hanging fluid strings. |
| `Strings` | `StringDrip.cs` | The stringy drip (Cum settings: Stringy drip test): something thick hanging out of the hole - a bead at the opening that grows heavy, sags ... |
| `StrokeFollow` | `StrokeFollow.cs` | Adjusts held shafts and gripping arms during climax leans so hands stay locked onto the moving shaft. |
| `StrokeSums` | `StrokeSums.cs` | Where a stroking hand is on a shaft: one, two on the same one, and two timed together. |
| `SupportSessions` | `Doings.cs` and others | Starts, rotates, and stops support log sessions and formats their version and settings headers. |
| `Sweeps` | `SweepCum.cs` | Sweeping it up: whoever does the /sweep emote - you, a pair, an actor of yours - clears the cum lying on the floor within a metre of them (not what's on anyone's body). |
| `SweptSpots` | `SweptSpots.cs` | Where the floor was swept a while ago (SweepCum.cs). |
| `TableGame` | `TableGame.cs` | What the props ask of what's played at one of them. |
| `TablePeople` | `TablePeople.cs` | Who's at the tables: what each is known by there and called, whether they're about, what you have on you. |
| `TailDrag` | `TailDrag.cs` | Dragged along by the tail (/slappy tail on your target, the "Drag by Tail" tile, its key): a hand of yours takes their tail at a spot of its own - its D bone ... |
| `Tally` | `Tally.cs` | What's counted of a DPS (the statistics): yours only, given and taken. |
| `TestCopy` | `TestClone.cs` | Dev test: a copy of you, standing where you put it - an NPC on your screen only (nothing's sent anywhere), with your look and your mods (linked to you in Penumbra). |
| `TitleTurns` | `StatTitle.cs` | Whose turn the title is (-1: nobody's) - always someone's, one after another; or only of what just went up. ready: those that can be. |
| `Tits` | `Tits.cs` | A titjob (DPS spot 5): the shaft between the breasts. |
| `TongueRig` | `TongueRig.cs` | Retargets captured tongue bone positions and rotations onto a character's animated jaw and lower lip. |
| `TopHold` | `TopHold.cs` | What can be held by its top: the fingertips round it, a little under its rim (RpTopHold.cs). |
| `TouchPreset` | `TouchPresets.cs` | Hands resting on the skin: hand shapes for each area of the body, from the example poses (a character on herself; another hugging her from behind). |
| `TouchPresets` | `TouchPresets.cs` | Selects pre-fitted finger and palm hand shapes by body area and approach angle when resting a hand on skin. |
| `Undressing` | `Undress.cs` | Undressing: with a hand on someone (or yourself), the undress key takes off what's worn where the hand placed last is - head, top, gloves, legs or shoes ... |
| `VoiceTakes` | `VoiceTakes.cs` | The moans (and the mouth's sounds): each voice one .ogg in the dll (Sounds/\<voice\>.ogg), every take in it one after another - where each starts and how long it is (samples ... |
| `Voices` | `Voices.cs` | Each actor has one voice. |
| `WalkOrder` | `Walker.cs` | Movement command specifying target position, facing, pace, and leash or carry lock flags for Walker. |
| `WalkPace` | `Walker.cs` | While a click or grab takes over from following, leave the toggle as it was. |
| `Walker` | `Walker.cs` and others | Hooks game movement input to steer, jump, click-to-move, or lock the player while following, leashed, or carried. |
| `WatchPeople` | `SnapWatch.cs` | Actor lookup callbacks supplied to SnapWatch for resolving the local player and display names. |
| `WatchPoses` | `SnapWatch.cs` | Callbacks reporting active kiss, leash, and phone pose state for SnapWatch jump diagnostics. |
| `WeaponFollow` | `WeaponFollow.cs` | A weapon goes with the limb it's on: the game puts it on its bone (in the hand, on the back, at the hip) before we move that bone, so it was left hanging where the hand had been. |
| `Wearables` | `OptionsWindow.cs` | Caches FFXIV equipment items by slot, facewear, smallclothes entries, and dye colors from Lumina sheets. |
| `WhoseProp` | `WhoseProp.cs` | Whose a prop is: whose it's known to be here, who put it there in the first place, and whom it's minded for. |
| `WornFace` | `WornFace.cs` | The face you wear, as it's set: one of your saved ones or of the expressions put on and taken off again, for the phone's lists, the quick bar and the Face window ... |

## 5 Edges

### Board

| Class | File | What it is for |
|---|---|---|
| `BoardBodies` | `BoardBodies.cs` | Whoever sits at a board: how they sit, where their hands go for a piece. |
| `BoardHud` | `BoardHud.cs` | What's over a board and round it: who plays, whose move it is, where a piece may go. |
| `BoardMenuWindow` | `BoardMenuWindow.cs` | A board before it's played on: which game, by what rules, the clock, what for. |
| `BoardProps` | `BoardProps.cs` | What the props ask of a chess or checkers board. |
| `BoardTables` | `BoardTables.cs` | Chess and checkers: a board anywhere, two seats at it, what's told of the game. |

### Card

| Class | File | What it is for |
|---|---|---|
| `CardBodies` | `CardBodies.cs` | Whoever sits at a card table: how they sit and look, where their hands go. |
| `CardBones` | `CardBones.cs` | What a card table shows with its bones: the cards and chips on it, and a chair as high as whoever sits there needs it. |
| `CardButtons` | `CardButtons.cs` | What's clicked on at a table's edge: buttons, sliders, a card's face, the text on them. |
| `CardCamera` | `CardCamera.cs` | The camera at a card table: through your own eyes, or straight down on it. |
| `CardExtrasHud` | `CardExtrasHud.cs` | What's shown of a card table's terms while it's played: the dare somebody's got, whether you'd insure your bet, that they've changed. |
| `CardHud` | `CardHud.cs` | What's on the screen of a card table: what's over it to click, the names, the strip along the bottom, what's owed. |
| `CardMenuWindow` | `CardMenuWindow.cs` | A card table or a wheel: what it's opened with, and what's to be known before you sit down at one. |
| `CardMoves` | `CardMoves.cs` | What you do when it's your turn at a card table: the bets, the cards you ask for, the dealer's buttons. |
| `CardPanel` | `CardPanel.cs` | The panel beside a card table: who's in, what they've got, what your hand's worth. |
| `CardProps` | `CardProps.cs` | What the props ask of a card table. |
| `CardStay` | `CardStay.cs` | A card table goes on when somebody's gone from it: who takes it over, your seat kept for when you're back. |
| `CardStayHud` | `CardStayHud.cs` | What's asked on the screen when somebody's gone from a card table, or you've come back to one. |
| `CardTables` | `CardTables.cs` | The card tables: a place at one, the hand played, who owes whom. |
| `CardWalk` | `CardWalk.cs` | Your way to your seat at a card table, and whether you've sat down there. |
| `CardWheel` | `CardWheel.cs` | The roulette table on the screen: the cloth to bet on, what's laid, the last numbers. |
| `CardWire` | `CardWire.cs` | What's told of the card tables, and what's heard from the others at them. |

### Dev

| Class | File | What it is for |
|---|---|---|
| `DevDistance` | `DevWindow.cs` | The Distance tab, and the ring it draws while the window's open. |
| `DevPanel` | `DevWindow.cs` | What's in the dev window: its tabs. |
| `DevRows` | `DevWindow.cs` | What the dev window's tabs share. |
| `DevWindow` | `DevWindow.cs` | Everything that isn't in the plain settings: grabbing, parts, feel, walking hand in hand, sync tuning, the server, the advanced numbers and the tuning window. |

### Dps

| Class | File | What it is for |
|---|---|---|
| `DpsButtons` | `DpsPanel.cs` | Draws DPS depth-range markers, the speed slider, and spot tiles with their body-part picker popup. |
| `DpsCommands` | `Dps.cs` and others | Handles DPS slash commands, starts and switches interactions, and stops active DPS sessions. |
| `DpsConfigWindow` | `DpsWindows.cs` | Your spots' setup: at Dalamud's own size like the DPS window (nothing grows or shrinks), its dropdowns the same thin violet bars; as big as what's open in it. |
| `DpsDevFluids` | `DpsDev.cs` | Draws aim angle, power, and clear-spot controls for squirt and milk fluids in the DPS dev window. |
| `DpsDevWindow` | `DpsDev.cs` | /slappy dps dev: the DPS tests, out of the settings - drips, floods, the stringy drip, a copy of you to aim at. |
| `DpsFrame` | `Dps.cs` and others | Runs the per-frame UI update for live and posed DPS links, consent prompts, and hole markers. |
| `DpsPanel` | `DpsPanel.cs` | Draws the DPS window body showing active interactions, give/receive role toggles, and settings sections. |
| `DpsPick` | `DpsPick.cs` | Clicking a spot on a body, and showing where it is and which way in. |
| `DpsPresets` | `DpsPresets.cs` | DPS presets (the DPS window, above its dropdowns): every DPS setting saved under a name - and in GPose who's posed into whom - loaded again (in GPose ... |
| `DpsProfiles` | `DpsWindows.cs` | Lets the DPS window switch between editing your own settings and an individual GPose or local actor's. |
| `DpsReset` | `DpsReset.cs` | The DPS settings' reset buttons: a small reload arrow after a slider or a dropdown (that one back to as it comes), and Reset on each dropdown's bar (everything in it). |
| `DpsSoundRows` | `DpsSoundRows.cs` | The DPS settings' Sounds: the rows of the DPS's own sounds and of your voice. |
| `DpsSync` | `DpsSync.cs` | Which spots and links a pair sees, including what was refused and what's still being asked. |
| `DpsWindow` | `DpsWindows.cs` | The DPS window: up for both of you whenever a DPS starts (and on /slappy dps) - who with, the sound, the jiggle, the dangling limbs. |
| `HoleSeeThrough` | `DpsWindows.cs` | Configure Holes' see-through: the character whose spots are being set (you - in GPose, the actor picked) drawn faded, only here (the game's own fade of the model ... |

### Game

| Class | File | What it is for |
|---|---|---|
| `Game` | `Game.cs` | A game: what it's played at, and the rest of the plugin under short names. |
| `GameHub` | `GameHub.cs` | All the games, for one another and for the rest of the plugin: what each step of the frame does for them, what the cameras, the walking and the bodies ask, what pairs are told. |
| `GamePanels` | `GamePanels.cs` | Draws the games' panels, their texts, key badges and hints. |
| `GameParts` | `Game.cs` | What the games ask of the rest of the plugin. |
| `GameSpot` | `GamePanels.cs` | Something of a game's that's pulled about, whatever its size just now: kept by its middle. |
| `GameView` | `GamePanels.cs` | A picture of the table on the screen: pulled about by itself, made bigger or smaller by its lower right corner, and it stays like that. stays: it isn't pulled about ... |
| `GameWindowTools` | `GameWindowTools.cs` | Handles position resets and local zoom feedback for mini-game panels. |
| `GamesWindow` | `GamesWindow.cs` | The Games window: everything there is to play, a picture of each, lit up while yours is out. |

### Hand

| Class | File | What it is for |
|---|---|---|
| `HandAsking` | `HandAsking.cs` | Holding hands with a pair is asked for: what the two of you tell each other about it, and your hands going off whoever doesn't want them (any more). |
| `HandDemoWindow` | `HandDemo.cs` | Dev window for testing skin-picking modes, area finger poses, thumb placement, and hand turn speed. |
| `HandDpsEdit` | `HandDpsEdit.cs` and others | Hand DPS edit mode (the DPS window's Hands: Edit): a handle on each of your hands that's stroking, tapping or fingering. |
| `HandsSync` | `HandsSync.cs` | What hands hold, as pairs tell each other: yours in your state, theirs out of it (RemoteHands puts them there). |

### Leash

| Class | File | What it is for |
|---|---|---|
| `LeashCommands` | `Leash.cs` and others | Handles leash, balloon, and /slappy cpose commands for equipping, clipping, and toggling leash modes. |
| `LeashDevPage` | `LeashDev.cs` | The dev window's Leash tab. |
| `LeashMouse` | `Leash.cs` and others | Handles mouse clicking, dragging, wheel zoom locking, and spot placement for leashes, clamps, and yanks. |
| `LeashSkinTuner` | `LeashDev.cs` | Dev UI controls for live-editing metallic and leather PBR material parameters of leash skins. |
| `LeashSpotRows` | `LeashDev.cs` | Dev UI table for tuning the six leashed-follower spot angles, distances, body scaling, and walking modes. |
| `LeashSync` | `LeashSync.cs` | The leashes, as pairs tell each other: the ones you hold in your state, theirs out of it (RemoteHands puts them on). |

### Options

| Class | File | What it is for |
|---|---|---|
| `DpsDropdowns` | `OptionsWindow.cs` | Draws collapsible DPS settings headers with active-state highlighting, search filtering, and section resets. |
| `DpsPages` | `OptionsWindow.cs` | Renders the collapsible DPS configuration sections and tracks which ones are currently active. |
| `DpsPosePage` | `OptionsWindow.cs` | Draws the GPose giver, receiver, and action picker for staging posed DPS and pair interactions. |
| `DpsShaftPage` | `OptionsWindow.cs` | Draws penis, ball physics, tip opening, and chastity cage settings in the DPS options. |
| `DpsSpotPage` | `OptionsWindow.cs` | Draws pussy, anus, and oral hole offset sliders and test toy controls in the DPS options. |
| `FaceRows` | `OptionsWindow.cs` | Draws the DPS facial expression toggles, style pickers, tongue angles, and drool spot pickers. |
| `OptionsWindow` | `OptionsWindow.cs` and others | The options window (the cog in the main window's title bar). |
| `SoundOptions` | `OptionsWindow.cs` | Draws audio toggles, volume sliders, and hearing distance controls in the settings window. |
| `UndressPage` | `OptionsWindow.cs` | Undress - laid out as Glamourer's equipment list (dyes, item, slot): what each slot becomes once it's "off" - nothing, unless something's picked, with its dyes ... |

### Pair

| Class | File | What it is for |
|---|---|---|
| `PairAudioUi` | `PairAudioUi.cs` | Draws per-pair mute speaker buttons, recent sound activity indicators, and custom permission tooltips. |
| `PairListView` | `PairListView.cs` | Draws the searchable, resizable pair list with online, direct, and configured sections in the main window. |
| `PairPermissionsWindow` | `PairContextMenu.cs` | Adds right-click player context menu entries and opens a window to edit one pair's permissions and mute state. |
| `PairRow` | `PairListView.cs` | Snapshot of one direct or auto pair displayed as a row in the pair list view. |
| `PairSettingsMenu` | `PairSettingsMenu.cs` | Draws the cog popup menu for toggling a pair's permissions, emote policies, and unpair actions. |
| `PairState` | `PairListView.cs` | Display status of a pair row in the sync list: online, offline, or paused. |
| `SignHandles` | `PairMove.cs` and others | Draws interactive hand and elbow drag handles for adjusting raised signs, including paired Ctrl-drag motion. |

### Phone

| Class | File | What it is for |
|---|---|---|
| `CrowdList` | `PhoneCrowdUi.cs` | The people around, dropped down from the phone's bar: who's listed (NPCs, players, how near), and each one's look at the camera, hand sign and face. |
| `PhoneButtons` | `PhoneButtons.cs` | What the phone's bars and lists are made of, drawn alike on all of them. |
| `PhoneDevPage` | `PhoneDev.cs` | The dev window's Phone tab. |
| `PhonePoseBar` | `PhonePoses.cs` | On the phone's bar: your sign and your face, each a list between two arrows. |
| `PhoneToolbar` | `PhoneToolbar.cs` and others | Draws the floating bottom toolbar for switching phone cameras, zoom, lighting, captions, framing, and group gaze. |
| `PickList` | `PhonePick.cs` | The lists of hand signs and faces on the phone - yours, and those of the people around: a search, an icon by each, your saved faces first. |

### Pool

| Class | File | What it is for |
|---|---|---|
| `PoolAim` | `PoolAim.cs` | Your shot: where the cue points, how hard it's drawn back, the white ball put down by hand. |
| `PoolBodies` | `PoolBodies.cs` | Whoever plays pool: how they lean over the table, where their hands go on the cue. |
| `PoolCamera` | `PoolCamera.cs` | The camera while it's your shot: down along the cue, or from above. |
| `PoolHide` | `PoolHide.cs` | Whoever's in the way of your shot, out of the picture for as long as that takes. |
| `PoolHud` | `PoolHud.cs` | What's on the screen of a game of pool: the panel, the cue ball from above, the lines on the cloth. |
| `PoolNear` | `PoolNear.cs` | The cue as it's aimed, told right away between those who are close to the table. |
| `PoolProps` | `PoolProps.cs` | What the props ask of a pool table. |
| `PoolStance` | `PoolStance.cs` | Where one stands for a shot, how the cue lies then, and the stroke. |
| `PoolTables` | `PoolTables.cs` | The pool tables: who's at one, the shots, the balls as they roll. |
| `PoolWalk` | `PoolWalk.cs` | Your way round a pool table, to where the next shot's played from. |

### Props

| Class | File | What it is for |
|---|---|---|
| `BubbleArt` | `PropBubble.cs` | Drawing helpers, timing defaults, and color brightening for floating prop bubbles and glass pills. |
| `BubbleButton` | `PropBubble.cs` | One little one. |
| `BubbleOut` | `PropBubble.cs` | Which secondary radial submenu is currently fanned out from a prop bubble. |
| `PassedOutBubble` | `RpOutBubble.cs` | Passed out: a bubble in the middle of the screen, how much longer it is. |
| `PropBubble` | `PropBubble.cs` | UI state, slot, animation timers, and fill color for one floating prop action bubble. |
| `PropBubbles` | `PropBubble.cs` | A small bubble for each thing you hold, made as the climax heart is: its own picture in the glass. |
| `PropHandles` | `PropHandles.cs` and others | Handles world-space mouse picking, placement previews, sliding, and context interactions for placed RP props. |
| `PropMenus` | `RpMake.cs` | A drink made: picked by its name, into the hand in the right glass. |
| `PropOffers` | `RpFeed.cs` and others | Draws hover prompts, bubble actions, and consent choices for props offered to or from nearby pairs. |
| `PropWords` | `RpMore.cs` and others | Encodes and decodes extended RP prop state fields and applies received updates from paired players. |
| `PropsWindow` | `RpTossing.cs` and others | The RP Props window: a hand, what goes in it, what to do with it. |
| `Throwing` | `RpBallGame.cs` and others | Handles aiming, wind-up swings, hoop and dartboard targets, and throwing RP props. |

### Quick

| Class | File | What it is for |
|---|---|---|
| `QuickAction` | `QuickBarTypes.cs` | One thing that can be done. |
| `QuickBar` | `QuickBar.cs` | The Quick Bar: a few slots on the screen, each an action you'd otherwise open a window for. |
| `QuickBarView` | `QuickBar.cs` | The Quick Bar on the screen, as a row of the main window is drawn: its slots and their tooltips, moved by its end, sized with the wheel. |
| `QuickBarWindow` | `QuickBarWindow.cs` | Settings window for configuring the Quick Bar's rows, orientation, lock, size, opacity, and selected slot. |
| `QuickCatalog` | `QuickBarCatalog.cs` | Everything the Quick Action Bar can hold: a list each feature adds its buttons to (in Plugin). |
| `QuickDps` | `QuickBarCatalog.cs` | A DPS with your target, by the spot. |
| `QuickFaces` | `QuickBarCatalog.cs` | The faces you wear: your saved ones and the expressions. |
| `QuickGlance` | `QuickBarTypes.cs` | How things are, looked at ten times a second at most. |
| `QuickNow` | `QuickBarTypes.cs` | How an action is right now - and why, when it can't be done (short, for its tooltip). |
| `QuickPickWindow` | `QuickBarWindow.cs` | Two-column searchable picker window for choosing which plugin action to assign to a Quick Bar slot. |
| `QuickProps` | `QuickBarCatalog.cs` | The props: held, used and put away. |
| `QuickSigns` | `QuickBarCatalog.cs` | The hand signs: made with both hands, or with the one the phone leaves free. |
| `QuickSource` | `QuickBarTypes.cs` | One group in the picker. |
| `QuickState` | `QuickBarTypes.cs` | Live availability state of a Quick Bar action slot: idle, active, waiting, needs target, or unavailable. |
| `QuickTiles` | `QuickBarCatalog.cs` | The main window's buttons: a group for each of its rows. |

### Race

| Class | File | What it is for |
|---|---|---|
| `RaceCamera` | `RaceCamera.cs` | The camera behind your kart, and what's seen of the track from there. |
| `RaceHud` | `RaceHud.cs` | What's on the screen in a race: the places, the map, what you carry, the podium's words. |
| `RaceKeys` | `RaceKeys.cs` | Your hands on the wheel: the keys and the walking that drive your kart. |
| `RaceMenuWindow` | `RaceMenuWindow.cs` | A race before it starts, and how it came out. |
| `RacePodium` | `RacePodium.cs` | What there is to see once a race is over: the podium, the sparks, who stands where. |
| `RaceProps` | `RaceProps.cs` | What the props ask of a race track. |
| `RaceRiders` | `RaceRiders.cs` | Whoever sits in a kart: as small as it takes them, and sat as one drives. |
| `RaceSigns` | `RaceSigns.cs` | The big letters over a race: the countdown, your place, the finish. |
| `RaceSounds` | `RaceSounds.cs` | What's heard of a race: the engines, the bumps, what's said to you. |
| `Races` | `Races.cs` | The little race track: the karts, you in one of them, the race as it's told. |

### Remote

| Class | File | What it is for |
|---|---|---|
| `ArmSync` | `RemoteHands.cs` | These words belong inside each hold. |
| `RemoteHands` | `RemoteHands.cs` | Pairs' hands and leashes on what they hold here, as their states say (HandsSync, LeashSync). |
| `RemoteStates` | `RemoteStates.cs` | Pairs come with their first state and go again: whoever keeps something of theirs lets go of it here. |
| `RemoteToyWindow` | `RemoteToyWindow.cs` | Window and phone-screen overlay for configuring wearable toys, answering remote invites, and controlling levels. |
| `StateIn` | `RemoteHands.cs` | Each part of a pair's state is read on its own. |
| `ToyRemoteSync` | `RemoteToy.cs` | Serializes your active remote toys, offsets, body shake strength, remote commands, and consent lists into sync JSON. |

### Settings

| Class | File | What it is for |
|---|---|---|
| `InteractionStop` | `SettingsWindow.cs` | Executes STOP ALL and /slappy stop, ending active interactions and resetting non-preserved character effects. |
| `KeyBindings` | `SettingsWindow.cs` | Draws keybind capture buttons and right-click popups for action tiles and the climax heart. |
| `MainPanel` | `SettingsWindow.cs` | Renders the main window body with zoom scaling, reorderable action cards, active rows, and sync toolbar. |
| `MainTiles` | `SettingsWindow.cs` | Defines the action tiles in the Together, Fun, and Character groups shared by the main window and Quick Bar. |
| `RightNow` | `SettingsWindow.cs` | Builds the list of currently active hands, kisses, hugs, carries, leashes, props, toys, and animations. |
| `SettingsConnection` | `SettingsOverview.cs` | Gathers sync status, online count, auto-pair reports, nearby pairs, and support headers for the overview UI. |
| `SettingsWindow` | `SettingsWindow.cs` | Main Slappy & Grabby window hosting the collapsible action cards, active status list, and sync panel. |

### State

| Class | File | What it is for |
|---|---|---|
| `StateList` | `StateText.cs` | A list in your state, with its word: there from its first on, nothing at all with none. |
| `StateOut` | `StateOut.cs` | Your state, as pairs are told of it: put together by a list of writers, one for each feature, in the order their words have always had. |
| `StateText` | `StateText.cs` | What the writers of your state (StateOut.cs) have in common: put straight into its text, as it's all written some 30 times a second. |
| `StateTrim` | `StateTrim.cs` | Your state, still too long with all left out of it that a pair keeps as it was (StateOut.cs): what goes then, so that your no and your letting go arrive whatever else is going on. |

### Sync

| Class | File | What it is for |
|---|---|---|
| `ServerLink` | `Sync.cs` and others | Sync: a connection to the relay server. |
| `SyncClient` | `Sync.cs` | Maintains the background WebSocket connection, reconnect backoff, and message queues for the sync server. |
| `SyncMessages` | `SyncMessages.cs` | What the sync server says, a message at a time, however many pieces it comes in. |
| `SyncToolbar` | `SyncToolbar.cs` | Draws the Sync tab's toolbar tiles, pair entry, and search controls, plus dev walking-with-pairs and relay settings. |

### Zoom

| Class | File | What it is for |
|---|---|---|
| `WindowScale` | `ZoomWindow.cs` | The windows' resizing: drag a window's edge or corner and everything in it - text, buttons, sliders, spacing - grows or shrinks with it, its shape kept; nothing's ever cut off. |
| `Zoom` | `ZoomWindow.cs` | One window's resizing (inside its Begin): what's in it drawn as big as the window's been dragged. |
| `ZoomDrag` | `ZoomWindow.cs` | Dragging a window's edge or corner: ImGui's own resize bent onto the window's shape and held between its smallest and biggest zoom, so the frame stays round what's drawn ... |
| `ZoomWindow` | `ZoomWindow.cs` | Base ImGui window for compact plugin panels applying PanelStyle and fixed control width without scaling. |

### Others

| Class | File | What it is for |
|---|---|---|
| `ActorPresetsWindow` | `ActorPresetsWindow.cs` | The actor presets as the player sees them: in the spawn menu, and in a window where they're edited. |
| `ActorsPanel` | `ActorsPanel.cs` | Slide-out drawer on the DPS window for spawning, targeting, offsetting, and posing local actors. |
| `BallKeys` | `BallKeys.cs` | The little panel with the keys while a ball or a dart is aimed. |
| `BodyCommands` | `BodyCommands.cs` | What's typed about your body: hard or soft, cum and what else runs, how full your belly is. |
| `BodyView` | `BodyView.cs` | /slappy test body: a character's body as APE reads it, drawn over the game in colours (again, or its window closed: off) - to see that the surface sits on the drawn body ... |
| `CageWindow` | `Cages.cs` | "Setup cages": gear pieces picked as cages - and each one's hole and drip point. |
| `CharacterListWindow` | `IdleFace.cs` | Base two-column scrollable list window with fixed width and measured footer height for character pickers. |
| `CharacterStatus` | `CharacterStatus.cs` | A status over your name, picked from a few (StatusLine.cs): the first line of your name plate, there for your pairs too - and theirs for you, as your settings say. |
| `ClimaxHearts` | `ClimaxHeart.cs` and others | The climax heart: a big glass button with a heart in it - the heart grows as you hover it, beats while it's going. |
| `CommandTable` | `CommandTable.cs` | The first match wins. |
| `CommandWords` | `SupportSettings.cs` | What's told of a command: its first word, if it's one of ours. |
| `Consents` | `ConsentPrompt.cs` and others | Queues and displays pair permission prompts and stores once, always, or denied consent rules across interactions. |
| `DangleWindow` | `Dangle.cs` | Window for toggling loose limbs, choosing the dangle physics style, and adjusting per-part limpness. |
| `FaceCaptureWindow` | `FaceCapture.cs` | Dev window for cycling held face poses on your character and logging captured face deltas. |
| `FightWindow` | `FightDraw.cs` | Draws the draggable fight action bar, knockout countdown overlay, overhead bars, and fight invite prompts. |
| `FireMenuWindow` | `FireMenuWindow.cs` | A rocket or a battery: what it does, in which colours, how high. |
| `FireProps` | `FireProps.cs` | What the props ask of a firework or a sparkler. |
| `Fireworks` | `Fireworks.cs` | Fireworks and sparklers in the game: every spark drawn on the card (Aftertouch's FireRenderer), their light on what's round them, their smoke ... |
| `FitWindow` | `FitWindow.cs` | As wide as the other windows, as high as what's in it. |
| `FrameStart` | `FrameStart.cs` | What a frame of the windows begins with: the mouse, the screen, the keys. |
| `GposeActors` | `GposeActors.cs` | Reads and updates per-actor DPS hole settings, measured offsets, and crouch levels for GPose and IPC scenes. |
| `GposeStyles` | `GPose.cs` | Serializes a GPose or local actor's settings into a style snapshot so body physics and fluids match pair sync. |
| `GposeWindow` | `GPose.cs` | /slappy gpose - the window (it opens on going into GPose). |
| `HandTuning` | `TuningWindow.cs` | The Tuning window's test mode for "Grab with hands", and the hands' numbers. |
| `HiddenNamePlates` | `TargetCircle.cs` | Hides nameplates and target arrows on real characters while a local companion copy stands in for them. |
| `HoldHandsWindow` | `HoldHandsWindow.cs` | Holding hands: a small window like the carry one - who, the ways of holding them (both hands one of them), where they stand (left / right, forward / back of you), and let go. |
| `HolePresets` | `HolePresets.cs` | Hole presets (Configure Holes, at its top): the three spots saved under a name, loaded again or deleted (asked first). |
| `HonorificPage` | `HonorificPage.cs` | Draws the Honorific title preview, SFW/NSFW stat toggles, and custom title template inputs in settings. |
| `IdleFaceWindow` | `IdleFace.cs` | The Face window: your idle face (main window: Character, Face). |
| `Interaction` | `Interaction.cs` | The grab keys and the mouse: what they do now to whoever's near you - or to whoever's near the actor whose hands the mouse has. |
| `IntroWindow` | `IntroWindow.cs` | The first time the main window opens: a short introduction, page by page - what it is, consent, keybinds, the commands, the Discord. |
| `Ipc` | `Ipc.cs` and others | IPC: another plugin (a timeline, say) sets who's posed into whom in GPose - as the DPS tab does by hand. |
| `IpcFields` | `IpcFields.cs` | IPC: what can be set over it - an actor's GPose settings, a carry's, a leash's... |
| `IpcSettingsChanges` | `IpcGpose.cs` | Saves and actor edits can come before the gates are set up. |
| `JiggleSync` | `Jiggle.cs` and others | What pairs send of their jiggle and reactions. |
| `KeyConditions` | `KeyConditions.cs` | Draws job, HUD layout, sheathed-weapon, and game-override filters controlling when plugin keybinds fire. |
| `KissControls` | `Kiss.cs` | Kissing: like a grab, with the mouth for a hand. |
| `KnotRows` | `Knot.cs` | Draws the experimental knot toggle, position, and pop-in resistance sliders in the DPS window. |
| `KnownCodes` | `KnownCodes.cs` and others | The code each character's known by (CodePins, Sync.cs), in a file of their own: some thousands of them, most of what the settings file was ... |
| `Look` | `Look.cs` and others | Shared UI color palette, themed card backgrounds, icon text, and button widgets used across plugin windows. |
| `NamedCommands` | `NamedCommands.cs` | A face or a sign by its name, or how it begins: /slappy face \[name\], /slappy sign \| emote \| pose \[name\]. |
| `NearbyPairs` | `ServerInfoBar.cs` | Counts nearby paired characters and formats their names and sync codes for the server info bar tooltip. |
| `NoteStyle` | `StatusNotes.cs` | The phone's aim note uses the same spacing and fonts. |
| `OnlineCount` | `OnlineCount.cs` | How many are connected to the sync server now (its /health page) - asked every 30 s while a window showing it is open. |
| `Owed` | `Owed.cs` | Who owes whom from the tables and how much, till it's paid: only on your own computer, nothing's moved by the plugin. |
| `OwedWindow` | `OwedWindow.cs` | Who owes whom from the tables, and what's been settled. |
| `PairList` | `AutoPair.cs` and others | Loads and saves per-character sync keys, direct pair lists, trusted codes, and auto-pair preferences. |
| `PerfWindowView` | `PerfWindow.cs` | /slappy perf: the last few hundred frames as bars - ours in colour at the bottom, the rest grey, spikes in the colour of what they came from - and the last spikes said in words. |
| `PluginTip` | `PluginTip.cs` | Keep the styling local to the tooltip, including tooltips opened from disabled controls. |
| `ServerInfoBar` | `ServerInfoBar.cs` | The game's server info bar (top right): how many pairs are near you - an X while sync isn't connected or the plugin's off. |
| `ShaftTipPick` | `PenisTipPick.cs` | Handles interactive mouse picking of a character's shaft tip vertex and draws its preview marker while settings are open. |
| `SharpFonts` | `SharpFonts.cs` | Sharp text at any window size. |
| `SignsDevPage` | `SignsDev.cs` | The dev window's Signs tab. |
| `SignsWindow` | `CharacterSigns.cs` | Two-column picker window for selecting hand signs, duo emotes, sides, animation, and keep-sign options. |
| `SlashCommands` | `Commands.cs` | What's typed after /slappy, and whom it goes to. |
| `StatsWindow` | `StatsWindow.cs` | Your stats: counted on your own game only, never sent anywhere (but for your Honorific title, if you've one of them) - a card each, given and taken side by side. |
| `StatusLine` | `StatusLine.cs` | The statuses there are, and one as the first line of a name plate's text: put before what's there, and taken off again. |
| `StatusNotes` | `StatusNotes.cs` | Hand lock / Mirror hands status: on screen, as a toast, in the server info bar. |
| `StatusWindow` | `CharacterStatus.cs` | Popup window for picking or clearing the character status label shown over your nameplate to nearby pairs. |
| `SupportSettings` | `SupportSettings.cs` | Which settings may be told in the support log and its export. |
| `SwitchCommands` | `SwitchCommands.cs` | What's typed to turn the plugin, its log and the dev's tools on and off. |
| `TableSizing` | `TableSizing.cs` | How big a card table, a wheel or a board of yours is: set in its menu, and the next one's as big. |
| `TableStatus` | `TableStatus.cs` | Draws the expandable status strip for a seated card or roulette player. |
| `TargetCircle` | `TargetCircle.cs` | Targeting a pair hidden behind their copy: the game's target circle / arrow off for the while (its own setting, as Simple Tweaks' "Hide Target Circle" does it) ... |
| `TestCopyPage` | `TestCloneDev.cs` | The dev window's part on the test copy of you: made, put, moved, frozen, fought. |
| `TimelineWindow` | `TimelineRec.cs` | Dev window for inspecting, scrubbing, recording, and pinning frames on the local or target character's animation timeline. |
| `Toggles` | `UiToggle.cs` | Draws animated pill-shaped ImGui toggle switches styled with the active theme. |
| `TouchRules` | `TouchRules.cs` | What may land on whom without a question: hands and slaps (Touch), thrown items, 18+ fluids. |
| `ToyPanel` | `ToyWindow.cs` | Shared ImGui slider, label, and reset-button helpers for uniform plugin control panels. |
| `ToySettings` | `Toys.cs` | Draws the Settings window's Devices tab for Intiface Central connection, device routing, and panic-stop controls. |
| `ToyboxWindow` | `ToyWindow.cs` | The Toys window: a hand and what's in it, the toys, then the picked one's look and how it moves - laid out as Signs and Face are. |
| `TuningRows` | `TuningWindow.cs` | Shared slider helper with Ctrl-click value entry tooltips for the physics tuning window. |
| `TuningWindow` | `TuningWindow.cs` | Tuning: every number of every part, live. |
| `UiTidy` | `UiTidy.cs` | Something threw half way through drawing: what it had open is shut, what it had pushed is taken back. |
| `UndressControls` | `Undress.cs` | Handles the undress key, redress command, and synced undress requests and refusals between pairs. |
| `WalkSync` | `LeadSwap.cs` and others | Serializes and parses follow-target and leading-walk state packets exchanged between paired players. |

## 6 Plugin

| Class | File | What it is for |
|---|---|---|
| `Endings` | `Endings.cs` | Everything that ends, when the plugin's unloaded, turned off, or you've logged out. |
| `FrameLists` | `Frames.cs` | What we do in a frame, in order (FrameSteps.cs: each on its own). |
| `FrameWatch` | `FrameWatch.cs` | Runs one part of a frame, timed - and says in the log what held a frame up, and whether the bone update runs once in each. |
| `Frames` | `Frames.cs` | Runs the lists: before the game's own update (OnFrameworkUpdate), on its bone update (OnRender) and as the windows are drawn (OnDraw). |
| `Plugin` | `Plugin.cs` and others | Slappy & Grabby: hold a key, then click a part of a character to slap it or hold the click to grab and pull it. |
| `WarmUp` | `Warm.cs` | The plugin's code compiled ahead, on a few quiet threads as it loads: .NET compiles a method the first time it's run - left to that ... |
