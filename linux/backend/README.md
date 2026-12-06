# Linux Java bridge

This source set preserves the production Java bridge used by the Linux port and
its regression fixtures. It originated from the Windows-compatible bridge at
`722f093`, with the subsequent cross-platform fixes included in this PR.
`tools/build-backend-common.py` compiles this directory and the pinned HMCL
ManagedProcess display-buffer fix. The fixed HMCL core JAR is not modified.

The root `backend/` remains the macOS implementation. Keeping the Linux bridge
separate avoids replacing newer macOS game-control, resource and world-import
behavior with the port's compatibility changes. Future consolidation should
compare both implementations and run the fixtures in `linux/backend-checks`.
