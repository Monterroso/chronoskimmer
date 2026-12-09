# The Chronoskimmer

Beta test build for a Slay the Spire 2 character mod. The branch contains the project, the 86 card and nine relic models from the design, the character and starter deck, and English localization. Some models use interim implementations. Review the gaps below before treating this as a playable release.

## Build on a machine with the game

This branch was compiled against the published **0.114.0-beta** reference assemblies. The game manifest requires at least 0.114.0. Verify the installed Steam beta before loading the package. Later game builds and stable are unverified. The project pins BaseLib 3.4.9 and uses Godot .NET SDK 4.5.1 and .NET 9. RitsuLib is not a dependency.

1. Select the beta in Steam and record its version and build ID. Install the matching BaseLib runtime mod.
2. Install the .NET SDK and the game's matching MegaDot or Godot .NET version with export templates.
3. If needed, copy `local.props.example` to `local.props` and set `Sts2Path` to the install folder and `GodotPath` to the engine executable. Override `Sts2DataDir` if Steam uses a different data layout.
4. Run `dotnet build Chronoskimmer.sln`. Resolve any differences with that beta's assemblies before packaging.
5. Run `dotnet publish Chronoskimmer.csproj` to produce the mod in `artifacts/Chronoskimmer/`. Copy the resulting `.dll`, `.json`, and `.pck` into a `Chronoskimmer` subfolder under the game's mods folder. The publish command can also install directly with `-p:InstallMod=true`.
6. Launch the beta, check that the mod loads, and start a Chronoskimmer run. Confirm 75 HP, 99 gold, five Strikes, five Defends, Future Strike, Third Eye, and Sands of Time.

## Build without installing the game

Use `dotnet build Chronoskimmer.sln -c Release -p:UseSts2ReferencePackage=true` to compile against the pinned [Book.StS2.RefLib](https://www.nuget.org/packages/Book.StS2.RefLib) package. To reproduce the test package, import the project with Godot 4.5.1, then run `dotnet publish Chronoskimmer.csproj -c Release -p:UseSts2ReferencePackage=true -p:GodotPath="/path/to/Godot"`. On macOS, `GodotPath` points at the executable inside the app bundle. .NET and the game reference assemblies are build inputs. The zip contains only the mod DLL, manifest, and PCK.

## Review notes

| Feature | What's in this branch | What needs follow-up |
|---|---|---|
| Scry and Buried | Native discard picker, deterministic slot-by-slot reorder, remembered cards, and shuffling Buried cards to the end. Aeondust adds the bottom card and one extra top card to the normal Scry range. | Replace ordering prompts with the requested unified drag-and-drop grid, and expose Scry memory in the standard draw-pile viewer. |
| Sands of Time and Aeondust | Upgrade via Touch of Orobas, draw-pile readout, and once-per-combat play controls in single-player. | Use native full card previews and deck-stack artwork. Multiplayer play controls need a game action that all peers can replay. |
| Delayed damage and Block | Ordered attack entries, separate hit counts, a scrollable readout, BaseLib health forecast, and vanilla next-turn Block. | The preview subtracts existing Block only. Predicted enemy intents, triggered Block such as Louse Progenitor, final damage multipliers, hover targeting preview, scroll audio and username abbreviations still need work. Same-color entries currently use player numbers. Time Loop requeues damage only. |
| Discover | Randomized pools, Branching Paths composition, Curiosity, Multiple Timelines, and Decrepit Map for this mod's selections. | Base-game Discover effects do not yet trigger these modifiers. Premonition uses an explicit list of next-turn cards in addition to Retain. |
| Stances | One stance at a time, exit effects, and a Mental Fortress trigger. | Status ordering and impending replacement highlighting still need native UI integration. Wild Stance randomizes drawn card costs through the turn rather than applying a separate displayed Confused status. |
| Shape Reality | Dusty Tome grants the card. A synchronized selection dialog can alter HP, Block, energy, power stacks, pile counts, card costs, and queued Delayed hits. | The requested greyscale, on-screen click targets, attack-intent editing, card effect numbers, and relic counters are not wired. |
| Combat edge cases | Card and relic effects have source for review, including several assumptions where the brief is open-ended. | Borrowed Time assumes deferred HP loss comes due at the end of the owner's next turn. Conjure Blade creates a free Expunger with its hit count set by the originating X spend. Check those interpretations, stacking, half-turn timing, autoplay, multiplayer attribution, and queue persistence with the intended beta. |

A focused first game pass would be Future Strike and Future Pummel against a blocking enemy, Third Eye and Aeondust through a reshuffle, a stance change with Mental Fortress, then Dusty Tome and Shape Reality. Follow with a multiplayer run where both players queue damage on the same enemy. Check both players' queues and the replay log before extending these hooks to stable.

## Source checks and references

The review used C# syntax parsing, card and relic IDs checked against the reference CSVs, localization and project file parsing, template asset path checks, and Git whitespace checks. The Release build and local package publish succeeded using .NET SDK 9.0.321 and Godot 4.5.1. The reference package emits three warnings for a duplicate access-check attribute also provided by Harmony. A separate Godot process mounted the published PCK, read all 86 card localization pairs, and loaded an imported texture. Reference assemblies preserve API signatures but have no game implementation. No Steam game installation was available for a launch or gameplay check.

The project scaffold and unchanged placeholder art come from [Alchyr's character template](https://github.com/Alchyr/ModTemplate-StS2/tree/48151e01a97be713286f27c7f00511d4dc1cacec/content/CharacterModTemplate). Keep the art paths centralized when replacing placeholders. The source uses [BaseLib](https://github.com/Alchyr/BaseLib-StS2/tree/ded1337ad1f43acbc37331a438cfff9f6408a0a8), the [mod setup guide](https://github.com/Alchyr/ModTemplate-StS2/wiki/Setup), and the [commands cookbook](https://github.com/Alchyr/ModTemplate-StS2/wiki/Common-Commands-Cookbook) as references. The design inputs are preserved under [design](design/), with the [card coverage index](design/card-coverage.md).
