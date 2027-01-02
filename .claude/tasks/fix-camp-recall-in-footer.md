# fix-camp-recall-in-footer — the camp card's footer offers "Bring them home" beside "Send them deeper"
- lane: engine
- agent: gameslop session 2027-01-01
- status: pr-open
- branch: fix/camp-recall-in-footer
- pr: (see open PRs)
- owned dirs: godot/scripts/panels/CampPanel.cs (footer row), godot/tests/CampPanelTests.cs (one test)
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. Found by a multi-day click-through: Recall was scrolled out of view; only "Send them deeper" was visible.
