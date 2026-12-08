# FileLabs Verified

A Windows-focused, verification-oriented extension of [File Labs](https://github.com/limburatorul/file-labs).

## Project direction

The aim is to retain File Labs' familiar file-management experience and transfer engine while adding stronger, repeatable integrity checks and clear evidence-style reports.

Planned capabilities:

- Retain the existing post-transfer xxHash3 verification.
- Generate a saved transfer verification report in the destination.
- Create SHA-256 and SHA-512 manifests for files and folders.
- Verify a folder later against a previously generated manifest.
- Clearly distinguish successful verification, mismatches, and items that could not be read.
- Build a self-contained Windows x64 release through GitHub Actions.

## Status

The repository is being prepared for source migration and feature work. The original Windows application source and required runtime assets will be brought across before feature implementation. No release build is claimed at this stage.

## Upstream project and licence

This project is derived from [limburatorul/file-labs](https://github.com/limburatorul/file-labs). The upstream project is distributed under the MIT License. Its original copyright and licence notice are retained in this repository; see [LICENSE](LICENSE).

This is an independent derivative and is not an official release of, or endorsed by, the upstream maintainers.
