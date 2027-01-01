# vis-day1-copy — day-1 wording: send-off sale beat, stale distance hint, sim keys in feedback
- lane: visuals
- agent: makers-mark fix session (VM)
- status: pr-open
- branch: fix/vis-day1-copy
- pr: (set on open)
- owned dirs: godot/scripts/MainUi.cs (SendOffSaleBeat, distance-hint toast only), godot/scripts/panels/ShopPanel.cs (feedback lines, row labels), godot/scripts/panels/ForgePanel.cs (feedback lines), godot/scripts/panels/BountyPanel.cs (post feedback line), godot/tests/SendOffSaleBeatTests.cs, godot/tests/WorldInput2DNoTargetInteractTests.cs, godot/tests/ShopFeedbackPlainWordsTests.cs
- must not edit: CLAUDE.md deny-list + other claims' dirs
- test command: dotnet test godot/tests --settings .runsettings --filter "FullyQualifiedName~SendOffSaleBeatTests|FullyQualifiedName~WorldInput2DNoTargetInteractTests|FullyQualifiedName~ShopFeedbackPlainWordsTests"
- gates: none

## Escalations
none

## Log
- 2027-01-01: E, G and D done on one branch, each red then green.
