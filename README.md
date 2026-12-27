# The Chronoskimmer

Native UI follow-up build for a Slay the Spire 2 character mod. The branch contains the project, the 88 card and nine relic models from the design, the character and starter deck, and English localization. Some models use interim implementations. Review the gaps below before treating this as a playable release.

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
| Delayed damage | Live modifiers, such as Weak, Vulnerable and Strength, apply when the hit resolves. Slow, Pen Nib, Vigor and Gigantification are captured when the damage is queued. The preview includes supported Weak, Shrink and Strength loss intents. Intangible an enemy had when its turn started wears off before Delayed damage resolves. Intangible gained during its turn limits each Delayed hit to 1. Nemesis (Test Subject) applies its Intangible before Delayed damage resolves. Enemies summoned or revived after an area attack join its pending hit. Curl Up and Skittish react to Delayed attack hits. Thorns uses the game's normal retaliation. |
| Borrowed Time and Time Loop | Borrowed Time shows pending HP loss in the queue and health bar. Check that damage animates only when due or triggered by Stuck on Replay, and that each enemy hit is borrowed once. Test Time Loop with Instant Gratification and verify the diminishing hits reuse one orb that keeps moving between hits. |
| Scry and deck edges | The native selection screen handles Scry discard, confirmation, card inspection, and peeking. Its footer uses native arrow buttons and card holders to reorder and display known and unknown cards. Deck-edge play uses the hand’s mouse controller, holder, and targeting. Test Sands of Time and Aeondust with cancellation, a drag into the play area, and multiplayer targeting. |
| Card numbers | Immediate attack values use the native damage preview. Temporal Research uses native Fatal eligibility and saves the increase on the original deck card. Check Rewind after ending a turn with Block, and confirm Echoing Damage only uses contributions from the current fight. |
| Shape Reality | The native overlay stack, Back button, and arrows handle the edit flow. The controls sit beside the game’s HP, Block, power, and card-cost displays where available. Test cancellation, an edit, and a pile adjustment using the native selector. |
| Hand and pile selection | Card effects choose through the native hand, draw, discard, or exhaust picker. Check Vivid Visions can skip its discard selection, and test effects that select multiple hand cards. |
| Replacement cards and potions | For the Chronoskimmer, God Byrd is replaced by Temporal Byrd (30 (40) Delayed damage to ALL enemies) wherever a card is created: rewards, shops, events, Discovery and other random generation. Its cost and rarity follow God Byrd, and its artwork is God Byrd's, flipped and inverted at runtime. When its Delayed damage resolves, it plays God Byrd's attack effect and sound, mirrored horizontally. Temporal Flex replaces the Flex Potion: its Strength lasts until the start of the next turn, and its sprite is the Flex Potion's, inverted. |
| Omniscience and Lessons of the Past | Omniscience shows its buff before the selection screen opens, then plays the chosen card twice through the game's replay count. Powers come into play twice and are not exhausted; other cards are exhausted after the second play. Lessons of the Past grants 2 Strength (plain Strength, no separate buff) for the rest of combat each time it enters the Discard Pile. |
| Playtest 26 | Byrdine turns Byrd Swoop into Temporal Byrd for the Chronoskimmer. Delayed block from a card uses up Pael's Legion. Instant Gratification no longer grants Delayed block that was already queued. Echoing Strike's first Delayed hit is an attack. Reverberations' icon shows thirds (1/3, 3/3). Deja Vu replaces Protect, which is now multiplayer only; Quantum Entanglement is removed. Slow Down!'s portrait is built at runtime from the Slow icon and the shared temporary background. Temporal Flex's sprite and buff icon are read from the game's compressed atlas correctly. |
| Playtest 26 clarifications | Follow-up glows when your last card played this combat was an Attack, even one played last turn. Card list 26: Déjà vu gives 7 (10) Block; Stolen Future is renamed Pull from Tomorrow; Remember returns 2 (3) cards; Delayed Gratification starts at 0 cards drawn; Now or Never triples your next three attacks; Protect is a multiplayer Uncommon that targets a player; Reverse Time heals 6 (9); The Other You is Rare and gains Retain when upgraded; Echoing Strike has the new wording. Slow Down! uses the supplied temporary background art. |
| Playtest 26-1 | A new run no longer starts with God Byrd in the deck: the Byrdine fix from playtest 26 had made every typed card creation (`CreateCard<T>()`) return God Byrd, and now only Byrdine's own code keeps God Byrd. Temporal Byrd plays God Byrd's attack effect, mirrored horizontally, when its Delayed damage resolves. |
| Ancient dialogue | Every Ancient, including the Architect, has Chronoskimmer dialogue. The Architect needs it to finish the run. |

## Verification and references

The Release package was built against the shipped beta DLL with zero warnings or errors. Checks cover the card and relic data, Harmony signatures, damage forecasts, Time Loop arithmetic, and the packaged PCK. The latest brief is in [playtest 4.1 feedback](design/playtest-4.1-feedback.txt).

Enemy intent previews cover known deterministic moves. Artifact and interactions that depend on future actions or target changes can require a live check. Docker reached Steam initialization without reaching the main menu. Native screen layout, combat behavior, multiplayer targeting, and the intermittent card reward overlap still need a live beta session.

The project scaffold and unchanged placeholder art come from [Alchyr's character template](https://github.com/Alchyr/ModTemplate-StS2/tree/48151e01a97be713286f27c7f00511d4dc1cacec/content/CharacterModTemplate). Keep the art paths centralized when replacing placeholders. The source uses [BaseLib](https://github.com/Alchyr/BaseLib-StS2/tree/ded1337ad1f43acbc37331a438cfff9f6408a0a8), the [mod setup guide](https://github.com/Alchyr/ModTemplate-StS2/wiki/Setup), and the [commands cookbook](https://github.com/Alchyr/ModTemplate-StS2/wiki/Common-Commands-Cookbook) as references. The design inputs are preserved under [design](design/), with the [card coverage index](design/card-coverage.md) and [third playtest feedback](design/third-playtest-feedback.txt).
