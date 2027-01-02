# fix-toast-clears-objective — a live toast is no longer hidden behind the objective card
- lane: engine
- agent: gameslop session 2027-01-01
- status: pr-open
- branch: fix/toast-and-labels-clear
- pr: (see open PRs)
- owned dirs: godot/scripts/MainUi.cs (UpdateObjectiveDock, toast row), godot/tests/ToastClearsObjectiveCardTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. Found by real-mouse play: the Mine Gate winch toast read "...angs taut" behind the card.
