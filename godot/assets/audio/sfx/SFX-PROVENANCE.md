# Sampled sound effects — provenance

Thirteen cues play a committed sample instead of their synthesized recipe. `SfxLibrary.Get` loads
`<Cue>.wav` from this folder when it exists and synthesizes otherwise, so every cue not listed here
is still made in code (`Synth.cs`).

| file | what was asked for | length | attack ramp |
|---|---|---|---|
| `HammerOnBeat.wav` | one clean ringing hammer strike on hot iron | 0.45 s | 12 ms |
| `HammerOffBeat.wav` | a flat, dead, muted hammer thunk | 0.30 s | 12 ms |
| `Quench.wav` | hot steel into water: hiss settling to bubbling | 1.20 s | 12 ms |
| `Coin.wav` | a few coins on a wooden counter | 0.60 s | none |
| `Shelve.wav` | a tool set down on a wooden shelf | 0.35 s | none |
| `CraftDone.wav` | a blade drawn on a whetstone, then one bright chime | 1.20 s | none |
| `Bell.wav` | one warm, mellow bronze town bell | 2.20 s | none |
| `BountyPost.wav` | parchment pinned to a wooden board | 0.50 s | none |
| `PartyDepart.wav` | armoured boots setting off on gravel | 1.40 s | none |
| `Rejected.wav` | two quick dull knocks on wood | 0.40 s | none |
| `PanelOpen.wav` | a wooden drawer sliding open | 0.35 s | none |
| `PanelClose.wav` | a wooden drawer pushed shut | 0.35 s | none |
| `Bellows.wav` | one stroke of a leather forge bellows, a soft low breathy whoosh | 0.44 s | 40 ms fade-in |

**Origin.** Generated 2027-01-01 on a hosted sound-effect model (`mirelo_text_to_sfx_2`), one
take each. No third-party sample content. The service returns no seed, so none is recorded.

**Why.** The owner's verdict on the synthesized set was that the sounds were bad, and retuning
sine partials does not make them sound like a hammer on iron.

**Fitting.** `tools/audio/fit-sfx.py <in> <out> <length> [attack_ms]` cuts the lead-in, trims,
applies the attack ramp, fades the tail and writes 16-bit mono PCM at 22050 Hz.

**The three forge cues carry a 12 ms attack on purpose.** An earlier playtest found the forge
"sounded like a fault" and a softer attack fixed it;
`AudioTests.HammerAndQuenchCues_RiseSlowerThanAnInstantAttackCue` pins that. The ramp is squared,
not linear: a hit that opens on one sharp click still peaks inside a linear ramp.

**The bellows is the one-shot pump stroke only.** The held loop (`SfxLibrary.GetLooping`) stays
synthesized: its seam and sustained-level tests assume an exactly periodic buffer. The file has the
same two-pole 320 Hz low-pass as the synthesized recipe baked in, so `TheBellows_ReadsAsBreath_NotHiss`
still reads breath, not hiss. It was cut from 0.20–0.64 s of its take with a 100 ms fade-out.

**Level is not in the file.** The loader levels every sample to its cue's mix-budget category
(`MixBudget.CategoryFor`), the same step every synthesized cue ends with, so a sample cannot ship
louder than its category.

**The `.import` sidecars must keep `compress/mode=0`.** Godot imports WAV as QOA by default; the
loader reads PCM only and falls back to the synth recipe on anything else.
`SfxSampleTests.EverySample_ImportsInTheFormatTheLoaderReads` fails if one is regenerated with
defaults.

Whether these are good sounds is the owner's ear at the next playtest. The tests only show they
load, are level and are the files being played.
