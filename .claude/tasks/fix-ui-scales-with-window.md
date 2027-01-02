# fix-ui-scales-with-window — text stays readable on a large window
- lane: engine
- agent: gameslop session 2027-01-02
- status: pr-open
- branch: fix/ui-scales-with-window
- pr: (see open PRs)
- owned dirs: godot/scripts/ui/UiSettings.cs (AutoFitFactor, FitToWindow), call sites in MainUi._Ready and NewGameSelect._Ready, godot/scripts/tools/AgentPlaytest.cs (mouse coords), godot/tests/UiFitsTheWindowTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-02 claimed. Owner's hands-on note: "The bottom text is too small/hard to read". Seen in 1920x1080 frames: UI drawn at 1152x648 pixel sizes.
