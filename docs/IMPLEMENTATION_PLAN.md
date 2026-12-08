# FileLabs Verified — implementation plan

## Baseline
- [x] CI restores the complete upstream Windows source and required runtime assets for each build (the GitHub workflow performs this from the upstream archive).
- [x] Retain the upstream MIT licence notice.
- [x] Windows x64 project build and self-contained publish pass in GitHub Actions with the feature changes.
- [x] Run the isolated integrity self-test successfully in GitHub Actions.\n- [ ] Investigate the separate upstream transfer-engine self-test failure (`paused same-volume move moves nothing`) in the hosted runner; it is not counted as an integrity-feature failure.

## Verification design

### Transfer verification
- [x] Preserve the existing transfer verification flow and allow xxHash3, SHA-256 or SHA-512 selection.
- [x] Record source and destination paths, file sizes, timestamps, selected algorithm, start/end times, and per-file outcome where available.
- [x] Never label a transfer verified if a read error or comparison failure occurred.

### Independent hashing and manifests
- [x] Support SHA-256, SHA-512 and xxHash3 for independent folder manifests.
- [x] Use a versioned JSON manifest with relative paths, file lengths, algorithm identifiers, digests and UTC timestamps.
- [x] Record manifest creation time and tool/version metadata.
- [x] Record unreadable files, access errors and files that change during hashing as explicit errors.

### Later folder verification
- [x] Load a previously generated manifest and compare the current folder against it.
- [x] Report missing, changed, additional and unreadable files separately.
- [x] Reject path traversal and reparse-point paths when resolving manifest entries.
- [x] Explain that a matching hash proves byte-for-byte agreement with the manifest, not the provenance or authenticity of the manifest itself.

### Reporting
- [x] Save HTML and JSON transfer reports alongside the destination data; later folder checks can save HTML reports.
- [x] Include algorithm names and digest values, scope, timestamps, counts, exceptions and an unambiguous overall result.
- Avoid modifying source evidence or existing destination files when producing reports.

## Release and quality
- [x] Build on a Windows GitHub Actions runner using the project .NET SDK.
- [x] Publish self-contained win-x64 output.
- Package an installer only after the upstream Inno Setup script and assets have been migrated and validated.
- [x] Run the isolated integrity self-test and publish the Windows x64 build artifact.\n- [x] Add automated tests for HTML/JSON transfer-report generation and failed folder-report output.\n- [ ] Add full end-to-end copy-transfer verification tests and manually validate the desktop UI.
- Do not describe a build as tested until the workflow has completed successfully.


## Current validation record
- GitHub Actions run: https://github.com/landerson0716/FileLabs-Verified/actions/runs/48046192548
- Result: Windows build, self-contained publish and isolated integrity self-test passed.
- Artifact: `FileLabs-Verified-win-x64` (85,438,690 bytes; retained by GitHub Actions until 8 March 2027).
- Scope note: the legacy full application self-test was attempted but did not complete in the hosted runner. It is not counted as a pass. Transfer-report generation is compiled but still needs dedicated automated end-to-end coverage and a manual application check.


## Latest successful validation
- GitHub Actions run: https://github.com/landerson0716/FileLabs-Verified/actions/runs/48048414910
- Build: succeeded.
- Self-contained Windows x64 publish: succeeded.
- Focused integrity self-test: succeeded.
- Artifact: `FileLabs-Verified-win-x64` (85,450,235 bytes).
- SHA-256 of uploaded artifact archive: `1612356712e9ba671ec720303b0ef8ea201f4cefcc00e3fd5436706012b17f42`.
- Artifact expiry: 8 March 2027.
