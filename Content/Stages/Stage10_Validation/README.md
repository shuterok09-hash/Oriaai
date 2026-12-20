# Stage 10 — Validation and regression

Owns the dedicated-server runtime test harness and console command, together with source/packaging verification in `.github/scripts`.

Every behavior-changing stage adds focused tests here or in a colocated fixture. Fixtures must restore tiles, inventory, projectile and global state in `finally`.
