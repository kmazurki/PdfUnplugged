# Code signing policy

Windows releases of PDF Unplugged are to be signed through the [SignPath Foundation](https://signpath.org),
which provides free code signing for open-source projects. Until the project is accepted, Windows files are
not signed, and Windows SmartScreen may warn on first run ("More info" > "Run anyway").

Once signing is active, this line applies: *Free code signing provided by [SignPath.io](https://signpath.io),
certificate by [SignPath Foundation](https://signpath.org).*

## What is signed

Only files built from this repository's source by the [Release workflow](.github/workflows/release.yml) on
GitHub-hosted machines: the Windows installer and the program in the portable Windows zip. Nothing built on a
personal computer is submitted for signing. Third-party components are included as published by their
authors and are not signed by this project.

## Roles

| Role | Members |
|---|---|
| Committers and reviewers | [kmazurki](https://github.com/kmazurki) |
| Approvers | [kmazurki](https://github.com/kmazurki) |

Every signing request is approved by hand before it is signed. All members use multi-factor authentication
for GitHub and SignPath.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by
the user or the person installing or operating it. It has no telemetry, no update check and no online features.
