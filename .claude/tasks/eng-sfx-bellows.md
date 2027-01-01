# eng-sfx-bellows — the bellows pump stroke plays a sample
- lane: engine
- agent: sfx-bellows session 2027-01-01
- status: in-progress
- branch: feat/eng-sfx-bellows
- pr: (not open yet)
- owned dirs: godot/assets/audio/sfx/Bellows.wav*, godot/assets/audio/sfx/SFX-PROVENANCE.md, godot/scripts/audio/SfxLibrary.cs (LoadSample level only), godot/tests/SfxSampleTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; engine suite in CI
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed
