# Storage manager

A small Windows app (about 260 KB) that shows where every byte on your drives goes and lets you safely delete what isn't needed. It also de-bloats Windows and checks disk health.

## Download

1. Open the [latest release](https://github.com/edward25m/storage-manager/releases/latest).
2. Under **Assets**, click **StorageManager.exe**.
3. Double-click the downloaded file. Click **Yes** when Windows asks for permission. The app needs administrator rights to read every folder.
4. The first time, Windows may show **"Windows protected your PC"**. Click **More info**, then **Run anyway**. This happens because the app isn't signed by a big company.
5. The app offers to install itself. Say **Yes** to add it to the Start menu, the right-click menu and low-space warnings.

It works on Windows 10 and 11. Nothing else needs to be installed, and it works fully offline.

## What it does

- **Overview:** usage of every drive (internal and external, SSD or hard disk), what's using the space, hidden space users, and what grew since the last scan.
- **Explore:** click down from a drive to every single file, with a map where block size shows how big things are. Every item is labelled:
  - **Safe:** temporary and cache data that rebuilds itself.
  - **Review:** your own files. You decide.
  - **System:** part of Windows. It can't be deleted here, and the app explains the proper setting.
  - **Never touch:** folders you've protected.
- **Cleanup:** temp files, browser caches, Windows Update leftovers, crash dumps, the Recycle Bin, old installers, Windows.old and leftovers from uninstalled programs. Also hibernation, restore points and the component store, through the proper Windows tools.
- **Large files** and **Duplicates:** duplicates means files with identical content. One copy in each group always stays.
- **Apps:** installed programs with their size and when you last used them.
- **De-bloat Windows:** choose Light, Thorough or Custom, then untick anything you want to keep. It covers preinstalled apps, startup programs, ads and suggestions, Widgets/Copilot and background services. A restore point is created first, and every change can be undone from History. Manufacturer apps are never ticked automatically.
- **Disk health:** health, temperature, hours powered on and bad sectors, in plain words (Good, Watch, Replace soon). Optimize runs TRIM on SSDs and defragments hard disks.
- **History:** everything you deleted or changed, with undo where possible.
- **Low-space warning** when any internal drive drops below 10% free.
- **Right-click menu** on folders and drives: on Windows 11 it's under "Show more options".

Your own files always go to the Recycle Bin. Temporary and cache files are deleted permanently because they rebuild themselves.

## Updating

Download the new `StorageManager.exe` from Releases and run it. Then go to **Settings** and click **Update installed copy with this one**. Your settings and history are kept in `C:\ProgramData\StorageManager`.

## Uninstalling

Go to Windows **Settings > Apps**, select **Storage manager**, and click **Uninstall**. Or use the Uninstall button in the app's Settings.

## Building from source

The app uses C# and WinForms on .NET Framework 4.8, which is built into Windows. On Windows, run `dotnet build src/StorageManager -c Release`. Every push to GitHub builds it automatically, and tags starting with `v` publish a release.
