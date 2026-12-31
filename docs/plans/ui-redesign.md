# Hemou UI redesign

Make the engineering assistant easier to use from the first question to the source evidence, on a phone or a wide desktop. Keep information dense where people compare records, and give answers room to read.

## Design direction

Use the updated Material-inspired direction: a custom folded-paper mark, a small engineering illustration and a few example questions on the empty workspace. Keep decoration away from active reading and data tables.

Use a light app bar, white reading surfaces, a warm neutral background, and a muted evergreen accent for primary actions and selection. Use labelled states, system fonts, a 4/8 px spacing scale, clear heading levels, and quiet boundaries rather than nested cards or glows. No remote assets or new packages.

```text
Desktop
 Hemou   Chat   Library   Code   API Contracts   Impact Explorer   More   User / Sign out
 -------------------------------------------------------------------------
 Conversations   |  Scope: Auto / Docs / Code / API Specs       Filters
 + New chat      |  ---------------------------------------------------
 Active thread   |          Question
 Recent threads  |          Answer, supporting sources, feedback
                 |          Message input                    Stop / Send

Phone
 Menu             Hemou             Sign out
 History          Scope             Filters
 ------------------------------------------
 Question, answer and sources
 Message input                  Stop / Send
```

This replaces the single row of up to 12 navigation links and the permanently wide history pane. The diagram shows layout, not new routes or renamed controls.

## Implementation sequence

Each step is a separate, reviewable commit on the same PR. Paths below are relative to `web/src/` unless noted. Feature folders are under `app/features/`.

| Step | Files and purpose | What users should notice |
| --- | --- | --- |
| 1. Foundation and navigation | `styles.css` for shared CSS variables, typography, focus and opt-in styles; `app/app.{html,css,ts}` for the shell and disclosure state; `assets/i18n/en.json` for new labels and Admin, Audit and Evaluation. | Keep the five desktop links shown above plus account controls visible. Put Privacy and permitted workflow/admin links under More. Use a single labelled Menu on narrow screens with sign-in/out still reachable. Indicate the active destination even when collapsed. Preserve re-login and the dismissible Pages notice. |
| 2. Chat and evidence | `app/features/chat/` templates, styles and local display state; `preview/source-preview-drawer/` and code/API citation presentation. | Give the empty state a useful prompt and short examples. Keep scope visible, disclose secondary filters with an active summary, and make history collapsible on small screens. Center the reading column, distinguish answers from questions, group citations, keep the composer reachable, and use a full-width preview on phones. |
| 3. Find and review documents | `app/features/library/`, `review/` and `jobs/` templates and styles, including inline upload presentation. | Make search primary, keep upload easy to find, group filters, show the active sort and selected document, and provide a keyboard-operable title action. Keep metadata, revisions, downloads and review actions accessible when the document and review panes stack. |
| 4. Technical explorers | `app/features/code/`, `contracts/` and `graph/` layouts and styles. | Adapt fixed two-column grids to the available width. Keep long paths and code readable, clearly distinguish selected items, and keep graph controls, node/edge tables and deep links usable. |
| 5. Operations and governance | Inline component templates/styles in `app/features/approvals/`, `admin/`, `audit/`, `evaluation/` and `privacy/`. | Align page headings, forms, tables, status labels, and empty/loading/error states. Preserve workflow detail, approval comparisons, admin tabs, confirmation steps and destructive-action distinctions. |

## Regression safeguards from the Neon review

- **Shell:** In step 1, exercise closed and expanded navigation in `app/app.spec.ts` and the `web/e2e/` approvals, admin, audit and evaluation cases (`us5`, `us6`, `m12`, `m6`). Open More before checking that forbidden links are absent. Preserve the exact Impact Explorer name, `.user-badge` and `button.auth-btn` used by the explorer and OIDC fixtures.
- **Style budgets:** Share repeated layout, surface, button, table and badge rules through opt-in classes in `styles.css`. Keep feature-specific rules local. Check compiled Angular output against the existing 4 kB warning and 8 kB error per component. Initial bundles warn at 500 kB in production and 750 kB for Pages; both fail at 1 MB. Compare with the baseline and avoid new warnings or global overrides.
- **Chat and preview:** Keep a single main landmark in the shell. Use a labelled section for chat and update `m3-chat-security-a11y.spec.ts` accordingly. Make preview modal above navigation and banners, with an inert background, backdrop, initial close-button focus, Tab containment, Escape and focus return. Keep `.messages`, `.composer textarea`, `.composer button.send`, `[role="dialog"] .close-btn` and citation profile/number/source order covered by `m3`, `m4` and `m9` tests.
- **Documents:** In `library/document-upload/document-upload.component.ts`, make the file chooser keyboard reachable with visible focus while retaining the native file input and drag/drop. Verify keyboard activation as well as the existing `m4` upload flow. Document selection must not fire when downloading.
- **Explorers and admin:** Give both impact tables local scroll regions. Verify the graph remains usable after resizing without resetting user zoom or selection. Expose the active admin section to assistive technology, not just through color.

Keep existing identifiers, route guards, service calls, keyboard shortcuts, streaming announcements, redaction, sanitization and permissions intact. Do not change backend code, API contracts, schemas, workflow rules, authentication, demo data or build budgets.

**Night mode (requested after approval):** Add a keyboard-accessible app-bar toggle, initially follow the device preference and remember explicit choices locally. Use dark surfaces and muted accents across the same five areas, keeping original document content intact. Exercise switching, reload and responsive layout in Playwright.

## Acceptance and evidence

- At 320, 390, 768, 1024 and 1440 CSS px, no page-level horizontal scrolling, clipped controls or overlapping banners. Allow local scrolling for inherently wide tables, code, graphs and PDFs. Check long filenames, long account names, zoom and short screens with the composer focused.
- Target WCAG 2.1 AA on main flows: keyboard access, visible focus, meaningful labels, 4.5:1 normal text contrast and 3:1 for large text and essential control boundaries. Keep state understandable without color. Respect reduced motion. Menus close on Escape and selection; restore focus on dismissal. Preview keeps its focus containment and returns focus to its trigger.
- Check signed-out, reader, approver, document controller and admin navigation. Exercise new chat, history, filtering, streaming/stop, citations, preview, upload/detail, review, approval and admin paths. Test empty, populated, loading and error states with existing fixtures.
- Extend relevant `app/*.spec.ts` and feature specs. Use the existing Playwright setup in `web/e2e/` for end-to-end desktop and phone journeys covering responsive navigation, cited chat, preview, and document interactions, alongside the current role-based workflows. Run `npm run lint`, `npm test -- --watch=false`, `npm run build`, `npm run build:pages` and `npx playwright test` in `web/`. Report any blocked checks honestly.
- Separately from Playwright's development server, serve the Pages build (`web/dist/web/browser/`) locally at `/Hemou/` with the Pages `404.html` copy of `index.html` for deep links. Verify demo navigation, direct reload, banner dismissal and asset loading.
- Capture matched before/after desktop and phone views for chat and library, plus representative explorer and admin views with synthetic data. Include evidence in the PR, refresh affected `docs/screenshots/` gallery images, and keep test and generated image changes separate from production counts.

## Delivery gate

This app-wide change will exceed five production files and 200 changed production lines. Approval covers the five UI steps above, focused regression tests and screenshot updates. Stop for approval if further scope or dependencies are needed.

1. Review the plan with Gemini 4 Neon and obtain user approval.
2. Commit only the approved plan as `docs/plans/ui-redesign.md`, push the branch, and open a draft PR targeting `develop` before changing application code.
3. Capture the baseline, implement in order, and push the reviewed increments to that PR. Have Neon review the implementation without duplicating test runs. Resolve in-scope defects, compare the final diff against this plan and update the PR with evidence and remaining limitations. Do not merge automatically.
