# vis-sfx-samples — twelve cues play samples instead of synthesized tones
- lane: visuals
- agent: gameslop session 2027-01-01
- status: in-progress
- branch: feat/sfx-samples
- pr: (not open yet)
- owned dirs: godot/assets/audio/sfx/, godot/scripts/audio/SfxLibrary.cs, godot/tests/SfxSampleTests.cs, tools/audio/fit-sfx.py
- must not edit: CLAUDE.md deny-list + other claims' dirs (godot/assets/audio/*.ogg belongs to vis-music-beds)
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. Owner: "the music/sounds sucked so replace". Music is vis-music-beds; this is the sounds.
