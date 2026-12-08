# FileLabs Verified — implementation plan

## Baseline
- [x] CI restores the complete upstream Windows source and required runtime assets for each build (the GitHub workflow performs this from the upstream archive).
- [x] Retain the upstream MIT licence notice.
- [x] Windows x64 project build and self-contained publish pass in GitHub Actions with the feature changes.
- [ ] Run the legacy full application self-test suite in a supported desktop environment (the existing suite did not complete in the hosted runner).\n- [x] Add and pass an isolated integrity self-test in GitHub Actions.

## Verification design

### Transfer verification
- [x] Preserve the existing transfer verification flow and allow xxHash3, SHA-256 or SHA-512 selection.
- Record source and destination paths, file sizes, timestamps, selected algorithm, start/end times, and per-file outcome where available.
- Never label a transfer verified if a read error or comparison failure occurred.

### Independent hashing and manifests
- [x] Support SHA-256, SHA-512 and xxHash3 for independent folder manifests.
- [x] Use a versioned JSON manifest with relative paths, file lengths, algorithm identifiers, digests and UTC timestamps.
- Record manifest creation time and tool/version metadata.
- [x] Record unreadable files, access errors and files that change during hashing as explicit errors.

### Later folder verification
- [x] Load a previously generated manifest and compare the current folder against it.
- [x] Report missing, changed, additional and unreadable files separately.
- [x] Reject path traversal and reparse-point paths when resolving manifest entries.
- Explain that a matching hash proves byte-for-byte agreement with the manifest, not the provenance or authenticity of the manifest itself.

### Reporting
- [x] Save HTML and JSON transfer reports alongside the destination data; later folder checks can save HTML reports.
- Include algorithm names and digest values, scope, timestamps, counts, exceptions and an unambiguous overall result.
- Avoid modifying source evidence or existing destination files when producing reports.

## Release and quality
- [x] Build on a Windows GitHub Actions runner using the project .NET SDK.
- [x] Publish self-contained win-x64 output.
- Package an installer only after the upstream Inno Setup script and assets have been migrated and validated.
- [x] Run the isolated integrity self-test and publish the Windows x64 build artifact.\n- [ ] Add dedicated automated tests for transfer-report generation and end-to-end copy verification.
- Do not describe a build as tested until the workflow has completed successfully.


## Current validation record
- GitHub Actions run: https://github.com/landerson0716/FileLabs-Verified/actions/runs/48046192548
- Result: Windows build, self-contained publish and isolated integrity self-test passed.
- Artifact: `FileLabs-Verified-win-x64` (85,438,690 bytes; retained by GitHub Actions until 8 March 2027).
- Scope note: the legacy full application self-test was attempted but did not complete in the hosted runner. It is not counted as a pass. Transfer-report generation is compiled but still needs dedicated automated end-to-end coverage and a manual application check.
