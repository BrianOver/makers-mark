# fix-forge-bellows-click-and-keys — the Bellows button works on a click, and keys survive a click outside the minigame
- lane: engine
- agent: gameslop session 2027-01-01
- status: pr-open
- branch: fix/forge-bellows-click-and-keys
- pr: (see open PRs)
- owned dirs: godot/scripts/minigames/{Forge,Quench}Minigame.cs, godot/scripts/minigames/TanningFrame.cs, godot/scripts/ui/UiKit.cs (ReclaimKeyboardOnKey), godot/scripts/tools/AgentPlaytest.cs (key outcome), godot/tests/ForgeBellowsClickAndKeyFocusTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. Found by real-mouse play: a click on Bellows did nothing; Shift/Space dead after clicking the mentor button.
