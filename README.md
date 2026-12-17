# Viral Velocity XrmTools

Four free, open-source [XrmToolBox](https://www.xrmtoolbox.com) tools for Dataverse, Dynamics 365 and Power Platform, built by [Viral Velocity](https://viralvelocity.co.uk/?utm_source=github&utm_medium=readme&utm_campaign=xrmtools), a UK Microsoft & AWS consultancy.

| Tool | What it does | Changes data? |
| --- | --- | --- |
| ![](assets/icons/morning-check-32.png) **Morning Check** | One-click daily health check: failed cloud flow runs, plug-in exceptions, failed and stuck system jobs, queue backlog, flows turned off, disabled plug-in steps, connection references without a connection, environment variables without a value, solution deployments and record growth. Copy a summary for stand-up or save an HTML report. | No |
| ![](assets/icons/record-xray-32.png) **Record X-ray** | Paste a record URL and see its whole story on one timeline: audited field changes, plug-ins that ran, flow runs it likely triggered, system jobs, sharing, and every column (including ones on no form). Check exactly what one user can do with the record. | No |
| ![](assets/icons/copilot-ready-32.png) **Copilot Ready** | Scores how well tables and columns are described for Copilot, agents and Dataverse search. Drafts missing descriptions and synonyms with **your own** Azure OpenAI endpoint, lets you review them, and saves the accepted ones into an unmanaged solution. | Yes, descriptions only, after you review them |
| ![](assets/icons/licence-optimiser-32.png) **Licence Optimiser** | Reads sign-ins and counts what each user creates or changes, flags writes to Dynamics 365 restricted tables, compares that with the licences in your Microsoft 365 user export, and suggests licences worth reviewing. | No |

Each tool ships as a single DLL with no extra dependencies.

## Build

You need Windows, the .NET 8 SDK (or Visual Studio 2022) and internet access to nuget.org.

```powershell
.\build.ps1            # builds all four and writes packages to .\artifacts
.\build.ps1 -Install   # also copies the DLLs into %APPDATA%\MscrmTools\XrmToolBox\Plugins for testing
```

Restart XrmToolBox after installing. The tools appear in the tool list under their own names.

No Windows machine to hand? Push the repo to GitHub: the workflow in `.github/workflows/build.yml` builds on a Windows runner and attaches the packages and DLLs to each run.

## Releasing

1. Bump `<Version>` in `build/Common.props` and the `<releaseNotes>` in the four `.nuspec` files.
2. Publish a GitHub release with a tag such as `v1.2026.12.2`. The workflow builds on Windows and pushes the four packages to nuget.org through Trusted Publishing (no API key stored anywhere).

See [docs/PUBLISHING.md](docs/PUBLISHING.md) and the sandbox checklist in [docs/TESTING.md](docs/TESTING.md).

## Help

- [Morning Check](docs/morning-check.md)
- [Record X-ray](docs/record-xray.md)
- [Copilot Ready](docs/copilot-ready.md)
- [Licence Optimiser](docs/licence-optimiser.md)

Each tool's **Help** menu item in XrmToolBox opens its page here.

## Privacy

- Morning Check, Record X-ray and Licence Optimiser only read data.
- Copilot Ready sends **metadata only** (table and column names, types, choice labels, existing descriptions and your optional organisation context) straight from your PC to the AI endpoint you configure. No record data is sent, and nothing goes through Viral Velocity. The API key is encrypted with Windows DPAPI for your user account.
- Morning Check keeps daily record-count snapshots on your PC (XrmToolBox `Settings\ViralVelocity\MorningCheck`) to show growth.
- Nothing is collected or sent to Viral Velocity.

## Licence

MIT. See [LICENSE](LICENSE).

---

Built by **Viral Velocity**: Power Platform, Dynamics 365, Azure, AI & Copilot and Amazon Connect. Need a second pair of eyes on your environment? [Book a free 30-minute architecture review](https://viralvelocity.co.uk/architecture-review/?utm_source=github&utm_medium=readme&utm_campaign=xrmtools).
