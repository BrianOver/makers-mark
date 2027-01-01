# vis-haggle-wheel — the wheel scrolls the drawer unless a coin stack or price tag is picked
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-haggle-wheel
- pr: (see open PRs)
- owned dirs: godot/scripts/ui/CoinStack.cs (mouse filter, wheel), godot/scripts/ui/PriceTag.cs (mouse filter, wheel), godot/tests/WheelOverValueControlsTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~WheelOverValueControlsTests"
- gates: none

## Escalations
none

## Log
- 2027-01-01: red then green.
