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
| `blunt_attack.mp3` (`TmpSfx.bluntAttack`) | Dazzling Blow, Follow-up, The Long Game, Premeditated Murder, Inspiration, ...NOW!, Prophecy Fulfilled (playtest 32; they played `heavy_attack.mp3` from playtest 28 to 31) |
| `slash_attack.mp3` (`TmpSfx.slashAttack`) | Cut Through Fate (playtest 29) |
| `Chronoskimmer/sounds/book-clap.ogg` | Chapter's End's hit (playtest 29) |
| `Chronoskimmer/sounds/metal-bonk.ogg` | Temporal Weapon's hit (playtest 29) |
| `Chronoskimmer/sounds/coin-flick.ogg` | Just Lucky's hit (playtest 29), 10% quieter from playtest 30 (90% of its volume, on top of the Even sound volume gain) |
| `Chronoskimmer/sounds/anvil-drop.ogg`, `jixaw-metal-pipe-falling-sound.ogg` | Perfect Timing's hit, the pipe one time in a hundred (playtest 28-1; files replaced in playtest 29) |
| `Chronoskimmer/sounds/book-page-turn.ogg` | Omniscience, when played (playtest 29; replaced by the playtest 31 file, -24.3 LUFS, played with +6.3 dB) |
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

Playtest 29-1: an instant attack whose sound has an impact time (Chapter's End, Temporal Weapon, Just Lucky, Toll of Time, Perfect Timing) starts its sound first. The attack itself (the attacker animation, then the damage) is held back by the impact time (divided by the pitch, so Toll of Time's bell stays in step) minus the animation's damage delay, so the damage lands on the sound's impact instead of starting the sound. This is done by a prefix on `AttackCommand.Execute` that runs the command again after the wait (`AttackSounds.RunTimed`).

## Attacker sound (playtest 29-1)

BaseLib's `PlaceholderCharacterModel` gives the Chronoskimmer the Ironclad's attack sound (`event:/sfx/characters/ironclad/ironclad_attack`), which the game played with every attack animation, over the mod's hit sounds. `ChronoskimmerCharacter.CustomAttackSfx` is now `chronoskimmer:silent`, which the patches on `NAudioManager.PlayOneShot`, `NDebugAudioManager.Play` and `SfxCmd.Play` drop.

## Loudness (playtest 29-1)

The supplied files ranged from -35 LUFS (`old-clock-ticking.ogg`) to -9 LUFS (`bell-toll.ogg`). The files are left unchanged; instead each plays with a fixed gain (`ModSounds.LoudnessGainDb`) that brings it to -18 LUFS, measured with ffmpeg's EBU R128 filter and capped so the loudest sample stays 0.5 dB under full scale (so `old-clock-ticking`, `scry` and `thud-default` stay a little under the target). The per-use volumes (ticking getting louder near the top of the deck, Reverberations' share) still apply on top. The **Even sound volume** setting turns this off. To normalise the files themselves instead, re-measure with `ffmpeg -i <file> -af ebur128 -f null -` and set every gain in the table to 0.

## Delayed damage (playtest 28, 29)

Delayed damage plays its hit sound backwards. Only Godot audio files can be reversed (they are decoded and reversed in memory), so this covers the Chronoskimmer's supplied hit sounds, the game's `TmpSfx` files and Toll of Time's bell. FMOD events, such as God Byrd's attack that Temporal Byrd plays, still play forwards.

Playtest 29: the reversed sound is timed so that the enemy takes the damage when it reaches the impact time, and the rest of the reversed sound plays on after the hit. A sound without an impact time ends as the hit lands, as in playtest 28.

Playtest 30: when Delayed damage speeds up (a long sequence of Delayed hits, up to 5x), its sounds speed up by the same factor: the reversed hit sounds, a supplied hit sound played forwards, and the firework launch, blast and twinkle sounds. A sound plays faster by playing at a higher pitch (Godot's `PitchScale`), so it also sounds higher. The reversed sound still reaches its impact time as the hit lands. FMOD events and the game's own sounds played forwards keep their speed.

## Playtest 31

- **Doubled hit sound.** The report: the doubled sound is heard only when a Chronoskimmer attack's target survives, and never with attacks from other pools (event attacks). A kill plays the enemy's death sound (`SfxCmd.PlayDeath`) instead of its take-damage sound (`SfxCmd.PlayDamage`). The playtest 30-1 logs showed the game's FMOD `enemy_impact_*` event (armor or slime) playing with every thud. So the enemy's impact sound is taken to be the second sound. The game's source couldn't be attached to this run, so this isn't confirmed. Changes: on hits from Chronoskimmer attacks and Delayed damage, the enemy's impact events (`enemy_impact` FMOD one-shots) and `SfxCmd.PlayDamage` are dropped, so only the mod's hit sound plays. The new **Enemy hurt sounds** setting (Sounds, off by default) brings them back, and then each enemy's take-damage sound plays at most once per hit. A supplied sound that two routes ask for within 0.5 s, outside an attack's own flow, plays once. **Log sounds** now also writes every take-damage sound and every skipped impact.
- **Delayed damage timing.** A reversed hit sound used to be timed only by the orb's flight. When several Delayed damage sources resolve one after another (Reverberations echoing Just Lucky from three sources), an orb could land, and its sound reach its impact, before the damage was dealt. Each hit's sound now waits for the damage to ask for that hit (`ReversedHitSounds.Gate`, released by `DelayedOrbFx.WaitForImpacts`), then reaches its impact at the orb's landing, or at once if the orb has already landed. Multiplayer hits, which follow a fixed schedule, are unchanged.
- **Area Delayed damage** plays only its firework sounds: no reversed hit sound, no forward hit sound, no Reverberations echo sound.
- **On a Timer** ticks at `1 / (POS / ED)`: POS is the position of the first On a Timer from the top of the Draw Pile, ED the number of cards drawn at the start of the turn (the game's `Hook.ModifyHandDraw`, which counts On a Timer, Pael's Blood, Machine Learning, Mind Rot and so on). Values above 1, infinity and NaN play at full volume.
- **Accelerate** speeds up the accelerated player's sounds by 1.5x: the mod's sounds and the game's Godot audio files by pitch scale; the game's FMOD one-shots by starting an FMOD event instance with a 1.5x pitch through the FMOD add-on (`FmodServer`), when the add-on offers `create_event_instance`; the music by setting the pitch of the FMOD music events held by the game's audio nodes. These FMOD calls couldn't be checked against the game's source; when they aren't available, the sound plays at its usual speed. Delayed damage keeps its own playback speed.

## Playtest 32

- **Heavy attacks** (Dazzling Blow, Follow-up, The Long Game, Premeditated Murder, Inspiration, ...NOW!, Prophecy Fulfilled) play the game's `blunt_attack.mp3` (`TmpSfx.bluntAttack`) instead of `heavy_attack.mp3`. The supplied `blunt-attack.mp3` copy is still the fallback.
- The doubled hit sound is reported fixed by the playtest 31 changes.

## Playtest 32-1

- **Delayed multi-hit attacks** play their reversed sound on every hit. Each hit's sound was only let through by the attack command's "before damage" callback, which a multi-hit attack command may run once for all of its hits. Each hit the Delayed damage deals now also lets the next hit's sound through (`DelayedDamagePower.AfterDamageReceived` → `ReversedHitSounds.HitDealt`). The hits of one orb are also no longer merged as the same hit when they land within 40 ms of each other; they play at least 60 ms apart. Only hits scheduled by another orb of the same card still count as the same hit.
- **Shape Reality:** the snap plays at 150% volume. The old clock no longer loops at its own pace (about one tick a second): single ticks cut from `old-clock-ticking.ogg` (from 0.74 s and 1.72 s, a tick and a tock, found with ffmpeg's `silencedetect`) play once every 3 seconds, still with reverb. The snap counts as the first tick, so the first clock tick comes 3 seconds after it.
