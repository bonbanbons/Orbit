# Orbit desktop updates

## For players

Install an updater-enabled release once. Keep Orbit in a writable local folder and run it as a regular Windows user. This works with the Start menu installation and the extracted portable Orbit.exe.

Orbit checks the [latest public release](https://github.com/bonbanbons/Orbit/releases/latest) at startup and once per day while it stays open. Your osu! login and replay data stay out of these requests. A published release needs a valid signature and a newer three-part version. Pushing commits alone leaves installed apps unchanged.

When the download is ready, close Orbit normally. The update installs in the background after the window closes. Launch Orbit again to use the new version. Settings lets you turn automatic updates off and check for an update just once. A manual check requests installation on exit if a newer verified version is available.

Updates replace only Orbit.exe. Your profile, login, maps, shortcuts, external guides and uninstaller stay in place. The app reports its version in Settings. If you need the latest external guides, see the [repository](https://github.com/bonbanbons/Orbit).

### If an update fails

An unavailable release, invalid signature or damaged download leaves the existing app in place. Check your internet connection, free space and folder permissions. Close the app normally and give the update a few seconds. A verified staged release can be reused offline. Reinstall from a known good release if necessary.

Orbit keeps one recovery copy named Previous.exe under `%LOCALAPPDATA%\Orbit\updates\<installation identifier>`. Each installation has its own directory. Before recovering an older version, close Orbit and back up the profile. Copy the matching Previous.exe into a separate local folder and rename the copy to Orbit.exe. Turn off automatic updates there if you need to stay on that version. Restoring the executable leaves profile data at its current revision.

## For the publisher

Use PowerShell 7.2 or later on Windows. Keep the original release key with the publisher, separate from source code and releases. The private key is protected by [Windows DPAPI for the current user](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata.protect) at `%LOCALAPPDATA%\OrbitPublisher\release-p256.dpapi`. The script never writes the unprotected key to disk. Protect and back up the publisher account and its key. Copying the file to a different account alone does not transfer access.

The official app already pins the publisher's public key in `Tracker/OrbitUpdates.cs`. To confirm it on the original machine, run the following command. If no key exists, it generates a new one and prints its public key. A new key cannot sign an update for previously shipped copies.

```powershell
./Installer/Sign-Release.ps1 -Initialize
```

For each release, increment the version in the tracker project and installer build script. Test the build. Sign the finished portable ZIP from the repository root.

```powershell
./Build.ps1
$version = ([xml](Get-Content -Raw Tracker/Orbit.csproj)).Project.PropertyGroup.Version | Where-Object { $_ }
./Installer/Sign-Release.ps1 -Version $version -Package ./publish/Orbit-Windows-x64.zip
```

Create a stable release tagged `v<version>` for the tested commit. Attach the generated `Orbit-update.json` and the exact `Orbit-Windows-x64.zip` it signs alongside the setup executable, checksums and source. Make the completed release latest. Verify that the [latest manifest](https://github.com/bonbanbons/Orbit/releases/latest/download/Orbit-update.json) and the versioned portable ZIP are publicly downloadable. Sign again if any package bytes change. Never include publisher storage, account files or signing secrets in a release.

### Trust and recovery model

The app follows [GitHub release links](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases) over HTTPS. It verifies an [ECDSA P-256 signature](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.ecdsa.verifydata) in IEEE P1363 format over the platform, version, package size and SHA-256 hashes of the ZIP and executable. This is a publisher signature for the update channel. It does not give the installer a Windows Authenticode certificate.

Only the root Orbit.exe entry is read. Both files have a 256 MiB limit. The running executable is copied for recovery and handles the update after the original process exits. It verifies the signed release again, checks the target against its own bytes, writes a same-volume temporary file, uses [File.Replace](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace) and checks the result. On a failed final check it attempts to restore the original. A later application crash cannot be detected by these file checks.

For a bad release, publish a corrected build with a higher version. If the key is lost, existing users must install a trusted replacement build manually. To change keys while the old key is still available, plan a migration release that securely authorizes the transition. Forks need their own release location, domain string in the signature and pinned key before distributing update-enabled builds.
