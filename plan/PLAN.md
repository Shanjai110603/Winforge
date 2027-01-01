# WinForge storage plan: find hidden and unused files

Goal: show where the disk space went, including places Windows hides, and make it safe to get it back.

## Audit: what Storage Studio misses today

Found by reading the code. Nothing here has been measured on a user's PC.

| # | Issue | Effect | Where |
|---|---|---|---|
| 1 | Unreadable folders are skipped silently | Totals look complete when they are not | `StorageAnalyzer.ScanDirectoryRecursive` |
| 2 | The folder tree is calculated but never shown | You cannot see which folder is big | `StorageScanResult.RootNode`, `StoragePage.xaml` |
| 3 | No "last used" information | Forgotten files cannot be found | `StorageFileItem` has only a modified date |
| 4 | Hidden items are not marked | Hidden space looks like ordinary space | `StorageFileItem`, `StorageNode` |
| 5 | The largest-files list is display only | No way to open the location or remove a file | `StoragePage.xaml` |
| 6 | Known space hogs are not recognized | No mention of hibernation, Windows.old, WSL and Docker disks, phone backups or AI models | no code exists |
| 7 | Cleanup covers only the default Chrome and Edge profile | Other profiles and browsers are ignored | `SystemCleaner.GetStandardCategories` |
| 8 | OneDrive online-only files count at full size | Reports space that is not in use | `StorageAnalyzer` uses `Length` |
| 9 | Hard-linked files are counted more than once | `C:\Windows\WinSxS` is overstated | `StorageAnalyzer` uses `Length` |
| 10 | A scan cannot be cancelled | Scanning all of C: has to run to the end | `StorageViewModel.AnalyzeAsync` passes no token |
| 11 | No history | "What grew since last month?" has no answer | scans are not saved |
| 12 | No administrator scan | System folders stay invisible | the broker has no storage command |

## Already done

- Cleanup, empty folders, duplicates, build folders and app leftovers share one set of safety rules, ask first and report failures.
- The Recycle Bin is measured and can be emptied.
- `scripts/find_space_hogs.ps1` gives a read-only report covering issues 1 to 4, 6 and 8 until the app does.

- Storage page, "What can I delete?": marks each item Safe to delete, Check first or Keep, with the reason.
  It covers issues 3 to 6 for large files and known locations. The engine is `DeletionAdvisor`; it uses fixed rules, runs
  only on the PC, preselects nothing, and never calls a file safe just because it is old.

## Phase 1: show the truth (done)

- Count unreadable folders and say so next to the total (1).
- Show the folder tree, largest first, with a "Hidden" label (2, 4).
- Count online-only files as zero and explain the WinSxS number (8, 9). Hard-linked files are explained, not subtracted:
  finding them means opening every file, which makes a scan much slower.
- For a whole drive, show the scan total beside the used space Windows reports.
- Add a Cancel button (10).

Done when the total plus the "could not read" note explains the used space Windows reports, and a scan of C: can be stopped.

## Phase 2: find hidden and unused files (done)

- Mark each item Safe to delete, Check first or Keep, with the reason (3, 5, 6).
- Choose the age (6, 12 or 24 months) and what counts as large (50 MB to 1000 MB).
- Say when Windows is not recording when files are opened, which makes "last used" less reliable.
- "Always keep" list that every deletion tool respects, not only this one.
- Compare probable second copies byte by byte, and again right before removing one.

Done when tests cover each known location, and no file under Windows, Program Files or AppData can be removed from the list.

## Phase 3: get more space back (done)

- All browser profiles, plus Firefox, Brave and Vivaldi (7).
- Use each tool's own cleanup command for npm, pip, NuGet and Docker.
  For Docker only the build cache is cleaned: pruning more could remove stopped containers that hold data.
- Link to Windows' own cleanup for Windows.old and update files instead of deleting them directly.
- Offer to turn off hibernation, explaining that Fast Startup goes with it.

Done when every item shows its size before and after.

## Phase 4: stop it filling up again (done)

- Save a summary of each scan and show what grew (11).
- A monthly reminder when a folder grows by 5 GB or more. Off until turned on, because it scans the whole Windows drive.
- Administrator scan (12). The broker now serves only the WinForge process that started it, and the scan only reads.

## Rules for every phase

1. Never delete automatically. Show the list, then ask.
2. "Old" does not mean "unwanted". Nothing is preselected in the unused files list.
3. Prefer the Recycle Bin, and say that space is only freed once it is emptied.
4. Never touch `Windows\Installer`, `WinSxS`, `ProgramData\Package Cache` or `pagefile.sys`.

## Order

Phase 1, then 2, 3 and 4. Phase 2 has the most value but depends on the correct totals from phase 1.
Phase 4's administrator scan must wait for the broker security fix.
