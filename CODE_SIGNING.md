# Code signing policy

**Network Tool 1.0.0 is unsigned.** The project is preparing to apply for the SignPath Foundation open source program. No signing service is active. Each [release](https://github.com/jchamlin/NetworkTool/releases) identifies its signing status.

The following attribution applies only to future releases signed through that program.

> Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

## Responsibilities

Technology Partners LLC maintains Network Tool. The current maintainer holds all three roles.

| Role | Member | Responsibility |
| --- | --- | --- |
| Author and committer | [J.C. Hamlin](https://github.com/jchamlin) | Maintain the source, build scripts and workflows. |
| Reviewer | [J.C. Hamlin](https://github.com/jchamlin) | Review every change from outside contributors before merging, including changes to dependencies and build configuration. |
| Signing approver | [J.C. Hamlin](https://github.com/jchamlin) | Check the release commit, build and artifact, then manually approve each signing request. |

Project members must use multi-factor authentication on GitHub and SignPath.

## Release controls

1. Review the exact source revision, including the [Windows build workflow](.github/workflows/build.yml) and [build script](build.ps1). Run the tests before release.
2. Build from source on a GitHub-hosted Windows runner. The workflow checks the executable's product name and version. Pull requests do not produce signing candidates.
3. Only request signing for this project's executable from the reviewed release commit. Verify the repository, commit, build run, expected product name `Network Tool`, and release version. Never sign a local upload or third-party executable.
4. Each signing request requires manual approval. Before publishing a signed release, verify the Authenticode signature, certificate identity, timestamp and version. Compute SHA-256 **after** signing and publish the digest with the exact executable.
5. Label unsigned releases explicitly. A matching checksum detects changes to a download but cannot establish publisher identity on its own.

## Privacy

See the [privacy policy](PRIVACY.md) for details about local data, backups and sharing.
