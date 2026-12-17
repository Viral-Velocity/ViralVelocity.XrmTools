# Copilot Ready

Microsoft Copilot, Copilot Studio agents and Dataverse search use table and column descriptions to understand your data. Copilot Ready shows where descriptions are missing, drafts them with your own AI endpoint, and saves the ones you accept.

## Set up once

Open **Settings…** and choose:

- **Azure OpenAI**: your resource endpoint (`https://your-resource.openai.azure.com`), deployment name and API key. The API version defaults to `2024-10-21`.
- **OpenAI-compatible endpoint**: a base URL (for example `https://api.openai.com/v1`), model name and API key.
- **Organisation context** (optional): a sentence or two about your organisation and its terms. It makes the drafts much better.
- **Include standard columns**: off by default, so only custom columns are scored and drafted.

The key is encrypted for your Windows account. Use a model that supports JSON output (most current GPT models do).

## Use it

1. **Load tables**. Choose the scope first: your custom tables (Microsoft's own solution tables are left out), all customisable tables, or the tables in one solution.
2. Tables are sorted by readiness score, lowest first. The score is 30% for a table description plus 70% for the share of relevant columns that have a description.
3. Tick the tables to work on. Their columns appear on the right.
4. **Draft with AI**. Drafts fill the **Proposed description** and **Synonyms** columns. Low-confidence drafts are highlighted and left unticked.
5. Edit anything that isn't right and untick what you don't want.
6. Pick an unmanaged solution in **Save to** and click **Save accepted**. The tool updates the descriptions and publishes each changed table.

**Export CSV** saves every scanned column with current and proposed descriptions and synonyms. Use the synonyms in Copilot Studio knowledge sources that support them.

## What gets sent to the AI

Only metadata: table and column names, types, choice labels, lookup targets, existing descriptions and your organisation context. Never record data. Requests go straight from your PC to your endpoint.

## Permissions

System Customizer or System Administrator to save. Reading needs no special role. Changing descriptions on Microsoft tables creates an unmanaged layer, like any customisation.
