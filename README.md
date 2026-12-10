# The Chronoskimmer

Fourth beta playtest build for a Slay the Spire 2 character mod. The branch contains the project, the 88 card and nine relic models from the design, the character and starter deck, and English localization. Some models use interim implementations. Review the gaps below before treating this as a playable release.

## Build on a machine with the game

This branch was compiled against the shipped **v0.114.0** Linux game assemblies. The game manifest requires at least 0.114.0. Verify the installed Steam beta before loading the package. Later game builds and stable are unverified. The project pins BaseLib 3.4.9 and uses Godot .NET SDK 4.5.1 and .NET 9. RitsuLib is not a dependency.

1. Select the beta in Steam and record its version and build ID. Install BaseLib 3.4.9 and its BaseLib Compatibility Helper from the same release.
2. Install the .NET SDK and the game's matching MegaDot or Godot .NET version with export templates.
3. If needed, copy `local.props.example` to `local.props` and set `Sts2Path` to the install folder and `GodotPath` to the engine executable. Override `Sts2DataDir` if Steam uses a different data layout.
4. Run `dotnet build Chronoskimmer.sln`. Resolve any differences with that beta's assemblies before packaging.
5. Run `dotnet publish Chronoskimmer.csproj` to produce the mod in `artifacts/Chronoskimmer/`. Copy the resulting `.dll`, `.json`, and `.pck` into a `Chronoskimmer` subfolder under the game's mods folder. The publish command can also install directly with `-p:InstallMod=true`.
6. Launch the beta, check that the mod loads, and start a Chronoskimmer run. Confirm 75 HP, 99 gold, five Chronoskimmer Strikes, five Chronoskimmer Defends, Future Strike, Third Eye, and Sands of Time.

## Build without installing the game

Use `dotnet build Chronoskimmer.sln -c Release -p:UseSts2ReferencePackage=true` to compile against the pinned [Book.StS2.RefLib](https://www.nuget.org/packages/Book.StS2.RefLib) package. To reproduce the test package, import the project with Godot 4.5.1, then run `dotnet publish Chronoskimmer.csproj -c Release -p:UseSts2ReferencePackage=true -p:GodotPath="/path/to/Godot"`. On macOS, `GodotPath` points at the executable inside the app bundle. .NET and the game reference assemblies are build inputs. The zip contains only the mod DLL, manifest, and PCK.

## Review notes

| Feature | Behavior to playtest |
|---|---|
| Delayed damage and Block | Attack damage uses live modifiers at resolution and preserves the Slowed multiplier from the original play. The forecast accounts for expiring Block, known Flutter stacks across individual hits, and Hard to Kill. Check Weak gained or lost during the turn, Artifact, non-attack damage, Thorns, and enemies summoned into an existing area queue. The forecast uses observed combat state and accounts for Flutter spending a stack only after an unblocked powered hit. Test Time Loop at 20% and 30% for both Delayed damage and Block, Déjà Vu Strike after positive HP damage, and Stuck on Replay with pending entries on both sides. |
| Sands of Time and Aeondust | Drag from a deck edge with the native targeting arrow when the card requires a target. Confirm cancellation, top and bottom targeting, and charge consumption on the host and the other peer in multiplayer. Preview cards use private instances of the native card scene. Try consecutive reward screens to check the reported overlap. |
| Scry and Buried | Scry shows the active cards, known cards outside the selection, and remaining cards with unrevealed order. Discard by clicking and reorder using the arrows. Compare Scry 3 followed by Scry 1, then try the same sequence with Aeondust and in multiplayer. |
| Cards and discovery | The revised roster introduces Chronoskimmer-specific Strike and Defend cards, removes stances, and excludes HP and gold cards marked ineligible for combat generation. Large Capsule looks up the character’s Basic cards with the Strike and Defend tags. Check Echoing Strike after a player dies, Vivid Visions skipping selection, and both rarity upgrades. Test Rewind on a first turn and after ending a turn with Block, and test Temporal Research kills from both immediate and Delayed damage. |
| Shape Reality | A grey combat overlay places synchronized number controls near the associated UI. It covers HP, Block, energy, power stacks, pile counts, card costs, and Delayed hits. Enemy intents, arbitrary card effect numbers, and relic counters still need controls. |

## Verification and references

The Release package was built against the shipped beta DLL with zero warnings or errors. Source checks compare all 88 card models and nine relic models with the design files and English localization. The checks also cover Harmony signatures, damage forecast arithmetic, and loading the packaged PCK in headless Godot.

This build keeps the model IDs from iteration 3 for Stuck on Replay and Déjà Vu Strike so existing saves can load those cards by their original IDs. The CSV uses parentheses to mark upgrade changes. For example, Premonition and Stuck on Replay lose Exhaust when upgraded, while One with Everything gains Delayed damage and Block. Temporal Research's Fatal bonus applies to that combat copy.

Both Docker launches stopped at Steam initialization because the container had no running Steam client. The build still needs a signed-in v0.114.0 game session to verify gameplay, multiplayer targeting, and the intermittent card reward overlap. The damage forecast does not predict future enemy intents, and Shape Reality still lacks controls for enemy intents, arbitrary card numbers, and relic counters.

The project scaffold and unchanged placeholder art come from [Alchyr's character template](https://github.com/Alchyr/ModTemplate-StS2/tree/48151e01a97be713286f27c7f00511d4dc1cacec/content/CharacterModTemplate). Keep the art paths centralized when replacing placeholders. The source uses [BaseLib](https://github.com/Alchyr/BaseLib-StS2/tree/ded1337ad1f43acbc37331a438cfff9f6408a0a8), the [mod setup guide](https://github.com/Alchyr/ModTemplate-StS2/wiki/Setup), and the [commands cookbook](https://github.com/Alchyr/ModTemplate-StS2/wiki/Common-Commands-Cookbook) as references. The design inputs are preserved under [design](design/), with the [card coverage index](design/card-coverage.md) and [third playtest feedback](design/third-playtest-feedback.txt).
