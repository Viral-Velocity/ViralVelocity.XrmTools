# Licence Optimiser

Compares what each user actually does in Dataverse with the licences they hold, and flags licences worth reviewing. It only reads data.

> Suggestions are signals to review, not licensing advice. Check each one against the current Microsoft licensing guide before changing anything.

## Use it

1. Optional but recommended: in the Microsoft 365 admin centre go to **Users > Active users > Export users**, then click **Import licences…** and pick the CSV. The tool remembers the file.
2. Choose the activity window (30 to 180 days). Tick **Scan all tables** for a fuller but slower scan.
3. Click **Analyse**.
4. Use **Show** to filter to *Licences to review* or *May need a Dynamics 365 licence*. Double-click a user to open their record.
5. **HTML report** saves a report for whoever manages licences.

## How it decides

| Signal | Source |
| --- | --- |
| Last sign-in | Audit log, *User Access via Web* and *Web Services* events. Needs auditing and **Log access** turned on. |
| Records changed | For each scanned table: records the user created, plus records they were last to change, in the window. |
| Restricted tables | Microsoft's list of tables that need a Dynamics 365 licence to create, update or delete rows (reading is fine). Embedded in `Rules/restricted-tables.json`, checked 13 Dec 2026. |
| Licences | Your Microsoft 365 export CSV. |

| Suggestion | When |
| --- | --- |
| Review: remove or reassign licence | No sign-in or change in the inactive period (30 days by default). |
| Read-only: a lighter licence may fit | Signs in but changed no records. Reading Dynamics 365 data doesn't need a Dynamics 365 licence. |
| Keep Dynamics 365 licence | Changes restricted tables. |
| Check: may need a Dynamics 365 licence | Changes restricted tables but no full Dynamics 365 licence was found in the CSV. |
| Power Apps Premium may fit / Light user | Holds Dynamics 365 but only changes non-restricted tables. |
| Remove licence (sign-in blocked) | Sign-in is blocked in Microsoft 365 but licences are still assigned. |
| Check other environments | Licensed for Dynamics 365 or Power Apps but not an active user here. |

## Limits

- Scans the connected environment only. People may use other environments.
- Without access auditing, activity is judged from record changes alone.
- Very large tables may be skipped if they can't be counted; the notes say which.
- Restricted-table rules change. Update `Rules/restricted-tables.json` when Microsoft updates its list.
