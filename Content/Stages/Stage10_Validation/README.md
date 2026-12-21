# Stage 10 — Validation and regression

Owns the dedicated-server runtime test harness and console command, together with source/packaging verification in `.github/scripts`.

Every behavior-changing stage adds focused tests here or in a colocated fixture. Fixtures must restore tiles, inventory, projectile and global state in `finally`.

## Repeatable headless checks

With `ORIAAI_GAMETEST=1`, the dedicated-server suite additionally runs 1,200
agent player phases (the registry's own pre-entity/pre-player/post-player
hooks around native `Player.Update`). Every 300 iterations it verifies the slot
or recovery state and decodes fresh save and wire-format snapshots. A console
run without that CI environment flag skips the soak; do not run the suite on
a player's real world. This is a bounded component soak, not 1,200 complete
world ticks, a two-client session, or an unattended Moon Lord playthrough.
