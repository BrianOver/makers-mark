# vis-mentor-live — the first-forge lesson stops covering the objective card (live replay of #997)
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-mentor-objective-live
- pr: (see open PRs)
- owned dirs: godot/scripts/ui/MentorBanner.cs (PositionDock keepClearBelow branch, DockLeftEdge), godot/tests/ui/MentorBannerObjectiveClearanceTests.cs, godot/tests/ForgeEntryLessonClearsObjectiveTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~MentorBannerObjectiveClearanceTests|FullyQualifiedName~ForgeEntryLessonClearsObjectiveTests"
- gates: none

## Escalations
none

## Log
- 2027-01-01: end-to-end test reproduces the live probe output on old code; green with the fix.
