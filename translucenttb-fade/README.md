# TranslucentTB fade patch

Makes TranslucentTB's **blur** fade in from the top of the taskbar: no blur at the top edge, full blur at the bottom,
eased in between. No more hard line where the page meets the taskbar.

- `fade.patch`: the change, as a git diff against TranslucentTB `62276f0` (2026-11-24, version 2026.4). It also applies
  to the older `d4636e4` (2026-08-31): the patched file is identical in both.
- `XamlBlurBrush.cpp`: the full patched file (`ExplorerTAP/XamlBlurBrush.cpp`), if the patch no longer applies.
- `settings.example.json`: the TranslucentTB settings used with it.

## How it works

TranslucentTB draws its blur inside Explorer as a Windows Composition effect: backdrop → Gaussian blur → tint. The
patch adds one more step: composite with a vertical gradient (transparent at the top, opaque at the bottom) in
`DESTINATION_IN` mode, which keeps the blur only where the gradient is opaque.

Two things that don't work, found the hard way:
- Wrapping the blur in a `CompositionMaskBrush` renders nothing at all, so the gradient has to go inside the effect.
- Two effects in one graph with the same name fail with "Duplicate effect name", so the fade step is named `FadeEffect`.

If the fade cannot be built, the code falls back to the normal blur instead of leaving the taskbar empty.

To change the curve, edit the `stops` table (offset from top, opacity).

## Build and install

1. Clone TranslucentTB and apply the patch:
   ```
   git clone https://github.com/TranslucentTB/TranslucentTB
   cd TranslucentTB
   git checkout 62276f0
   git apply path\to\fade.patch
   ```
2. Visual Studio 2026 → Visual Studio Installer → More → **Import configuration** → the repo's `.vsconfig`.
3. Run `vcpkg integrate install` once (VS's own vcpkg: `C:\Program Files\Microsoft Visual Studio\18\Community\VC\vcpkg\vcpkg.exe`).
4. **Windows only:** the repo's `*/vcpkg-configuration.json` files are symlinks, and git usually checks them out as
   text files containing a path. Replace each one with a copy of `Common/vcpkg-configuration.json`, otherwise vcpkg
   fails with "Unexpected character".
5. Restore the NuGet packages once (2026.4 pulls the Windows SDK as a NuGet package), then build the package
   project (building the `.slnx` itself from the command line hits a circular-dependency error):
   ```
   msbuild TranslucentTB.slnx /t:restore /p:RestorePackagesConfig=true
   msbuild AppPackage\AppPackage.wapproj /restore /p:Configuration=Release /p:Platform=x64 /p:SolutionDir=%CD%\ /p:RestorePackagesConfig=true /p:AppxPackageSigningEnabled=false /p:AppxBundle=Never /p:UapAppxPackageBuildMode=SideloadOnly
   ```
6. Turn on **Developer Mode** (Settings → System → Advanced), then register the build:
   ```
   Add-AppxPackage -Register AppPackage\bin\x64\Release\AppxManifest.xml
   ```
   It installs as "TranslucentTB (Dev)", next to the Store version. Disable the Store version's autostart.
   Only needed once: after a rebuild the registered files update in place, and registering again fails with
   `0x80073CFB`.
7. Restart Explorer, then start TranslucentTB (Dev). Explorer keeps the old blur code loaded until it restarts.

Windows runs the app straight from that build folder, so don't delete or clean it. To rebuild, stop TranslucentTB
first (it locks its own exe).

## Keeping it working

This build does not update itself, unlike the Store version. When TranslucentTB releases a new version, or a
Windows update leaves the taskbar opaque or unblurred, check out the latest TranslucentTB release, apply the patch
again and rebuild (steps 1 and 5), then restart Explorer. If `git apply` fails because upstream changed the file,
copy the fade part of `XamlBlurBrush.cpp` by hand.

TranslucentTB is GPL-3.0; this patch is under the same license.
