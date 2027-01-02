# fix-tutorial-points-at-the-anvil — with copper in hand the first step points at the craft station
- lane: engine
- agent: gameslop session 2027-01-02
- status: pr-open
- branch: feat/forge-panel-shows-what-you-can-make
- pr: #1051
- owned dirs: godot/scripts/ui/TutorialFlow.cs (AnchorFor only), godot/tests/StationAnchorHandoffTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-02 claimed. The recipe fold that started on this branch was reverted here: worker 1's Craft tab PR (#1018) restructures the same list, and the fold is rebuilt on top of it.
