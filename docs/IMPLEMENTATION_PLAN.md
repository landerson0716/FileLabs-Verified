# FileLabs Verified — implementation plan

## Baseline
- [ ] Migrate the complete Windows WPF application source and required runtime assets from upstream.
- [x] Retain the upstream MIT licence notice.
- [ ] Confirm the migrated project builds unchanged before feature modifications.
- [ ] Run the existing self-test suite and record its result.

## Verification design

### Transfer verification
- Preserve the existing xxHash3 verification performed by the transfer engine.
- Record source and destination paths, file sizes, timestamps, selected algorithm, start/end times, and per-file outcome where available.
- Never label a transfer verified if a read error or comparison failure occurred.

### Independent hashing and manifests
- Support SHA-256, SHA-512 and xxHash3 where appropriate.
- Use a versioned, deterministic manifest format with relative paths, file lengths, algorithm identifiers and digests.
- Record manifest creation time and tool/version metadata.
- Treat unreadable files, access errors and files that change during hashing as explicit errors, not silent omissions.

### Later folder verification
- Load a previously generated manifest and compare the current folder against it.
- Report missing, changed, additional and unreadable files separately.
- Prevent path traversal when resolving manifest paths; all entries must remain inside the selected root.
- Explain that a matching hash proves byte-for-byte agreement with the manifest, not the provenance or authenticity of the manifest itself.

### Reporting
- Save a human-readable HTML report alongside the destination data, with an optional machine-readable JSON record.
- Include algorithm names and digest values, scope, timestamps, counts, exceptions and an unambiguous overall result.
- Avoid modifying source evidence or existing destination files when producing reports.

## Release and quality
- Build on a Windows GitHub Actions runner using the .NET SDK required by the project.
- Publish self-contained win-x64 output.
- Package an installer only after the upstream Inno Setup script and assets have been migrated and validated.
- Run unit/self-tests and retain build logs as workflow artifacts.
- Do not describe a build as tested until the workflow has completed successfully.
