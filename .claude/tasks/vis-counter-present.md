# vis-counter-present — the counter within reach on day 1
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-counter-present
- pr: (see open PRs)
- owned dirs: godot/scripts/panels/CounterPanel.cs (closed-state header, customer card Present row), godot/scripts/ui/TutorialFlow.cs (PullCounterForwardIfCustomersWait, its persistence), godot/tests/CounterReachTests.cs, godot/tests/TutorialFlowTests.cs (counter tests, one pin), godot/tests/TutorialAllProfessionsTests.cs (one pin)
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~CounterReachTests|FullyQualifiedName~TutorialFlowTests"
- gates: none

## Escalations
none

## Log
- 2027-01-01: red then green; full engine suite local 2252/2252.
