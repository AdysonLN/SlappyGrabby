# Pairs: state, consent and other plugins

Two players who both use the plugin see the same thing, because each tells the other what they are doing and each works out the poses for themselves. This page describes how a player's state goes out and comes in, who may do what with whom, and what other plugins can ask of us. The frame, logs and settings are in [core.md](core.md), the windows for pairs in [windows.md](windows.md), the features that send something in [body.md](body.md), [people.md](people.md), [props-and-phone.md](props-and-phone.md) and [dps.md](dps.md).

```mermaid
flowchart LR
    F["features"] -->|"their words"| SO["StateOut"]
    SO --> SL["ServerLink"]
    SL <--> SC["SyncClient"]
    SC <-->|"web socket"| R["relay server"]
    SL -->|"a pair's message"| RS["RemoteStates"]
    RS --> SI["StateIn"]
    SI --> RP["RemotePlayer"]
    RP --> RH["RemoteHands"]
    RP --> F
    C["Consents"] --> RH
    C --> F
```

Three ideas carry the whole area:

- **A state is complete.** Every message says all that is going on with a player now, not what changed. Whoever misses one, or comes later, is right again with the next.
- **What isn't there is off.** A word that is missing means "none", "off" or "no", in every version. So features write nothing while they are idle.
- **Each side decides about itself.** A pair's message is a wish. What it does to your character is decided on your computer by `Consents`.

## Who is a pair

`PairRoster` (in `Sync.cs` and `AutoPair.cs`) knows your own code, the codes of others and what they may do. `AccessOf(uid)` answers with a `PairAccess`:

| Access | How it comes about |
| --- | --- |
| `Direct` | Both have added each other's code |
| `Auto` | Another sync plugin already syncs you two, and both have auto pairing on |
| `None` | Neither, or paused |

`Pairs` (`Pairs.cs`) leads from a code, an ident or an address to the `RemotePlayer`: `ByCode`, `ByIdent`, `For(actor)`. A `RemotePlayer` is everything known about one pair. It consists of one struct for each feature, such as `Grabs`, `Leashes`, `Kiss`, `Consent` or `Walk`. They are structs held in fields, so **always write through the `RemotePlayer`** (`remote.Kiss.KissTo = …`). A copy in a local variable is only a copy.

People are named by an ident, a hash of the character's name and home world (`SyncCodes.CharacterIdent`). A name never goes out. Idents are the same for everyone, so two pairs can talk about a third person.

`AutoPairs` asks the other sync plugins who they sync near you, in the step "ask sync plugins". It has to be there, in the game's own update, because some of them answer only then. A person who is redrawn vanishes from their answer for a moment, so somebody found is kept a little longer. Permissions, though, always ask the latest answer (`IsLocalAutoPair`).

`KnownCodes` remembers which code belongs to which character. A code that claims to be a character known under another code is not believed while the known one is around. Once that one is quiet (a reinstall, another PC) the new code is them, and nobody is asked (`KnownCodes.TakesOver`): at most three characters a code. Without this, anyone could take a friend's place while they are there. What was refused stays refused for a new code. What was allowed does not carry over (`PairList.AutoPrefAs`).

`PairList` owns your list and permissions, one file for each of your characters.

## The connection

`ServerLink` (`Sync.cs`, `AutoPair.cs`) runs in the step "sync". It connects, takes messages, and sends the state.

- `SyncClient` has its own loop on a background thread, and connects again after growing pauses. The inbox and outbox are limited. **Messages are only read on the game's thread**, for a small time budget in each frame, so a crowd after a loading screen spreads over several frames.
- `SyncEndpoint` accepts only encrypted addresses, because the sync key goes over the line.
- `SyncMessages` puts a message together from its pieces and stops at a maximum length.
- "here" tells the server which character you are and where. The server forgets your state when you change place, so `StateOut.Again` sends it once more after each "here".
- `Session` is a random number for each connection. A pair who sees a new one knows that you have started again and have nothing of theirs any more (`RemoteStates.Restarted`).
- `Replaying` is true while an old, held message is being read. Things that count, such as an invitation, must not begin because of it.
- A state that comes before its sender's character is found is held and tried again.

Turning the plugin off keeps the connection for a moment, so that pairs hear you let go. Then `StopSync` ends it. Suites: SyncMessages, Contracts.

## State out

`MakeStateOut` in `StateTable.cs` is the list of who writes. Each `StateOut.Part` is a name and one feature's writer. A writer adds its words to the text, each with a comma before it, and adds nothing while there is nothing to say. The list's order is the order of the words, and the reader's list has an order of its own, so the two don't have to match.

`StateOut.Send` runs in every frame and does this:

1. It puts the state together, a few dozen times a second. When a hand takes hold or lets go, it does so at once.
2. It compares the result with what was last sent. Only something new goes out, and at most about ten times a second. **Features set no "changed" flag**, because one forgotten flag would mean that pairs never hear of it.
3. A writer that throws keeps its last words. Leaving them out would say "over" or "no".
4. Numbers that are not finite become 0, because one of them makes the whole message unreadable.
5. The stamp, which is the time for pair emotes and animations, is added after the comparison. It is not news by itself.
6. Pages fill the room that is left: props in detail (`propWords.RpTellSome`) and kept fluids (`KeptFluidSync`). They are too long for one message, so each message carries a few.

Write numbers with `text.Number(value)` and lists with `StateList` (`StateText.cs`). They write the same text in every language of Windows.

### Size

The relay takes a message of 8 KB. `StateOut.MostBytes` stays a little below. If a state is longer, less goes out, a level at a time:

| Level | What is left out |
| --- | --- |
| `StateOut.Props` | The details of what you hold |
| `StateOut.Looks` | How things of yours look and react |
| `StateOut.Moves` | Jiggle, mouth and holes |
| `StateOut.FarYes` | Your yes to hands and leashes, for pairs who aren't near |
| `StateTrim.Fit` | The longest words of the rest |

`StateTrim` knows three kinds of words. `Must` words are never left out: hands, refusals, letting go, and everything that is counted. A count that is missing reads as 0, and when it comes back the thing would be done again. Of the words that may go, `anim` stays if it is enough to leave out others: without it a shared animation ends for good, while the others come back by themselves. `Yes` words are what you agree to. They go after everything else that may go, because without a yes something merely ends. `Refused` are lists of people, which are shortened only as the last resort. If even that isn't enough, `tx`, `ntw` and `nfl`, the lists of those whose touch, thrown items and fluids you refuse, become `*`, which refuses everybody's.

The reason behind the order: **a no and a letting go must arrive whatever else is going on.**

## State in

`RemoteStates.Take` finds or makes the `RemotePlayer` and gives the message to `StateIn`. `MakeStateIn` lists the readers. Each runs by itself, and one that throws costs only its own part. It is logged once for each pair and part.

The readers' order has a meaning: consent, refusals and letting go come first, so that what follows is judged by what the pair says now. Yanks, being led and walking come last, because they act on hands and leashes already read.

**Everything that arrives is untrusted.** A pair may run another version, or something else altogether. A reader therefore:

- takes numbers with the methods of `JsonNumbers.cs`: `NumInt32`, `NumSingle` and `Finite`, or `Int`, `Num` and `Vec` with a fallback;
- clamps each to the range its feature allows, and checks an index before using it;
- limits the length of lists and texts (`SyncCodes.Str` does so for texts);
- resets its field when the word is missing;
- never acts on a count in the first message, only when it rises later (such fields start at -1, which means that nothing has been heard yet).

What has been read is only kept. The steps of the frame put it into effect:

- `HandsSync.Receive` and `LeashSync.Receive` read hands and leashes into `Wanted` and `WantedLeashes`.
- `RemoteHands.Update` runs in the windows' part of each frame. It finds the characters meant, asks `Consents`, and gives the pair's hands real holds like your own. From there on, `Bones` treats everyone's hands alike ([body.md](body.md)).
- The other features read their struct in the `RemotePlayer`.

`RemoteStates.Drop` ends everything of a pair who has left, been unpaired or appears as another character. What a feature keeps under a pair's code outside of `RemotePlayer` has to be forgotten there.

In GPose a pair is seen as a copy. `ShowOn` tells the `RemotePlayer` which character stands for them, and `ForStyle` is a `RemotePlayer` that only carries looks, for posed actors.

## Other versions

Pairs rarely update on the same day, so every state must be readable by older plugins and older states by yours. The rules:

- **Never change what a word means or how it is written.** Take a new word.
- **Never use a word again that an older version had for something else.** That is why "grabs turn you" is written as `gtw`: `gt` is a word of another feature. Its reader takes a plain number in `gt` as well, since older versions say it there.
- **A word that is missing must mean what happened before the word existed.** An older plugin never sends it.
- **Lists that are read by position only grow at the end.** This goes for signs, voices, styles and the like.
- **A yes gets narrower only by an additional word.** An older plugin reads the plain yes and stays as generous as it was. The exceptions go into a word of their own, like `lx` beside `lk` for leashes. Where that would allow too much, the plain yes must not be sent.
- A pair on an older plugin sees nothing of a new feature. They must not see something wrong: no hand reaching into the air, no pose without its partner.

Where a setting of a pair's isn't sent, `ActorSettings.SentNone` says so. The feature is then off for them. **Never put your own setting on them instead.**

The suite Contracts holds all this. `Wire.cs` runs one thing at a time and compares each state byte by byte with references made from builds of earlier versions, in `tests/Contracts/reference`. It also reads those builds' states and compares what is made of them. A wanted difference is a line with its reason in `differences.txt`. `Writers.cs` checks that every writer is heard in some case, that no word is written twice, and that every word has been decided on for `StateTrim`. `Arrive.cs` checks that refusals get through when there is too much to say. **Never write a reference from today's build**: it would then agree with whatever the build does.

## Consent

`Consents` is the one place that answers whether a pair may do something to you. It is one class in several files: `ConsentRules.cs` (carrying, kissing, DPS, toys, undressing, fights), `HandConsent.cs`, `LeashConsent.cs`, `PairPermissions.cs`, `DpsLive.cs`, `RpHitThem.cs` and `ConsentPrompt.cs` for the question itself. What lands on somebody without a question is in a class of its own, `TouchRules`, reached as `consents.Touch`.

An answer comes from three places, in this order:

1. **A no.** After "Deny" the same question is not asked again for a while, whatever the pair's plugin does.
2. **A yes for this once.** It ends a moment after the thing itself has ended. If the connection drops, or the pair is redrawn, the same character at the same place gets it back for a few seconds (`OnceAgain`).
3. **The permission kept.** `PairList.Chosen` looks at the pair's own ticks (`SyncPair`), then at those of an auto pair (`AutoPairPref`), then at the defaults for everyone.

"Always" sets the tick of that pair. For an auto pair the choice is kept with the character, together with a mark that it is their own (`OwnHands`, `OwnLeash` and so on), so that later changes of the defaults do not touch it.

Rules:

- **Ask `Consents` at the moment something is done, not only when it begins.** A permission can be taken back while it goes on, and it must end then.
- **Your yes doesn't make theirs.** Being allowed to leash somebody doesn't allow them to leash you. Only holding hands is mutual (`HandsAgreed`): asking counts as your own yes.
- **A yes to one thing isn't a yes to more.** A leash that needs the 18+ permission is asked about by itself, and a yes to one DPS spot is for that spot.
- **For somebody who isn't your pair, only their own plugin's word counts.** `LeashTakenBy`, `TouchRefused` and `HairRefused` pass it on, so that what one refuses isn't seen by anyone else either.
- **With the 18+ options hidden, DPS, undressing, toys, 18+ leashes and being carried upside down are refused**, not asked about (`DeclinesDps`, `DeclinesUndress`), since the question itself would show them. An 18+ leash or carry goes on without a question only where both its own tick and the 18+ one allow it.
- While you are passed out, kisses and DPS are not accepted, whatever is ticked.
- `EndOneTimePermissions` belongs to STOP ALL: every yes for once ends, ticks stay.
- `ConsentsForget` ends everything on logout and when turned off.

### The question

A feature calls `ConsentPrompt(id, remote, name, message, token)` in every frame in which its question is open, and gets a `ConsentChoice`. `Pending` means that nobody has answered. `Settings.ConsentNotifications` decides whether it shows as a window or as one of Dalamud's notifications. Closing a notification is a no.

Only one question is open at a time. Those that run out by themselves, such as an undressing or an invitation to a fight, come before the others, and one that has waited long goes to the end of the line. The buttons don't react during the first moment, because a click meant for the game would otherwise answer.

`HandAsking` and `UpdateLeashConsent` look every frame for pairs who want something that isn't agreed yet.

### Holding hands

A hand on a pair's hand is a question to them. `HandAsking.State` says whom you accept and whom you just refused, and `Receive` takes the same from them. Until both have agreed, the hand waits: it is held and sent, but shown on nobody's screen (`HandHold.Waits`, which makes it `Away`). `Consents.HandWaits` decides that for each screen: `HandAsking.WaitForYes` asks it for your hands, `RemoteHands.Update` for pairs' hands, between two others too, by the yes the one held has sent (`hk`). Whoever isn't paired with the one held goes by what the holder says (`wt` beside the hand). A holder on an older version doesn't say it, so there the hand is seen at once. A waiting hand isn't taken into GPose. While nothing has been heard from them, a hand that is shown stays, and a new one isn't shown. `LetGoOfRefused` takes your hands off whoever has said no in the meantime.

`HandAsking.ReceiveLetGo` handles the other's STOP ALL: when their count `lg` rises, your hands on them let go, and an active hold-hands key goes off too.

### Touch, thrown items and 18+ fluids

Three permissions nobody is asked about, since they are over in a moment. They are on until taken off. `TouchRules` has all three:

| Permission | What it covers | Yours for a pair | Theirs for you | Word |
|---|---|---|---|---|
| Touch | Grabs, slaps | `PairTouchAllowed` | `TouchRefused` | `tx`, `txo` |
| Thrown items | Being hit by what is thrown | `PairThrowsAllowed` | `ThrowsRefused` | `ntw`, `ntwo` |
| 18+ fluids | Fluids landing on you, group climaxes | `PairFluidsAllowed` | `FluidsRefused`, `ShotRefusals` | `nfl`, `nflo` |

Hands on hands, kisses, leashes and the rest have their own permission, and Touch has no say in them.

Touch was the only one once. So `ntw` and `nfl` are only sent where they differ from `tx` for somebody around, and one that is missing is taken as `tx` says. In saved settings the other two are empty until `TouchSplit` fills them in with what Touch was.

### How to add a permission

1. Add a value to `ConsentKind`, at the end.
2. Add the saved tick to `SyncPair`, `AutoPairPref` and the default to `Settings`, with an `Own…` mark. The default is no, except for what is never asked about.
3. Write its rule in `ConsentRules.cs` or a part of `Consents` of its own: accepted, refused for now, asked, ended. Take part in `DenyConsent`, `RecordConsent`, `DropConsent`, `EndOneTimePermissions` and `ConsentsForget`.
4. Tell pairs the yes and the no with two words (next section). The no goes into `StateTrim`'s `Must` and `Refused`, the yes into `Yes`.
5. Show it in `PairPermissionsWindow` and in the settings' Consent page ([windows.md](windows.md)). Permissions are never hidden with the 18+ options.
6. Add cases to `ConsentAnswers.cs`, `Wire.cs` and `Arrive.cs`, and run Contracts and AdultOptions.

## How to add a word to the state

Say a feature `Glow` wants pairs to see its colour.

1. **Choose the word.** It is short, new in every version (search the source, `StateTrim.cs` and `tests/Contracts/reference`), and missing means "off".
2. **Write it** in the class that owns the feature. Write nothing while it is off or as it comes by default. Use `text.Number`.
3. **Add a `Part`** as the last one in `MakeStateOut`. If a pair loses nothing but looks when it is missing, give it the level `StateOut.Looks` or `StateOut.Moves`.
4. **Keep what arrives** in the feature's struct in `RemotePlayer` (`RemoteHands.cs`), or in a new struct for a new feature. An event is a count starting at -1.
5. **Read it** in the feature's class, checked and clamped, and add the reader to `MakeStateIn`. Take the same name for the part as in `MakeStateOut`.
6. **Forget it.** Kept by code somewhere else, it has to go in `RemoteStates.Drop`.
7. **Decide what happens when there is too much.** A refusal or a count goes into `Must` in `StateTrim.cs`, a yes into `Yes`. Everything else is written into `MayGo` in `tests/Contracts/Writers.cs`.
8. **Ask for consent** if it does something to the other's character, on their side, in the step that carries it out.
9. **Add a case** to `Wire.cs` in which your writer has something to say. For a check of what is read, put a state into `tests/Contracts/reference/states.txt`.
10. **Run Contracts.** A new word is only counted. If something old differs, the word isn't new or a part has changed: fix that, don't explain it away in `differences.txt`. Run Garbage too, because the state is put together many times a second.
11. **Think of the older pair**: what do they see while you use it? If it is worse than nothing, send less.

## Other plugins

`Ipc` registers what other plugins may call. It is one class in `Ipc.cs`, `IpcGpose.cs`, `IpcAlign.cs` and `IpcLive.cs`. **It only translates**: object table indexes into characters, JSON into settings, and then it calls the owner. No rule of a feature lives here.

`IpcGates` makes the gates. Each name begins with "GrabbySlappy.".

| Gates | What for | Owner |
| --- | --- | --- |
| `Api.Version`, `IsEnabled` | Whether we are there and on | `Ipc` |
| `Dps.…` | Switching DPS on, posed pairs in GPose or with guests, speed | `GposeLinks`, `ExternalTiming`, the DPS classes |
| `Actors.…` | (`Guests`) Another plugin's own client-side characters taking part outside GPose, told again while they are there | `GuestActors` |
| `Dps.Live.…` | A DPS between real players, with their consent | `Consents`, the DPS classes |
| `Gpose.…` | Links, actors and settings of a posed scene, and the event `Gpose.Changed` | `GposeLinks`, `GposeActors`, `ActorSettings` |
| `Anim.…` | Animations started together with pairs | `AnimationSync` |
| `Heart.…` | The climax heart | The hearts |

- A gate called from another thread than the game's returns its safe answer and does nothing. Only gates added with `anyThread` answer there. They may read only what is safe on any thread.
- An error in a gate never reaches the caller. It is logged, and the safe answer is given.
- Characters are named by their index in the object table, never by address, because an address may be stale when it arrives.
- The settings a plugin may read and write in GPose are one list of `IpcField<T>` in `IpcFields.cs`. The list makes the schema, the reading and the writing, so these can't disagree.
- `IpcSettingsChanges.Touch` notes a change, and the step "ipc changes" raises the event once for many of them.
- Another plugin gets no way past `Consents`: what it asks of a real player is asked like anything else.

What a gate is called, takes and returns stays as it is, like a word of the state. Other plugins are built against it.

### How to add a gate

1. Write the method on the class that owns the matter. It takes a character or a value and doesn't know about IPC.
2. Add a line in `RegisterIpc`, `RegisterGposeIpc` or `RegisterLiveIpc`: name, a small method that translates, and the safe answer.
3. Leave `anyThread` out, unless everything it reads may be read from any thread.
4. Unregistering needs nothing: the "ipc" row in `Stops` ends all gates.
5. Run Contracts. Its references `ipc.txt` and `gates.txt` say what earlier versions had. What is new is only counted.

## Which suite holds what

| Suite | What it holds |
| --- | --- |
| Contracts | States out and in against earlier versions, sizes, consent, IPC |
| SyncMessages | Messages in pieces, lengths, closing |
| Sound | What a pair may make you hear |
| PairEmotes | Emotes started together |
| StopAll | That the connection and the consents have their place among what ends |
| Garbage | What building a state allocates |
