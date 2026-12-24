# Metadata Cleaner

Shows and removes hidden personal data (GPS location, camera, dates, author, company) from photos and Office files, without changing the picture or the document content.
Part of Windows Utility Hub. One small `.exe`, no administrator rights, no network access.

## What it does
Drag files or a folder onto the window (folders include sub-folders; other file types are ignored there, but listed as "not supported" when dropped as files).
Select a file to see what it contains, in plain English. A GPS position is highlighted.

| Type | Removed | Kept byte for byte |
|---|---|---|
| JPEG | APP1 (EXIF, XMP), APP13 (IPTC), APP2 except the ICC colour profile, APP3-APP12, APP15, COM comments, data after the end of the picture | everything else: JFIF, Adobe colour flag, tables, picture data, ICC profile |
| PNG | tEXt, zTXt, iTXt, eXIf, tIME, data after IEND | every other chunk with its CRC |
| .docx .xlsx .pptx | creator, lastModifiedBy; optionally title, subject, keywords, description, category, dates (core.xml); Company, Manager (app.xml) | every other part has identical contents |

Nothing is decoded or re-encoded. **Keep picture rotation** (on by default): if a JPEG is stored rotated (EXIF orientation not 1), a minimal EXIF block holding only the orientation is written back so the picture is not shown sideways. If you turn it off, the app warns for that file.

## Safety
- Default: a new file `name (clean).ext` next to the original, or into a chosen folder. An existing file is never overwritten; a free name (`(clean 2)`) is used instead.
- "Replace the originals" asks for confirmation, then moves the original to the Recycle Bin (only on drives that have one) before putting the cleaned file in its place.
- The cleaned file is written to a temporary file first, re-inspected, and for pictures it must still decode with the same size. If a check fails nothing is changed.
- Parsing is read-only with strict bounds checks. Damaged or cut-short files are rejected. Office XML is read with DTDs disabled.
- Not removed (and said so in the app): author names inside review comments or tracked changes, Office custom properties, Office preview thumbnails.
- Wherever the original has no personal data, the file is left alone ("Nothing to remove").

## Layout
`source/Core`: `ExifReader`, `JpegTool`, `PngTool`, `OfficeTool`, `Inspector`, `CleanService`, `FileCollector`. `source/UI/MainForm.cs`: the window.
`WUH_SAMPLE=1` (or `cleaned`) shows made-up files for website screenshots.

## Build and test
```powershell
cd source; dotnet build -c Release       # bin\Release\net48\MetadataCleaner.exe
cd ..\tests; dotnet run -c Release       # unit tests on synthetic files in a temp folder
cd ..\tests; dotnet run -c Release -- --live   # also sends one test file to the real Recycle Bin
```

## Download and verify
- Download `MetadataCleaner.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/MetadataCleaner/releases/latest).
- Check the file before running it: `(Get-FileHash .\MetadataCleaner.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/metadata-cleaner

## Licence
[MIT](LICENSE).
