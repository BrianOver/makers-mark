# vis-ledger-timing — the night's ledger before the next day; no idle lesson over an overlay
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-ledger-timing
- pr: (see open PRs)
- owned dirs: godot/scripts/MainUi.cs (RevealPendingLedger, the advance button's pending-ledger guard, CheckStuckPlayer), godot/tests/LedgerBeforeNextDayTests.cs, godot/tests/StuckPlayerMainUiTests.cs (one test)
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~LedgerBeforeNextDayTests|FullyQualifiedName~StuckPlayerMainUiTests"
- gates: none

## Escalations
none

## Log
- 2027-01-01: both fixes red then green.
