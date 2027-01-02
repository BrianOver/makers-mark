# vis-counter-answer — close a counter sale without scrolling; the counter lesson teaches the whole sale
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-counter-answer
- pr: (see open PRs)
- owned dirs: godot/scripts/panels/CounterPanel.cs (BuildOpenSession order), godot/scripts/ui/TutorialFlow.cs (OpenCounter copy, pulled-forward hand-back), godot/tests/CounterReachTests.cs, godot/tests/TutorialFlowTests.cs (counter tests)
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~CounterReachTests|FullyQualifiedName~TutorialFlowTests"
- gates: none

## Escalations
none

## Log
- 2027-01-02: red then green.
