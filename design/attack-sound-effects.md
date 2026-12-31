# Attack sound effects in the game (playtest 27)

Requested in playtest 27: the attack sound effects the game ships, each with one or two cards (or users) that play it.

## Source and limits

- This list comes from the string constants in the game assembly (`sts2.dll`, v0.115.0 reference build): the `TmpSfx` and `FmodSfx` sound tables and the `_…Sfx` fields of cards, characters and powers.
- **What's missing:** most cards pass their hit sound as a literal inside `OnPlay`, for example `WithHitFx(vfx, sfx, tmpSfx)`. Method bodies aren't in the reference assembly, and the game source repository couldn't be attached to this run. So cards that name a sound only inside their code (most Strikes and basic attacks) aren't matched to a sound here.
- With the source attached, every `WithHitFx` and `WithAttackerFx` call can be listed. The "Used by" column would then be complete.

## FMOD events (`event:/…`), played with `SfxCmd.Play`

| Sound effect | Used by |
|---|---|
| `event:/sfx/characters/ironclad/ironclad_whirlwind` | Whirlwind |
| `event:/sfx/characters/ironclad/ironclad_hellraiser` | Hellraiser (its VFX node) |
| `event:/sfx/characters/ironclad/ironclad_bloodwall` | Blood Wall |
| `event:/sfx/characters/silent/silent_dagger_spray` | Dagger Spray |
| `event:/sfx/characters/silent/silent_fan_of_knives` | Fan of Knives (its VFX node) |
| `event:/sfx/characters/defect/defect_hyperbeam` | Hyperbeam (its VFX node) |
| `event:/sfx/characters/regent/regent_sovereign_blade` | Sovereign Blade |
| `event:/sfx/characters/regent/regent_guiding_star` | Guiding Star |
| `event:/sfx/characters/regent/regent_forge` | Forge (`ForgeCmd`), e.g. Beat Into Shape |
| `event:/sfx/characters/necrobinder/necrobinder_doom_kill` | Doom kills (`FmodSfx.doomKill`) |
| `event:/sfx/characters/osty/osty_attack` | Osty's attacks (Necrobinder) |
| `event:/sfx/characters/fool/fool_shot` | The Fool's bow attacks |
| `event:/sfx/characters/attack_fire` | Fire attacks (`FmodSfx.fire`) |
| `event:/sfx/byrdpip/byrdpip_attack` | Byrd Swoop |
| `event:/sfx/byrdpip/byrd_2_attack` | God Byrd, and Temporal Byrd in this mod |
| `event:/sfx/block_hit` | Any hit absorbed by Block (`FmodSfx.blockHit`) |
| `event:/sfx/block_break` | A hit that breaks Block (`FmodSfx.blockBreak`) |

## Temporary sounds (`TmpSfx`, Godot audio files), the `tmpSfx` argument of `WithHitFx`

| Sound effect | Used by |
|---|---|
| `slash_attack.mp3` (`TmpSfx.slashAttack`) | Slashing card attacks |
| `blunt_attack.mp3` (`TmpSfx.bluntAttack`) | Blunt card attacks |
| `heavy_attack.mp3` (`TmpSfx.heavyAttack`) | Heavy attacks (the Ironclad's `heavyAttack` animation) |
| `dagger_throw.mp3` (`TmpSfx.daggerThrow`) | Thrown daggers and Shivs (Silent) |
| `lightning_orb_evoke.mp3` (`TmpSfx.lightningStrike`) | Lightning orb evokes (Defect) |

## Enemy hit sounds

- When a monster takes damage, `SfxCmd.PlayDamage(monster, amount)` plays a sound picked by the monster's `TakeDamageSfxType` (`DamageSfxType`), e.g. armor, flesh or slime.
- Enemy attacks use their own events under `event:/sfx/enemy/enemy_attacks/…`, e.g. `axebot_attack_spin` (Axebot) and `corpse_slugs_attack_light` (Corpse Slug).

## Chronoskimmer sounds

| Sound effect | Used by |
|---|---|
| `Chronoskimmer/sounds/bell-toll.ogg` | Toll of Time's hit. Playtest 29: its pitch follows the turn, +60% on turn 1 and 10% lower on each later turn (+0% on turn 7), down to -40% |
| `Chronoskimmer/sounds/bell-tense.ogg` | Now or Never, when played |
| `Chronoskimmer/sounds/clock-ticking-rough-1a.ogg`, `-1b.ogg` | On a Timer's odd ticks, once a second while it's in the Draw Pile (playtest 28) |
| `Chronoskimmer/sounds/clock-ticking-rough-2a.ogg`, `-2b.ogg` | On a Timer's even ticks |
| `Chronoskimmer/sounds/thud-default.wav` | Every Chronoskimmer attack without its own sound (playtest 29; it was the game's `blunt_attack` in playtest 28) |
| `heavy_attack.mp3` (`TmpSfx.heavyAttack`) | Dazzling Blow, Follow-up, The Long Game, Premeditated Murder, Inspiration, ...NOW!, Prophecy Fulfilled (playtest 28) |
| `slash_attack.mp3` (`TmpSfx.slashAttack`) | Cut Through Fate (playtest 29) |
| `Chronoskimmer/sounds/book-clap.ogg` | Chapter's End's hit (playtest 29) |
| `Chronoskimmer/sounds/metal-bonk.ogg` | Temporal Weapon's hit (playtest 29) |
| `Chronoskimmer/sounds/coin-flick.ogg` | Just Lucky's hit (playtest 29), at 90% of the other sounds' volume (playtest 30) |
| `Chronoskimmer/sounds/anvil-drop.ogg`, `jixaw-metal-pipe-falling-sound.ogg` | Perfect Timing's hit, the pipe one time in a hundred (playtest 28-1; files replaced in playtest 29) |
| `Chronoskimmer/sounds/book-page-turn.ogg` | Omniscience, when played (playtest 29) |
| `Chronoskimmer/sounds/snap.ogg` | Shape Reality, when played (playtest 29) |
| `Chronoskimmer/sounds/scry.ogg` | Scry and Contemplate, as the selection opens (playtest 29) |
| `Chronoskimmer/sounds/blunt-attack.mp3`, `heavy-attack.mp3`, `slash-attack.mp3` | Supplied copies, used only if the game's `TmpSfx` files can't be loaded |
| `Chronoskimmer/sounds/old-clock-ticking.ogg` | Shape Reality, while its selection is open (with reverb) |
| `Chronoskimmer/sounds/firework-*.ogg` | Area Delayed damage fireworks |

A supplied hit sound is passed to the attack as its `TmpHitSfx` under the name `chronoskimmer:<file>`, and a patch on `NDebugAudioManager.Play` plays it through the mod instead, so it plays on every hit like the game's own hit sounds.

Playtest 30: the default hit could be heard twice, at different moments, on one hit. A supplied sound can reach the mod through two routes, `NDebugAudioManager.Play` and `NAudioManager.PlayOneShot`, and each one played it. An attack now plays each supplied sound at most once per hit (its hit count), whichever route asks first. Reverberations' echo is exempt. The game's source couldn't be attached to this run, so which route the game uses for `TmpHitSfx` couldn't be confirmed. The **Log sounds** setting (Logging section) writes every sound an attack plays to godot.log, with the card, the time, the route, and whether it was skipped.

## Impact times (playtest 29)

The attack sounds carry an `Impact Time` Vorbis comment: the moment the hit lands, in seconds from the start of the file. Godot 4.5 keeps an Ogg file's comments when it imports it (`AudioStreamOggVorbis.Tags`, key `impact time`), so the mod reads the time from the sound itself; a headless Godot 4.5.1 check of the imported files read every value below. The same values are built into the mod in case a tag can't be read. godot.log says, once per sound, which source was used.

| Sound | Impact time |
|---|---|
| `bell-toll.ogg` | 0.32 s |
| `anvil-drop.ogg` | 0.52 s |
| `jixaw-metal-pipe-falling-sound.ogg` | 0.52 s |
| `book-clap.ogg` | 0.13 s |
| `metal-bonk.ogg` | 0.24 s |
| `coin-flick.ogg` | 0.87 s |

A WAV file (`thud-default.wav`) has no Vorbis comments. A sound without an impact time is treated as hitting at its start.

## Delayed damage (playtest 28, 29)

Delayed damage plays its hit sound backwards. Only Godot audio files can be reversed (they are decoded and reversed in memory), so this covers the Chronoskimmer's supplied hit sounds, the game's `TmpSfx` files and Toll of Time's bell. FMOD events, such as God Byrd's attack that Temporal Byrd plays, still play forwards.

Playtest 29: the reversed sound is timed so that the enemy takes the damage when it reaches the impact time, and the rest of the reversed sound plays on after the hit. A sound without an impact time ends as the hit lands, as in playtest 28.

Playtest 30: when Delayed damage speeds up (a long sequence of Delayed hits, up to 5x), its sounds speed up by the same factor: the reversed hit sounds, a supplied hit sound played forwards, and the firework launch, blast and twinkle sounds. A sound plays faster by playing at a higher pitch (Godot's `PitchScale`), so it also sounds higher. The reversed sound still reaches its impact time as the hit lands. FMOD events and the game's own sounds played forwards keep their speed.
