---
name: rlss-release
description: Prepare or publish an official RLSSDesk Windows release. Use for RLSSDesk changelog updates, release version bumps, and running or verifying the tag-triggered GitHub release.
---

# RLSSDesk releases

Work from the root of `KristanLaimon/RLSSDesktop`. The root tracks `src/version.json`, and `src` also has its own Git history.

## Prepare the release

1. Inspect [CHANGELOG.md](../../../CHANGELOG.md), [src/version.json](../../../src/version.json), both Git worktrees, and the commits since the last relevant published release. Use the requested tag, or the prepared unpublished version if its changelog and version file agree. Use `vMAJOR.MINOR.PATCH` with an optional SemVer prerelease suffix. Beta tags are normal GitHub releases.
2. Add concise, user-facing notes from the changes included in this release. Move applicable notes from `## [Unreleased]` into `## [<tag>]`. Reuse an existing prepared section, keep one heading per tag, and preserve unrelated notes and older releases. Set `src/version.json` to the same tag.
3. Run `./scripts/release-notes.ps1 -Tag <tag>` from the root and check that it extracts exactly the notes meant for GitHub. Run relevant checks for changes included in the release. Commit changed release files with Conventional Commits in each affected repository. When the version file changes, commit it in both `src` and the root. Keep unrelated work out of the release commits.

## Publish and verify

Invoking this skill with a release version means prepare and publish the release: create the annotated tag, push that tag, and verify the release, subject to any current no-push instruction. A request only to prepare notes or create/edit this skill is local work. The public target is `origin` at `KristanLaimon/RLSSDesktop`. Some checkouts still use its previous name, `KristanLaimon/DESK-RLSS-TOP`. Publish through the root repository only.

1. Verify the remote URL, GitHub CLI access, the exact root commit to release, and the commits it would expose beyond the public branch. Confirm the tag's commit contains the intended changelog, version, code, and [release workflow](../../../.github/workflows/release.yml). Omit dirty or unrelated work. Check for an existing local tag, remote tag, or GitHub release with that version. Reuse a matching tag and verify or resume an existing release. If a tag points at another commit, stop and report the conflict.
2. Create an annotated root tag on the verified commit and include a `Release-Branch: <branch>` line in the annotation. Push that tag alone with `git push --no-follow-tags origin "refs/tags/${tag}:refs/tags/${tag}"` in PowerShell. The tag push triggers `release.yml`, which builds and tests Windows, extracts the tagged changelog section, and publishes `RLSSDesk.exe`. The launcher displays the tag, source branch, and short commit hash.
3. Find the push run with `gh run list --repo KristanLaimon/RLSSDesktop --workflow release.yml --event push --branch $tag --commit $commit`, where `$commit` is the tagged commit SHA. Follow that run through completion and inspect any failed steps. Rerun failed jobs if a transient failure leaves the release safe to retry. If the source needs a fix after the tag has been pushed, resolve a new release version before publishing again. [GitHub CLI run list](https://cli.github.com/manual/gh_run_list)
4. Verify the official GitHub release is published as a normal release with the expected tag and notes. Check that the asset is `RLSSDesk.exe` with an empty display label and a SHA-256 digest in `gh api repos/KristanLaimon/RLSSDesktop/releases/tags/<tag>`. Report the release and workflow links, or the exact step still blocked.
