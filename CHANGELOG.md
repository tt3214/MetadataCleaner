# Changelog

## 1.0.0 - 2026-12-21
- First release: inspect and clean metadata in JPEG, PNG, .docx, .xlsx and .pptx files.
- Plain-English report per file: GPS location (highlighted), camera, dates, software, names, text notes, XMP/IPTC.
- Lossless cleaning without re-encoding. JPEG keeps its colour profile and can keep only the rotation flag.
- Cleaned copies by default; replacing originals is opt-in and uses the Recycle Bin. Existing files are never overwritten.
- Each cleaned file is re-inspected and checked to open before it is put in place.