# Metadata Cleaner: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-21 / 2026-12-22 |

## Automated tests
`cd tests; dotnet run -c Release`: 166 passed, 0 failed (also run by `tools/Build-Release.ps1`). With `-- --live`: 169 passed, 0 failed.
All pictures and Office files are synthetic and built by the tests; no real photos or documents. They live in a temp folder the test creates and deletes.
- EXIF: little- and big-endian, camera, date, software, serial, maker notes, GPS (N/E and S/W, altitude), orientation, thumbnail; every truncation, 3000 random corruptions, self-pointing IFD and huge entry counts never throw or read outside the block.
- JPEG: cleaned bytes equal the original minus the metadata segments exactly (ICC kept, picture data identical), decodes with the same size, rotation kept or dropped with the right note, no-JFIF files, trailing data, multi-scan streams with stuffing, restart and fill bytes, Adobe APP14 kept; all truncations, short files, bad lengths and 1500 random corruptions rejected cleanly.
- PNG: kept chunks byte-identical with valid CRCs, text/eXIf/tIME removed, XMP and GPS found, data after IEND removed, decodes; truncations, 4 GB chunk length, missing IHDR, bad chunk names and 1500 random corruptions rejected cleanly.
- Office: author, company, title, dates found and emptied, other parts identical and in the same order, optional parts honoured, file still a valid zip; non-zip, old/password-protected container, non-Office zip, truncated zip, XML with a DTD (entity expansion) and broken XML rejected.
- Service on real temp files: `(clean)` naming and never overwriting (a different existing file is untouched), folder mode, replace-original with a stand-in Recycle Bin (original recovered with its content, timestamp kept, no temp files), refusal on drives without a Recycle Bin, recycle failure, locked file, damaged and unsupported files, already-clean files, PNG, docx and xlsx end to end.
- Live (`--live`): `WindowsRecycler` sent a test file to the real Recycle Bin and the cleaned file took its place. I removed that test file from the bin afterwards.

## Real app (2026-12-21)
- [x] The release exe starts and stays responsive: `Process.Responding` polled every 100 ms for 6 s, never "not responding"; CPU idle afterwards (0 ms in 3 s).
- [x] Light and dark screenshots with `WUH_SAMPLE` data, reviewed.

## Not tested
- [ ] Dragging files or folders onto the window, the file and folder dialogs, and the Clean button in the real window (no input automation is allowed, so the UI flow was not driven; the same code paths are covered by the Core tests).
- [ ] The overwrite confirmation dialog.
- [ ] Real camera and phone files: HEIC (not supported), progressive and CMYK JPEGs, Samsung/Google motion photos, 16-bit and interlaced PNGs, files saved by real Word, Excel and PowerPoint (only synthetic ones were used).
- [ ] Very large pictures (hundreds of MB), very large folders, network and OneDrive folders.
- [ ] Windows 10, high DPI (150 % and above), screen readers.