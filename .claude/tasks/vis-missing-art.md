# vis-missing-art — the two loud placeholders get real pixels
- lane: visuals
- agent: gameslop session 2027-01-01
- status: in-progress
- branch: fix/missing-art-bryn-memorial
- pr: (not open yet)
- owned dirs: godot/assets/art/mentor-bryn*, godot/assets/art/memorial-wall*, art/build/mentor-bryn.build.json, art/build/memorial-wall.build.json
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test sim/GameSim.Tests/GameSim.Tests.csproj --filter Category!=Balance ; .\tools\engine-test.ps1
- gates: none

## Escalations
none

## Log
- 2027-01-01 claimed. `mentor-bryn` (56x56 portrait) and `memorial-wall` (80x32 venue) have no committed art, so both draw the magenta placeholder in the live town and the mentor banner. The local SDXL pipeline is unavailable (GPU changed), so these are generated with a hosted image model and recorded as such in their build files.
