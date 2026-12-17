# Morning Check

A one-click daily health check for a Dataverse environment. It only reads data.

## Use it

1. Open **Morning Check** in XrmToolBox and connect to an environment. With **Run when opened** ticked (the default), the checks start straight away.
2. Pick how far back to look (12 hours to 7 days).
3. Problems are listed first, then warnings. Select a check to see its details. Double-click a detail row to open it in Power Automate or the model-driven app.
4. **Copy summary** puts a plain-text summary on the clipboard for Teams, email or stand-up. **HTML report** saves a one-page report you can send on.

## The checks

| Check | Reads | Notes |
| --- | --- | --- |
| Failed cloud flow runs | `flowrun` | Only solution-aware flows record runs in Dataverse. Runs are kept for 28 days by default. |
| Plug-in exceptions | `plugintracelog` | Needs the plug-in trace log set to **Exception** or **All**. Logs are deleted after 24 hours by default. |
| Failed system jobs | `asyncoperation` | Classic workflows, async plug-ins, bulk deletes, imports. |
| System jobs waiting to retry after errors | `asyncoperation` | Current state, not limited to the window. |
| System job queue backlog | `asyncoperation` | Jobs still queued after an hour. 50 or more is a warning. |
| Cloud flows turned off | `workflow` | Flows switched off or saved as draft inside the window. |
| Plug-in steps disabled | `sdkmessageprocessingstep` | Custom steps only. |
| Connection references without a connection | `connectionreference` | Current state. |
| Environment variables without a value | `environmentvariabledefinition` | No default and no current value. |
| Solution deployments | `msdyn_solutionhistory` | Imports, uninstalls and translation imports. Failed imports are problems. |
| Record growth since last check | Record counts | Compares with a snapshot saved on your PC. Counts refresh once a day, so growth shows from the second day. |

## Permissions

A role that can read the tables above. System Customizer or System Administrator covers everything.

## Limits

- A check that can't run (for example, a table that doesn't exist in older environments) shows as **Skipped** with the reason.
- Each check reads at most 5,000 rows.
