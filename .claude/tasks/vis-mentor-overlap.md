# vis-mentor-overlap — the mentor banner stops covering an open drawer
- lane: visuals
- agent: gameslop session 2027-01-01
- status: in-progress
- branch: fix/mentor-banner-overlaps-drawer
- pr: (not open yet)
- owned dirs: godot/scripts/ui/MentorBanner.cs, godot/tests/ui/MentorBannerDrawerClearanceTests.cs, tools/shoot.ps1 (one line)
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. Seen on a rendered ForgeAnvil frame: the banner box (x=16..656) covers the left 104px of an open drawer (starts x=552) on the 1152px window.
