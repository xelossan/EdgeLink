# winget source

EdgeLink is installed and updated with winget from a self-hosted package source. Only manifests are
kept there; winget downloads the installer from this repository's GitHub releases. The server is
set up and run outside this repository; it checks this repository's releases every hour.

## Releasing a new version

Nothing in this folder needs to change. Tag the commit and push the tag:

```powershell
git tag v1.2.3
git push origin v1.2.3
```

The release workflow builds the version from the tag (the `<Version>` in the project file is used
only for untagged builds, so bump it too to keep local builds labelled right), creates the GitHub
release with the installer, and attaches `xelossan.EdgeLink.yaml` written by `New-Manifest.ps1`.
Within the hour the source picks the manifest up, and `winget upgrade` offers the new version.

## Installing

Once, in an elevated terminal:

```powershell
winget source add -n xsan -a https://<host>/winget/api -t Microsoft.Rest
```

Then, in any terminal:

```powershell
winget install xelossan.EdgeLink -s xsan
winget upgrade xelossan.EdgeLink
```

The package is the per-user installer (`installer/EdgeLink.iss`): no administrator rights needed.
It needs the .NET 10 Desktop Runtime (`winget install Microsoft.DotNet.DesktopRuntime.10`). An upgrade
stops a running EdgeLink and starts it again afterwards.