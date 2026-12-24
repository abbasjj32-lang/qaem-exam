# QaemExam Professional — Product Charter and Acceptance Plan

## Product objective

Build QaemExam Professional as a commercial, Windows-first exam-authoring and document-layout application. The product should cover the end-to-end workflow that teachers currently split between Word, PDF tools, and spreadsheets: authoring, rich editing, exam-specific question construction, page composition, reusable templates, preview, print, and export.

The target is a dependable document editor with an exam-authoring advantage—not a thin form builder and not a claim of being a general-purpose replacement for every feature of Microsoft Word.

## Product principles

1. **Document-first editing:** the paper is the primary workspace. Users edit the document in place and can move naturally between authoring, page layout, and print preview.
2. **WYSIWYG integrity:** editing surface, paginated preview, printed output, DOCX, and PDF must share a consistent document model and rendering rules. Differences must be measured and tested.
3. **No fake controls:** every visible command must work, be disabled with a clear reason, or be explicitly marked as planned and not shown as available.
4. **Safe editing:** autosave, undo/redo, recoverable drafts, version history, and non-destructive template changes.
5. **RTL and multilingual correctness:** Persian/Ahwazi Arabic/Arabic/English content, mixed-direction text, numerals, equations, and punctuation must be tested as first-class cases.
6. **Accessible professional UI:** restrained visual hierarchy, keyboard navigation, scalable typography, predictable ribbon groups, useful tooltips, and uncluttered contextual panels.
7. **Commercial trust:** transparent licensing, offline use where licensed, reliable activation recovery, privacy-conscious local storage, signed installers, and reproducible release checks.

## Information architecture

- **Home / Recent:** recent documents, templates, recovery, create/open.
- **Document:** paper editing canvas with page thumbnails and contextual selection.
- **Insert:** text symbols, equations, images, shapes, tables, page breaks, question blocks, header/footer fields.
- **Layout:** page size, margins, columns, section breaks, header/footer distances, page numbering, backgrounds.
- **Questions:** question type, sub-question structure, answer key, marks, shuffle/numbering, reusable blocks.
- **Design:** templates, typography, palette, borders, spacing, header composition, branding.
- **Review:** spelling hooks where available, validation, marks total, answer-key checks, document diagnostics.
- **View:** zoom, rulers, guides, navigation pane, page/continuous modes.
- **Export:** print, PDF, editable DOCX, answer sheet, teacher/student variants.
- **Settings / License:** preferences, backup, activation, device management, support information.

## Word-class editor scope

### Editing surface
- Rich text with paragraph and character formatting, selection-preserving toolbar actions, clipboard support, context menu, keyboard shortcuts, and stable caret behavior.
- Font family, size, weight, italic, underline, strike-through, color, highlight, alignment, direction, indentation, line/paragraph spacing, bullets and numbering.
- Styles for title, heading, body, caption, quote, and exam-specific labels.
- Inline insertion palette for mathematical, scientific, typographic, and answer symbols.
- Structured equations with fractions, roots, powers, subscripts, matrices, systems, Greek letters, and equation alignment.
- Tables with row/column insertion, deletion, resizing, merge/split, cell alignment, borders, shading, and repeat-header behavior.
- Images with crop, fit, wrapping, anchoring, sizing, alignment, alt text, and print-safe resolution.
- Undo/redo must include formatting, object operations, question edits, and layout changes.

### Page composition
- A4 and common paper sizes, portrait/landscape, custom dimensions, margins, gutter, columns, page/section breaks.
- Header and footer editor with independent first/even/odd page settings, logos, school and exam fields, date, candidate details, page numbers, rules, and free positioning within safe printable bounds.
- Header templates must be reusable, editable, duplicable, and independently customizable without changing the official education ministry emblem asset.
- Page thumbnails, navigation, zoom, rulers, guides, and accurate pagination.
- Explicit overflow handling; no clipped text, hidden options, or unexpected blank pages.

## Question authoring

- Essay/long answer, short answer, fill-in-the-blank, multiple choice, true/false, matching, image choice, table/data interpretation, and composite question groups.
- Multiple-choice options must not be forced into a table. Layout presets: one per line, two per row, four in one row, and adaptive wrapping; preserve logical reading order in RTL and LTR.
- Per-question and per-sub-question marks, numbering, labels, answer key, multi-answer support, optional explanations, image options, and randomization controls.
- Question blocks remain editable in the document and retain semantic structure through save/reopen/export.
- Question bank supports tags, subject, grade, difficulty, source, search, preview, import/export, and safe reuse.

## Header designer

A dedicated visual header designer should support:
- Grid, freeform, and preset layouts.
- Add/move/resize cells and elements; merge/split cells; adjust padding, borders, alignment, and backgrounds.
- Insert official logo, school logo, application mark, text, dynamic fields, lines, and page metadata.
- Separate document identity from application branding. The official ministry logo remains an asset placed inside the header layout, not a floating external decoration.
- Save as a reusable template, duplicate, reset, and preview across first, odd, even, and subsequent pages.
- Print-safe validation and image DPI checks.

## Rendering and file architecture

- A single canonical document model is the source of truth.
- Rich text, questions, tables, equations, images, headers, footers, sections, and page settings must be represented semantically rather than only as flattened text.
- Editing, paginated preview, PDF, and DOCX should consume the same model through explicit renderer adapters.
- Maintain a capability matrix for features that can round-trip losslessly through DOCX; warn before lossy export.
- Preserve unknown or unsupported document parts when feasible; never silently discard user content.
- Autosave and recovery use atomic writes and versioned migrations.
- Add golden-document fixtures for RTL, mixed scripts, long questions, tables, equations, images, header variants, page breaks, and large documents.

## Commercial readiness

- Define edition and licensing rules before launch; do not ship a shared product-key verifier as a commercial activation system.
- Signed per-customer entitlements, offline activation/recovery policy, device transfer, revocation policy, and clear error messages.
- Code signing for installer and executable; checksum and release notes; clean uninstall and license-data policy.
- Privacy statement, EULA, support channel, backup/restore guidance, accessibility notes, and documented system requirements.
- No public release is called stable until licensing, installer, upgrade, rollback, and uninstall tests pass.

## Quality gates

A release candidate must pass all of the following:

1. Unit and integration tests for document model, serialization, migration, question scoring/validation, and editor commands.
2. Windows x64 clean-machine install, first launch, RTL layout, font fallback, logo/icon, shortcuts, and uninstall smoke tests.
3. Editing tests: caret position after toolbar/symbol action, selection formatting, paste from Word/Excel, undo/redo, autosave, crash recovery, and save/reopen.
4. Rendering tests: page count, clipping/overflow, header/footer repetition, tables, images, equations, RTL/LTR mixing, and print margins.
5. Export tests: DOCX opens and remains editable in Microsoft Word; PDF visually matches paginated preview; no missing glyphs or broken image assets.
6. Accessibility and usability review with keyboard-only workflows, readable contrast, consistent focus order, and scalable UI.
7. External review with teachers and independent UX/document-layout reviewers. Feedback is recorded, prioritized, fixed, and re-tested; positive reviews are an outcome, never a fabricated claim.

## Release policy

- Keep the Git commit history and source audit trail intact.
- Do not delete old releases, tags, branches, or build artifacts while the replacement commercial build is not yet validated.
- Once QaemExam Professional passes the full release gates and a replacement installer is published, archive/remove obsolete public beta releases and their tags only after a final backup and explicit confirmation of the exact deletion scope.
- Keep one clearly designated stable commercial release as the default download. Retain signed checksums and release notes for that stable release.
- Do not describe a beta or unvalidated installer as commercial-ready.

## Current known work and next implementation sequence

1. Finish and test inline symbol insertion; verify caret, focus, undo/redo, and preview synchronization.
2. Add an explicit multiple-choice layout setting and use it consistently in editing preview, print preview, DOCX, and PDF.
3. Consolidate the ribbon and question authoring panels into a coherent tabbed workspace.
4. Build the header designer and connect it to the canonical document model and all renderers.
5. Improve the rich-text editing surface and structured equation support.
6. Unify pagination and export behavior; add golden-document regression tests.
7. Complete commercial licensing, installer signing, recovery, and external review before publishing the single stable release.
