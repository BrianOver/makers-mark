# Composed music beds — provenance

Where every music bed in this game came from, and how it was mastered.

The narrator lines have carried an attribution file for a while. The music never did, and
§11.14.6 (U-T4-9) names that gap: *"the narrator has an attribution file, the music has
none."* This is that file. If a bed is regenerated or re-mastered, its row changes in the
same PR — a provenance file that lags the bytes is worse than none, because it makes a
false claim look documented.

## The beds

| id | phase (`DayPhase`) | **shown to the player as** | length | origin | mastered |
|---|---|---|---|---|---|
| `day-first-light` | Morning | **Dawn** | 52.0 s | **Generated 2027-01-01**, hosted music model | 8 s fold, +3.8 dB, limiter |
| `town-dusk` | Evening | **Night** | 50.0 s | **Generated 2027-01-01**, hosted music model | 10 s fold, +3.8 dB, limiter |
| `night-still` | Camp | **Vigil** | 55.0 s | **Generated 2027-01-01**, hosted music model | 4 s fold, +16.4 dB, limiter |
| `quest-wait` | Expedition / ExpeditionDeep | **Quest / Deep Vigil** | 52.0 s | **Generated 2027-01-01**, hosted music model | 4 s fold, +4.6 dB, limiter |

**Read the third column before acting on a bug report about "the night music".** The phase the game
calls **Night** is `DayPhase.Evening`, whose bed is `town-dusk` — and the file *named* `night-still`
is the **Vigil** (Camp) bed, which the player never hears called "night". The display names live in
`godot/scripts/ui/PhaseVocab.cs` and nothing else on disk records the mapping, so a file-name-literal
reading sends you to the wrong track.

All four are instrumental and carry no third-party sample content.

## Why all four were replaced on 2027-01-01

The owner's verdict on the previous beds was that the music was bad: register #151 (Dawn grainy) and
#152 (Night grainy static) had each survived a re-container and a regeneration. The previous set came
from a local ACE-Step stack that needed +23 to +25 dB of gain to reach the band, which lifts the
model's own noise floor with the music. The workstation GPU that stack ran on is also gone.

The replacements come from a hosted music model (`elevenlabs_music_v2_5`, 60 s each, instrumental).
They arrive 13 to 20 dB louder at the source, so three of the four need under 5 dB of gain. The
service returns no seed, so none is recorded. The prompts asked for:

| id | brief |
|---|---|
| `day-first-light` | warm, hopeful dawn; 60 bpm, major; lute or nylon guitar, wooden flute, harp, low strings |
| `town-dusk` | reflective, bittersweet night; 64 bpm, minor; solo cello, felt piano, low string pad |
| `night-still` | still, watchful vigil; very slow, minor; string drone, distant horn, sparse harp or dulcimer |
| `quest-wait` | steady, uneasy expedition; 80 bpm, minor; plucked low strings, frame drum, muted horns, dulcimer motif |

Each also asked for a clean recording with no hiss or distortion, no vocals, and an even level from
start to finish, which is what lets the loop fold cleanly.

## Mastering recipe

`tools/audio/master-bed.py <in> <out.ogg> -12.5` does all of it:

1. **Equal-power head-to-tail fold.** The generated overhang past the target length is the
   material that naturally follows the last sample, so it is folded back onto the head:
   `out[i] = x[i]·√t + x[total+i]·√(1−t)` over the fold, `t = i/fold`. Equal-power (√), never
   linear — a linear crossfade dips about 3 dB through the middle of the fold, which writes a
   level lurch into the very seam `AudioContentGateTests.Gate.LoopSeamLevelLurch` measures.
2. **The length and fold are chosen by measurement.** The script tries every pair of length
   (48 to 55 s) and fold (4 to 10 s) and keeps the one with the smallest head-versus-tail level
   difference across the wrap. The four kept pairs measured 0.67, 0.29, 0.09 and 0.26 dB, against a
   6 dB gate ceiling.
3. **Gain to −12.5 dBFS RMS, then a limiter** — `alimiter=limit=0.80:level=disabled`. The
   `level=disabled` matters: ffmpeg's alimiter applies auto make-up gain by default.
4. **Encode** libvorbis `-q:a 5`, 48 kHz stereo.

**Master to a margin, never to the ceiling.** The lossy encode's own overshoot is not predictable
from the input level, so the limiter sits at 0.80 (−1.9 dBFS) and the encoded files peak between
−1.5 and −1.6 dBFS.

## Verification

The gate is the engine's own measurement, not a separate tool's — the beds are decoded through the
same `AudioStreamPlayback.MixAudio` path the game plays through. `AudioContentGateTests` and
`MixBudgetCensusTests` pass with all four beds in the `MusicBed` band (−32 ±1.5 dBFS effective) and
**`TrimDb: 0` on every track**. `MixBudget.PendingExemptions` lost its last two bed rows
(`night-still`, `quest-wait`), so no bed carries an exemption.

A gate can only say a bed is level, continuous and not noise. Whether it is good music is the
owner's ear, at the next playtest.
