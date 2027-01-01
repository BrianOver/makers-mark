# vis-forge-probe — forge heat at any frame rate; the playtest probe judges reachability honestly
- lane: engine
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-forge-probe
- pr: (see open PRs)
- owned dirs: godot/scripts/minigames/ForgeMinigame.cs (heat rates and Advance), godot/scripts/minigames/QuenchMinigame.cs (one doc line), godot/scripts/tools/AgentPlaytest.cs (ApplyClick off-screen line, ApplyProbe), godot/tests/ForgeFrameRateTests.cs, godot/tests/ForgeSoftlockTests.cs (comment), godot/tests/AgentPlaytestProbeTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~ForgeFrameRateTests|FullyQualifiedName~ForgeTwoActTests|FullyQualifiedName~AgentPlaytestProbeTests"
- gates: none

## Escalations
none

## Log
- 2027-01-01: both fixes red then green.
