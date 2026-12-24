# Delayed Damage orb rendering

[`DelayedOrbFx`](../ChronoskimmerCode/UI/DelayedOrbFx.cs) reads the delayed damage and Future Me's Problem queues and keeps its own visual state. It never chooses a damage recipient. Multiplayer resolution proceeds independently of frame rate, configuration, and whether a client draws the orbs. In single-player, a damage hit can wait for its orb to land, with a timeout if the scene stops processing.

## Motion

- An attack owns one simulated center. Multi-hit attacks place one mote per hit around the center's transported frame. Dragging anywhere inside the cluster envelope moves the whole cluster.
- Drag velocity follows the displacement between actual mouse events. A release keeps that velocity for 180 ms without steering, and every mote keeps its position relative to the cluster during the coast. Attraction resumes smoothly from the closest orbit phase, and alignment with orbital velocity ramps in more slowly.
- A normal strike lifts before accelerating to its target. An area effect with multiple eligible targets has one shared lift. At the apex, where vertical speed reaches zero, the visual branches launch at their existing targets without a second jump. An area effect with a single target uses the normal strike.
- A delayed enemy attack on a player with Future Me’s Problem has a red outer body, a cyan core and reversed orbital direction. Repaying the debt reduces or removes its orb. Settling expired debt sends the orb toward the player without waiting on the visual.

## Rendering and settings

The front effect layer follows the hand's draw order. The rear layer sits behind combatants and above the background. Both use the same viewport coordinate space. A single shader blends the head and tapered trail, and trail samples keep their recorded positions. The renderer reuses its sorting and pruning collections between frames.

Orb jump acceleration defaults to 100% (9000). The area height setting places area orbs 30 units below the previous default at a zero offset. Setting jump acceleration to zero removes the lift. An area detonation launches 7–30 cosmetic sparks, using the attack or ability accent with teal. The sparks follow gravity and pop into white stars. Launch, blast, and twinkle sounds follow the game’s volume settings. The firework volume slider defaults to 50%, equivalent to the previous playtest’s default. **Log orb physics** writes the orb ID, phase, position, velocity, and acceleration to `godot.log` a few times per second and at important transitions. To check a fast throw against the orbit, compare the release velocity with the first recovery samples. During the coast, acceleration should stay at zero.

Playtest 17.1 gives the cluster an independent rotation phase. When steering returns after a throw, it blends the cluster rotation and axis back in. Area jumps brake at half the upward acceleration, and firework sparks are half the origin orb diameter. The Firework volume slider scales the firework sounds independently of the other orb settings.

In multiplayer, each client shows an impact burst when combat reaches the corresponding hit. Each player can choose their own orb settings, and the damage timing stays independent of local animation. Single-player strikes retain their timed flight.

Area orbs pulse quickly outward and contract more slowly, and the viewport limits their right edge. The orbit angle deviation defaults to 10%. Single-target replays bounce up from the impact point. Area replays return from the explosion without an upward bounce.

Consecutive area entries launch 150 milliseconds apart in single-player before the damage queue finishes resolving the run. Each pulse uses one native area hit across its still-living recipients, and single-target entries divide consecutive runs. In multiplayer, native hit timing remains independent of each client’s orb settings. Area heads, sparks, and readouts use orange.

Orb size resistance slows acceleration as diameter increases. The fifth delayed entry plays at 105% speed, increasing by five percentage points per entry to 500%. The speed applies to the current hit sequence only. Instant Gratification strikes directly. Its Time Loop repeats continue in the direction the previous orb was travelling when it hit, with a small randomized angle.

Playtest 20 sets the area orb height default to −60. With Time Loop, an area orb is re-summoned as soon as it explodes. The replay entry adopts that orb when the damage queue creates it. While a thrown orb recovers its orbit, steering aligns only its on-screen velocity, so a throw does not turn into depth motion. The enemy queue scrolls with the mouse wheel when it would leave the screen. The sum stays in place and an alpha mask fades rows under it. Rows more than a screen height outside the viewport are not drawn. The area queue shows the queued area damage with the multipliers captured when it was queued. Each enemy shows its own resolution-time calculation.

Playtest 21 lets enemies summoned or revived after an area attack join its pending hit. Instant Gratification, Time Loop and non-consuming triggers reuse the orb that hit, with 50% more rebound velocity. A Time Loop area orb shrinks into its replay instead of a new orb being made. Each Instant Gratification repeat raises the playback speed by five percentage points. The mouse wheel scrolls an enemy's queue anywhere inside its preview, and the preview shrinks to fit its rows. Player-targeted orbs swap the enemy colors: red outside, cyan core.

Playtest 21-1 removes the 180 ms coast after a throw. Orbit steering instead builds linearly from zero to its full value over one second. A thrown area orb ignores the right screen edge until it is back inside it. A reused single-target orb no longer stops at the impact point: it keeps moving on a damped spring around the target for up to 0.6 seconds. The next repeat adopts it and adds a kick that can include depth, so the orb keeps striking the target without a pause. When Block clears a Future Me's Problem debt, its red orb flies upwards and is removed once it leaves the screen. A partial payment leaves the orb in place, and a smaller orb sized by the Block paid flies out of it. In single-player, settled debt is dealt when its orbs land.
