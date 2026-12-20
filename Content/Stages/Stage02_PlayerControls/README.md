# Stage 02 — Player controls

Owns core `AgentBrain` orchestration and native Player input/control decisions. Stage-specific policy lives in separate partial files in its owning module (for example Stage 04 navigation).

Keep Terraria's authoritative Player physics in the native update loop; do not create an NPC controller or duplicate collision physics.
