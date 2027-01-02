# vis-ledger-at-once — the night's ledger opens the moment the Evening ends
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-ledger-at-once
- pr: (see open PRs)
- owned dirs: godot/scripts/MainUi.cs (Evening reveal only: OnPhaseCompleted's Evening branch, RevealPendingLedger, removed delay), godot/tests/LedgerBeforeNextDayTests.cs, tests that waited out the old delay
- must not edit: CLAUDE.md deny-list + other claims' dirs (MainUi header/objective card belong to the Wave 2 worker)
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~LedgerBeforeNextDayTests|FullyQualifiedName~MainUiTests"
- gates: none

## Escalations
none

## Log
- 2027-01-02: red then green; ledger/day/tutorial/playtest suites 227/227.
