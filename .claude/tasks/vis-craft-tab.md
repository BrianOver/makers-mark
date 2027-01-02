# vis-craft-tab — recipe names in titles, hidden locked options, Craft list sorted by what you can make
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-craft-tab
- pr: (see open PRs)
- owned dirs: godot/scripts/minigames/{Forge,Tanning,EngineeringBench,AlchemyBrewPuzzle}.cs (title line), godot/scripts/panels/ForgePanel.cs (recipe sort, advanced-verb visibility), sim/GameSim/Advisor/ObjectiveAdvisor.cs (one string), godot/tests/CraftTabTests.cs, godot/tests/ForgeCraftTests.cs (two pins), sim/GameSim.Tests/Advisor/ObjectiveAdvisorTests.cs (one test)
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~CraftTabTests|FullyQualifiedName~ForgeCraftTests"; dotnet test sim/GameSim.Tests --filter "FullyQualifiedName~ObjectiveAdvisorTests"
- gates: none

## Escalations
none

## Log
- 2027-01-02: red then green; sim fast lane 2524/2524.
