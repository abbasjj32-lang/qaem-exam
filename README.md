# آزمون‌ساز قائم | QaemExam

**QaemSystem — Ahvaz, Iran**  
A native Windows desktop application for designing Iranian school examinations.

> Status: P0 foundation imported; Windows CI validation is the next gate. This repository is private and proprietary.

## Product principles

- Native C# / WPF application. No Electron, Tauri, WebView, browser UI, or web runtime.
- Offline-first for Windows 10/11.
- Persian RTL interface and A4 portrait exam layout.
- The supplied Khuzestan geography exam is the visual reference: three-column letterhead, bordered questions table, grey section bands, marks column, signature area, and a separate answer key.
- Exam sheet and answer key are both first-class document outputs.

## Technology

- .NET 10 (net10.0-windows for WPF)
- WPF / FlowDocument rendering foundation
- JSON school templates and versioned .qexam project storage
- SQLite question bank and DOCX/PDF import/export are planned phases, not yet complete

## Repository layout

- src/QaemExam.Domain — exam model and core rules
- src/QaemExam.Application — application use cases and sample data
- src/QaemExam.Rendering — A4 document construction
- src/QaemExam.Infrastructure — persistence
- src/QaemExam.Desktop — WPF desktop shell
- tests — unit tests
- docs — architecture, reference layout, and decisions

## Build on Windows

Install the .NET 10 SDK, then run:

    .\build.bat
    .\run.bat

For a self-contained win-x64 package:

    .\publish.bat

GitHub Actions builds and tests on windows-latest, then publishes a self-contained single-file win-x64 package.

## Development status

See P0_STATUS.md and docs/DECISIONS.md. Do not treat this foundation as a finished exam editor: advanced rich-text editing, exact pagination verification, full DOCX export, and the question bank remain planned work.

## License

Proprietary. All rights reserved. See LICENSE.
