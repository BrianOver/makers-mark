# vis-prop-clipping — heroes stop gathering on top of the plaza props (register #145)
- lane: visuals
- agent: sfx-bellows session 2027-01-01
- status: in-progress
- branch: fix/vis-prop-clipping
- pr: (not open yet)
- owned dirs: godot/scripts/town2d/TownLayout2D.cs (GatheringSpotTiles only), godot/tests/TownPlacementTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs (MentorBanner.cs, MainUi.cs, tools/shoot.ps1)
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; engine: TownPlacementTests, TownLifeTests
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed
