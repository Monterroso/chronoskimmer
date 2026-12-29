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
| `Chronoskimmer/sounds/bell-toll.ogg` | Toll of Time's hit, its pitch shifted randomly by up to 5% either way |
| `Chronoskimmer/sounds/bell-tense.ogg` | Now or Never, when played |
| `Chronoskimmer/sounds/rough-clock-ticking.ogg` | On a Timer, while it's in the Draw Pile |
| `Chronoskimmer/sounds/old-clock-ticking.ogg` | Shape Reality, while its selection is open (with reverb) |
| `Chronoskimmer/sounds/firework-*.ogg` | Area Delayed damage fireworks |
