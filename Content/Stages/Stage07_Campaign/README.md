# Stage 07 — Campaign and defensive combat awareness

**Status: active.** This stage currently adds defensive awareness of ordinary and flying hostile NPCs to the agent's navigation system. It does not claim that the full campaign or boss encounters are complete.

## Implemented defensive foundation

- Classifies active, damaging, non-friendly, non-town NPCs as hostile navigation threats.
- Builds a short-lived threat field from current NPC bounds and a short linear motion forecast.
- Uses a wider vertical safety envelope for no-gravity/flying NPCs.
- Feeds hostile NPC risk into the same navigation map used by local movement and weighted A*.
- Reverses away from an approaching threat when the opposite lane is materially safer.
- If already near a threat, chooses a lower-risk side; equal-risk lanes preserve the current heading to avoid left/right oscillation.
- Suppresses a jump when the forward lane is occupied by a hostile NPC, avoiding accidental movement toward an overhead/flying threat.
- At 35% health or lower, a nearby hostile temporarily takes priority over resource collection and exploration. The agent retreats into a clear lane for a short recovery window, does not mine/open doors/jump during that retreat, and holds position when both directions are threatened.
- The retreat direction is re-evaluated as threats move; a terrain hazard blocks an otherwise unsafe retreat lane.
- Defensive movement is coordinated by an explicit state machine: Exploring → ThreatDetected → Evading or Retreating → Holding when no route is safe → Recovering → Exploring.
- The state machine uses short commitment windows and remembers the chosen lane to reduce direction oscillation. The navigation layer supplies horizontal safety checks and can offer a verified vertical fallback.
- Vertical fallback uses an accessible rope when the two-tile destination is clear and free of critical terrain/NPC risk, or a one-way-platform descent only when the existing safe-drop scan confirms a clear shaft and safe landing. The state machine does not invent a vertical route; it only accepts one that navigation has already checked.

## Runtime validation

The dedicated-server suite checks:
- ordinary ground-hostile NPC detection;
- predicted crossing by a moving no-gravity/flying NPC;
- exclusion of friendly and non-damaging NPCs;
- retreat direction when the forward lane is threatened;
- choosing a safer side when already close to a hostile;
- stable heading when both escape lanes have equal risk;
- jump suppression when a hostile is in the forward lane;
- low-health retreat activation thresholds, clear-lane selection and holding position when both lanes are threatened;
- state transitions from exploration through threat detection, evasion, retreat, holding and recovery;
- selection of a safe upward rope route or checked downward platform/rope route when horizontal lanes are blocked;
- holding when horizontal and vertical routes are all unsafe;
- suppression of ordinary traversal actions while defensive states are active;
- resumption of exploration after defensive timers expire.

## Acceptance boundary

This is a defensive awareness and navigation foundation, not a complete combat implementation or an end-to-end boss campaign. The current change does not add attack behavior. Full campaign progression and client-side gameplay validation remain separate work.
