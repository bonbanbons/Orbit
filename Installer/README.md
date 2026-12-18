# Orbit Windows Setup

Build the desktop app first. Package the Windows folder containing `Orbit.exe`, both guides, the three asset licenses and the complete `ThirdParty` directory. From the source root on Windows, run

```powershell
./Installer/Build-Installer.ps1 -Package ./publish/Windows -Output ./publish/Orbit-Setup.exe
```

Pass `-Version 1.0.1` for a new release. The script downloads the [portable NSIS 3.13 compiler](https://github.com/electron-userland/electron-builder-binaries/releases/tag/nsis%402.0.4) into a build-only directory, verifies the pinned SHA-256 digest and compiles without installing a compiler. A previously downloaded archive can be reused by pointing `-ToolsDir` at its folder. The package file list is restricted to the app, the required documents and license notices. The build compares the bundled icon and every payload byte with the originals without launching the installer.

For production, sign the desktop executable before packaging, then sign the finished installer and verify both signatures. The script itself does not sign files.

## Player experience

Setup asks for an explicit Install click, adds a Start menu entry and offers a desktop shortcut. The application lives in `%LOCALAPPDATA%\Programs\OrbitTracker`. The installer runs as the current Windows user. Install a new release over an existing copy after closing Orbit. Uninstall through Windows Settings → Apps → Installed apps. To erase saved local history and account credentials, use **Clear history** in Orbit before uninstalling. Uninstall preserves player data, game files and unrelated files in the install folder.

## Release checks

On a clean Windows account, check install with and without a desktop shortcut, launching through Start, the close-app prompt during upgrade, persistence after upgrade and removal via Windows Settings. Verify the configured service and WebView2 runtime on that machine. These checks are separate from the build-time payload comparison.
