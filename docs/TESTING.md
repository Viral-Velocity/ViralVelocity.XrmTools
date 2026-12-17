# Testing checklist

On 17 Dec 2026 all four tools passed an automated UI run (42 checks) against a simulated Dataverse environment: real tool code, screens and reports, with fake data behind the SDK calls. They haven't yet been run against a live environment, so test on a **sandbox** first.

`UiKit.SavePathOverride` and `UiKit.PromptOverride` exist only so automated UI tests can skip the save and text dialogs; leave them null.

Setup: `.\build.ps1 -Install`, restart XrmToolBox, connect to a sandbox. Errors are written to XrmToolBox's log file as well as shown on screen.

## Every tool

- [ ] Appears in the tool list with its icon, name and description.
- [ ] Tool menu: **About** opens the branded box; **Help** opens the right docs page; **GitHub** links work (after setting `GitHubUser`).
- [ ] The footer link opens the architecture review page with `utm_campaign` set to the tool.
- [ ] Switching connection inside the tool works.

## Morning Check

- [ ] Runs automatically on connect when **Run when opened** is ticked, and not twice when you click Run before connecting.
- [ ] Make a solution-aware flow fail on purpose: it appears under *Failed cloud flow runs* and double-click opens the run.
- [ ] Throw from a test plug-in with trace logging on Exception: appears under *Plug-in exceptions*. Set tracing Off: the check shows as Skipped with the reason.
- [ ] Turn a flow off: appears under *Cloud flows turned off*.
- [ ] Create an environment variable with no value: appears under its check.
- [ ] Import a solution: appears under *Solution deployments*.
- [ ] First run says the record-count baseline was saved; next day shows growth.
- [ ] Copy summary pastes cleanly into Teams; HTML report opens in the browser.

## Record X-ray

- [ ] Paste a full model-driven URL, a `table id` pair, and a bare id (asks for the table).
- [ ] On an audited table, update a few fields including a choice and a lookup: the timeline shows readable old → new values.
- [ ] Share the record with a user: appears in Access; **Check a user's access…** reports their rights.
- [ ] A flow triggered by the change shows as a likely flow run; double-click opens the run.
- [ ] Table with auditing off: the note says so and the timeline still shows Created.

## Copilot Ready

- [ ] Load tables in each scope: your custom tables, all customisable, one solution.
- [ ] Settings: save Azure OpenAI details, close and reopen XrmToolBox: key still works (and isn't visible in the settings XML).
- [ ] Draft for one table: proposed descriptions and synonyms appear; low-confidence ones unticked.
- [ ] Wrong key: you get a clear error, not a crash.
- [ ] Save accepted into an unmanaged solution: descriptions appear in the maker portal; the table and columns are in that solution; score goes up.
- [ ] Try a standard table (account) with standard columns included.

## Licence Optimiser

- [ ] Import a real Microsoft 365 *Export users* CSV: the file name and count show in the toolbar.
- [ ] Analyse with access auditing on and off: notes explain the difference.
- [ ] A test user who only edits accounts and contacts shows *Power Apps Premium may fit*; one who edits cases shows *Keep Dynamics 365 licence*.
- [ ] Filters and HTML report work.
- [ ] Large environment: progress shows table by table and Cancel works.
