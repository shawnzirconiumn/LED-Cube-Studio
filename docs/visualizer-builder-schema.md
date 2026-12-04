# Visualizer Builder schema

The current JSON schema version is **2**.

Version 2 adds `reactionStrength` to each control source and adds the `rainbow`
color mode with `cycleOffset` and `cycleSpeed`. Reaction Strength is stored as
a gain from `0` to `3`, corresponding to 0–300% in the builder. Constant and
Automatic Pulse are independent of this setting.

Files saved with schema version 1 are migrated in memory when opened. Existing
fixed and gradient colors, layer settings, and identifiers are preserved. The
new fields receive neutral defaults (`reactionStrength: 1`, zero color cycle
offset, and zero color cycle speed). The migrated definition is written as
version 2 the next time it is saved. Files from newer unsupported schema
versions remain rejected rather than being rewritten.

## Audio reaction calibration

Music Loudness uses stereo RMS over the 2,048-sample FFT window. Frequency
Band uses the selected band's absolute amplitude from the existing FFT, with
the same fixed calibration across both layouts. Its envelope has a 25 ms
attack half-life and a 75–250 ms release half-life controlled by Studio Decay.
Neither source tracks local peaks or uses automatic gain.

For positive strengths, both sources use `input * gain / (reference + input * gain)`.
The gain is Reaction Strength times Studio Sensitivity, with both at unity at
100%. The reference is 0.05 full-scale RMS for Music Loudness and 0.10
peak-equivalent amplitude for Frequency Band. Beat keeps its existing gain
curve and burst decisions. Spectrum Columns keeps the legacy spectrum for its
underlying column heights during normal rendering.

At 0%, reactive brightness goes to zero. Geometry-driven Wave, Helix, and
Sphere keep their configured animation and blend into the calibrated audio
response from 0% to 100% strength. With Music Loudness, Frequency Band, or
Beat, Rain draws no drops at 0% or when the selected signal has decayed to
zero. Continuous audio-driven Particles likewise stay dark at 0% or in
silence. Constant and Automatic Pulse still run independently of audio. Pulse adds no audio-driven pulse,
Spectrum Columns stays at its zero-height base slice, and Beat-triggered
Particles emit no bursts. Studio Sensitivity at 0% still mutes output globally.

Saved strength values stay the same. Layers using Music Loudness or Frequency
Band can respond differently under the new calibration, so an existing design
may need a strength adjustment. The zero-strength correction also affects
audio-reactive layers saved below 25%.

### Frequency band layouts

The default eight-band layout keeps the existing bins and boundaries at
50, 100, 200, 400, 800, 1,600, 3,200, 6,400, and 12,800 Hz. The three-band
layout groups those FFT ranges into Bass (50–200 Hz), Midrange (200–3,200 Hz),
and Treble (3,200–12,800 Hz). It sums each group's unsmoothed power before
taking its amplitude and smoothing. Group amplitude can be higher when several
frequencies contribute. Both layouts use the same soft knee and 0.10 reference.

Each layer retains `source.band` for eight bands and `source.threeBand` for
three bands. `source.bandLayout` selects the active layout. A missing layout
means `eightBands`, and an omitted three-band selection means Bass (index 0).
These optional fields are compatible with schema v2. Older readers use the
stored eight-band selection.

## Additional effect definitions

Schema v2 now also accepts `wave`, `helix`, `particles`, `sphere`, and `scanner`
as layer `effect` values. These effects require a build with their runtimes.
Definitions using the original five effects retain their existing format and
behavior. Each new effect can omit its settings object to use the defaults
below. Set `source.kind` to `constant` to preview the default geometry in
silence. For example, a single Wave layer can be defined as follows.

```json
{
  "schemaVersion": 2,
  "name": "Traveling Wave",
  "layers": [{
    "effect": "wave",
    "source": { "kind": "constant" },
    "spatial": { "axis": "z", "direction": 1 },
    "timing": { "speed": 0.5 },
    "wave": { "wavelength": 1, "amplitude": 0.35 }
  }]
}
```

| Effect | Optional settings object and defaults | Shared controls |
| --- | --- | --- |
| Wave | `wave.wavelength` defaults to 1 along-axis span (0.05–2). `wave.amplitude` defaults to 0.35 transverse spans (0–0.5). | `axis` is the travel axis. `direction` reverses travel. `speed` is measured in axis spans per second and `phase` offsets the sine cycle. Displacement is along the next axis in X–Y–Z order and the sheet spans the third. |
| Helix | `helix.radius` defaults to 0.35 of the smaller cross-section span (0–0.5). `helix.turns` defaults to 1.25 along the axis (0–8). | `axis` is the centerline. `speed` is measured in rotations per second, `direction` sets the rotation sign, and `phase` sets the initial angle in turns. Zero turns gives a straight line. |
| Particles | `particles.spread` defaults to 0.4 (0–1). It sets the cone half-angle from 0° for axial travel to 180° for all directions. `particles.trailSeconds` defaults to 0.2 s (0–5 s). | `axis` and `direction` orient the velocities. `density` sets the fraction of a 128-particle pool. `speed` sets the base velocity in normalized spans per second. `lifetime` sets the maximum age in seconds. `decay` sets the fraction of brightness lost over a lifetime. `phase` shifts the continuous birth schedules. |
| Sphere | `sphere.radius` defaults to 0.33 and `sphere.expansion` to 0.08 (both 0–0.5 of the shortest span). | `thickness` sets the radial band width as a fraction of the shortest span. `speed` is measured in expansion cycles per second. At zero phase, positive `direction` expands first and negative contracts first. `phase` offsets this cycle, and `axis` orients the colors. |
| Scanner | `scanner.trailSeconds` defaults to 0.25 s (0–5 s). | `axis` sets the travel axis. `speed` is measured in axis spans per second, `direction` selects the starting wall at zero `phase`, and `phase` offsets the round trip. The scan reverses at each wall. `thickness` sets head width as a fraction of the axis span. |

Particle and Scanner trails fade linearly from head to tail. Zero trail time
gives a head only, and a stationary head leaves no trail. Sphere supports zero
thickness by lighting voxels whose cells intersect the surface. Scanner uses
at least one slice at zero width. For these effects, `timing.phase` is expressed
in cycles from -1 to 1.

For Wave, Helix, and Sphere, `color.audioDrivenIntensity` determines whether
the selected source drives brightness (`true`, the default) or geometry
(`false`). Geometry response scales wave amplitude or the current radius.
For Scanner this setting enables brightness response, and turning it off
gives a steady-brightness sweep. Particles always use the source to scale
population. With Beat, a new analyzed hit launches a burst from the center.
A rising beat envelope of at least 0.2 can also launch a burst when rendering
skips the hit frame. Old particles expire by lifetime or give up their slots
to newer ones when the pool fills. Each hit generates new velocities and
staggers births around the onset. Other sources control the number of
continuous particles that wrap through the scene. Each particle gets a new
position, velocity, and lifetime when it respawns. Births and paths come from
deterministic seeds, so continuous motion can be rendered at any elapsed time.

All effects use the shared Solid, Gradient, and Rainbow color mappings. Wave,
Helix, Sphere, and Scanner use position along the selected axis for color.
Particles use age as a fraction of lifetime.
