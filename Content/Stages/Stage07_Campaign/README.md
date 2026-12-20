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

## Runtime validation

The dedicated-server suite checks:
- ordinary ground-hostile NPC detection;
- predicted crossing by a moving no-gravity/flying NPC;
- exclusion of friendly and non-damaging NPCs;
- retreat direction when the forward lane is threatened;
- choosing a safer side when already close to a hostile;
- stable heading when both escape lanes have equal risk;
- jump suppression when a hostile is in the forward lane.

## Acceptance boundary

This is a defensive awareness and navigation foundation, not a complete combat implementation or an end-to-end boss campaign. The current change does not add attack behavior. Full campaign progression and client-side gameplay validation remain separate work.
