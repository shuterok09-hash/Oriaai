# Stage 04 — Navigation and survival

Owns world navigation, hazard scoring, wire-activation memory, moving-projectile threat estimates, safe landing/respawn, exploration and survival movement policy.

The navigation partial extends the Stage 02 brain without putting route policy back into its orchestration file.

- Local edge traversal accepts clear, hazard-safe descents of one to three tiles instead of treating shallow ledges as impassable; the current support block at the trailing edge is not counted as a shaft obstruction. The deeper cave-opening search still requires a meaningful drop.
- Dedicated-server regression coverage checks one-, two- and three-tile descents, blocked landing corridors, and the maximum safe-drop depth so a small ledge cannot cause left/right oscillation.
