# Record X-ray

The full story of one Dataverse record on a single timeline. It only reads data.

## Use it

1. Paste a record URL from a model-driven app into the box and press **X-ray** (or Enter). You can also type a table name and id, for example `account 3f2504e0-4f89-11d3-9a0c-0305e82c3301`. If you paste only an id, the tool asks which table it's in.
2. The **Timeline** tab shows the newest events first. Select an entry to see its full detail underneath; double-click to open it.
3. **All columns** lists every readable column with its value, including columns that aren't on any form. Tick **Show empty columns** to see the rest.
4. **Access** shows the owner, owning business unit and everyone the record is shared with. **Check a user's access…** tells you exactly what one user can do with the record.
5. **HTML report** saves the X-ray to attach to a support ticket.

## What's on the timeline

| Source | Where it comes from | How sure |
| --- | --- | --- |
| Audit | Audit history, with choice labels and lookup names turned into readable text | Certain. Needs auditing on for the environment and the table. |
| System job | System jobs regarding the record (classic workflows, async plug-ins) | Certain |
| Plug-in / Plug-in error | Plug-in trace logs on the same table that either mention the record id or ran within 3 seconds of a change | "Mentions this record" is certain; "same moment" is likely. Trace logs are usually kept for 24 hours. |
| Flow run | Runs of cloud flows that trigger on the table, starting within 3 minutes after a change | Likely, not certain: matched by timing. Solution-aware flows only. |
| Record | Created on, when there's no audit entry for the create | Certain |

## Permissions

Read access to the record and its table, the audit history (View Audit History), system jobs, plug-in trace logs and flow runs.
