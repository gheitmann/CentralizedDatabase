# CentralizedDatabase

## Original project

- Original repository: https://svn.code.sf.net/p/mp-plugins/code/trunk/plugins/CentralizedDatabase/
- Original author(s): antihero05, pOpY
- Licence: No licence file was found in the original repository; all rights remain with the author.
- This repository is an unofficial MediaPortal 1.39 port maintained by the
  Mediaportal-Plugin-Team. All credit for the original work remains with its authors.

Background plugin for MediaPortal 1.39 that synchronizes watched state, resume data and media files across databases/folders of multiple HTPCs.

## Package

`dist/CentralizedDatabase-0.6.0.999.mpe1` (45,630 bytes, 3 files) installs `CentralizedDatabase.dll` to `Plugins\Windows` and `de.xml`/`en-US.xml` to `Language\CentralizedDatabase`.

## Status

- AnyCPU build against MediaPortal 1.39: 0 errors; `CompatibleVersion("1.39.0.0")`; version 0.6.0.999.
- Preflight and x64 client smoke PASS; clean manifest with `InstallFiles` sections.
- Live x64 `SyncFolder` test (copy-at-startup) copied `sync_test.txt` (30 bytes) to the destination and started the worker thread; fresh install without configured sync objects starts cleanly without a worker.
- Not tested: MovingPictures/TVSeries/video database file sync and the playback watched-event flow; the WinForms setup dialog was not visually exercised.

## Building

Open `CentralizedDatabase.csproj` with .NET Framework 4.7.2 and MediaPortal 1.39 references.

## Licence

GNU GPL v2 or later; see source headers. Origin: MediaPortal plugins SVN `mp-plugins/trunk/plugins/CentralizedDatabase`.
