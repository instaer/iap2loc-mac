# Upstream review tracker

| Item | Value |
| --- | --- |
| Upstream repository | [D1ngtalk/iap2loc](https://github.com/D1ngtalk/iap2loc) |
| Original fork base | [`c327d62637ac45176c0822b208e9ea06337c56ee`](https://github.com/D1ngtalk/iap2loc/commit/c327d62637ac45176c0822b208e9ea06337c56ee) |
| Last reviewed upstream release | [`v0.2.5`](https://github.com/D1ngtalk/iap2loc/releases/tag/v0.2.5) |
| Last reviewed upstream commit | [`fbb25c1b4f09d5c8692674bac44720f0bbac14df`](https://github.com/D1ngtalk/iap2loc/commit/fbb25c1b4f09d5c8692674bac44720f0bbac14df) |
| Review date | 2026-12-30 |
| Required macOS changes pending | None |

The reviewed commit was both the release tag and the tip of upstream `main` on the review date. The fork's original base was verified using the Git commit graph.

## Review: base → v0.2.5

[Compare commits](https://github.com/D1ngtalk/iap2loc/compare/c327d62637ac45176c0822b208e9ea06337c56ee...fbb25c1b4f09d5c8692674bac44720f0bbac14df)

- [`30e4ba9d` (#55)](https://github.com/D1ngtalk/iap2loc/commit/30e4ba9d8cfddf108c0b038248cff9a8ce9d9671): CI trigger and documentation changes. Restricting macOS builds to relevant paths could be useful for reducing CI work, but is optional and does not affect app functionality. The fork uses a separate release workflow.
- [`fbb25c1b` (#54)](https://github.com/D1ngtalk/iap2loc/commit/fbb25c1b4f09d5c8692674bac44720f0bbac14df): iOS App Intents/Shortcuts and Live Activities changes. Not applicable to the macOS-only fork.

The desktop fixes mentioned in the v0.2.5 release notes (pausing paths while unsubscribed, clamped jump speed, and the cold-start cooldown after large teleports) were already included in the original fork base. The corresponding path-target and track-motion source files match upstream; the fork's location-session changes retain those fixes and add authentication-failure handling. The upstream protocol tests are retained.

No upstream functional changes were merged during this review.

## Next review

[Compare the last reviewed commit with upstream main](https://github.com/D1ngtalk/iap2loc/compare/fbb25c1b4f09d5c8692674bac44720f0bbac14df...main).

Inspect new release notes and commit diffs, record any required macOS changes separately, and update the reviewed-version and commit fields after the review. The review checkpoint is not a claim that every upstream commit has been merged.
