# eng-playtest-real-clicks — the playtest clicks for real, and the minigame buttons it found off-screen
- lane: engine
- agent: gameslop session 2027-01-01
- status: pr-open
- branch: feat/playtest-real-clicks
- pr: (see open PRs)
- owned dirs: godot/scripts/tools/AgentPlaytest.cs, godot/scripts/minigames/*.cs (layout only), godot/tests/MinigameButtonsFitTheDrawerTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. Owner: automated playtests miss what is actually broken — interacting, objects, clicking.
