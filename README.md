# FileLabs Verified

A Windows-focused, verification-oriented extension of [File Labs](https://github.com/limburatorul/file-labs).

## Project direction

The aim is to retain File Labs' familiar file-management experience and transfer engine while adding stronger, repeatable integrity checks and clear evidence-style reports.

Implemented capabilities:

- Retain post-transfer verification, with xxHash3, SHA-256 or SHA-512 selectable.
- Generate HTML and JSON transfer reports in the destination folder.
- Create versioned SHA-256, SHA-512 or xxHash3 folder manifests.
- Verify a folder later against a saved manifest, identifying missing, changed, extra and unreadable files.
- Clearly distinguish successful verification, mismatches, and items that could not be read.
- Build and publish a self-contained Windows x64 application through GitHub Actions.

## Status

The Windows application builds and publishes successfully in GitHub Actions. The isolated integrity self-tests pass. Transfer-report generation still needs dedicated end-to-end tests and manual validation in the desktop application before this should be treated as a production-ready forensic tool.

## Upstream project and licence

This project is derived from [limburatorul/file-labs](https://github.com/limburatorul/file-labs). The upstream project is distributed under the MIT License. Its original copyright and licence notice are retained in this repository; see [LICENSE](LICENSE).

This is an independent derivative and is not an official release of, or endorsed by, the upstream maintainers.
